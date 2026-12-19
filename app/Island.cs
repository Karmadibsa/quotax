// L'îlot : une encoche soudée au bord haut de l'écran, avec l'icône et le quota de chaque compte.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    // Silhouette liquide : deux épaules concaves raccordent l'encoche au bord, le dessous ondule quand
    // elle change de taille et se gonfle sous le pointeur, une goutte (le bouton) s'en détache à droite.
    class Notch : FrameworkElement
    {
        public const double Low = 32, High = 56, Shoulder = 12, DropRadius = 15, DropReach = 25;  // au repos, déplié
        public event Action Moved;
        double impact = double.NaN;  // abscisse d'où part la vague, ou le milieu
        Geometry outline;

        static DependencyProperty Make(string name, double value)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Notch), new FrameworkPropertyMetadata(value,
                FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => { var notch = (Notch)d; notch.outline = null; if (notch.Moved != null) notch.Moved(); }));
        }

        public static readonly DependencyProperty SpanProperty = Make("Span", 160), TallProperty = Make("Tall", Low), DripProperty = Make("Drip", 0),
            SplashProperty = Make("Splash", 0), BulgeProperty = Make("Bulge", 0), PointerProperty = Make("Pointer", 0),
            // Le détail d'un compte : l'encoche ne descend que sous sa carte, de TabLeft à TabRight (depuis le milieu).
            TabTallProperty = Make("TabTall", 0), TabLeftProperty = Make("TabLeft", 0), TabRightProperty = Make("TabRight", 0);
        public double TabTall { get { return (double)GetValue(TabTallProperty); } }
        public double TabLeft { get { return (double)GetValue(TabLeftProperty); } set { SetValue(TabLeftProperty, value); } }
        public double TabRight { get { return (double)GetValue(TabRightProperty); } set { SetValue(TabRightProperty, value); } }
        public double Deepest { get { return Math.Max(Tall, TabTall); } }
        public double Span { get { return (double)GetValue(SpanProperty); } set { SetValue(SpanProperty, value); } }
        public double Tall { get { return (double)GetValue(TallProperty); } }
        public double Drip { get { return (double)GetValue(DripProperty); } }
        // Centre de la goutte, depuis le milieu de l'encoche.
        public double DropCenter { get { return Span / 2 - Shoulder - 16 + (16 + DropReach) * Drip; } }

        // Une vague part d'un point et court vers les deux bouts, comme un caillou dans l'eau.
        public void Wobble(double from = double.NaN)
        {
            if (Motion.Reduced) return;
            impact = from;
            BeginAnimation(SplashProperty, new DoubleAnimation(1, 0, Motion.Span(1300)));
        }

        // Décalage du bord bas à l'abscisse x ; nul aux deux coins.
        double Dip(double x, double from, double wide, double splash, double bulge, double pointer)
        {
            double u = (x - from) / wide;
            if (u <= 0 || u >= 1) return 0;
            double wave = 0;
            if (splash > 0)
            {
                double time = 1 - splash, far = Math.Abs(x - (double.IsNaN(impact) ? ActualWidth / 2 : impact));
                double front = Math.Max(0, Math.Min(1, (time * 1500 - far) / 50 + 0.6));
                wave = Motion.Ripple * front * Math.Exp(-3.6 * time) * splash * Math.Cos(far / 15 - time * 34);
            }
            double near = (x - pointer) / 38;
            return Math.Min(1, 6 * Math.Min(u, 1 - u)) * (wave + 5 * bulge * Math.Exp(-near * near));
        }

        // La forme du moment, pour la lentille du verre.
        public Shape Shape()
        {
            double splash = (double)GetValue(SplashProperty), bulge = (double)GetValue(BulgeProperty), pointer = (double)GetValue(PointerProperty);
            var shape = new Shape { Width = ActualWidth, Height = ActualHeight, Span = Span, Tall = Deepest, Drop = DropCenter };
            if (splash <= 0 && Math.Abs(bulge) < 0.01) return shape;
            double round = Shoulder + Math.Min(20, Tall - Shoulder), from = (ActualWidth - Span) / 2 + round, wide = Span - 2 * round;
            shape.Wave = new double[(int)ActualWidth + 1];
            for (int x = 0; x < shape.Wave.Length; x++) shape.Wave[x] = Dip(x + 0.5, from, wide, splash, bulge, pointer);
            return shape;
        }

        public Geometry Outline { get { if (outline == null) { outline = Draw(); outline.Freeze(); } return outline; } }

        protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); outline = null; if (Moved != null) Moved(); }

        Geometry Draw()
        {
            double left = (ActualWidth - Span) / 2, right = left + Span, s = Shoulder, h = Tall, r = Math.Min(20, h - s);
            double splash = (double)GetValue(SplashProperty), bulge = (double)GetValue(BulgeProperty), pointer = (double)GetValue(PointerProperty);
            var turn = SweepDirection.Clockwise;
            var back = SweepDirection.Counterclockwise;
            var body = new StreamGeometry();
            using (var pen = body.Open())
            {
                pen.BeginFigure(new Point(left, 0), true, false);
                pen.ArcTo(new Point(left + s, s), new Size(s, s), 0, false, turn, true, true);
                pen.LineTo(new Point(left + s, h - r), true, true);
                pen.ArcTo(new Point(left + s + r, h), new Size(r, r), 0, false, back, true, true);
                double from = left + s + r, wide = right - s - r - from;
                if (splash > 0 || Math.Abs(bulge) >= 0.01)
                    for (double x = from + 6; x < from + wide; x += 6) pen.LineTo(new Point(x, h + Dip(x, from, wide, splash, bulge, pointer)), true, true);
                pen.LineTo(new Point(right - s - r, h), true, true);
                pen.ArcTo(new Point(right - s, h - r), new Size(r, r), 0, false, back, true, true);
                pen.LineTo(new Point(right - s, s), true, true);
                pen.ArcTo(new Point(right, 0), new Size(s, s), 0, false, turn, true, true);
            }
            Geometry all = body;
            double deep = TabTall, middle = (left + right) / 2;
            if (deep > h + 0.5 && TabRight > TabLeft)
            {
                // Une languette arrondie sous la carte, raccordée au bord par deux congés creux, comme une goutte qui coule.
                // Elle reste entre les épaules de l'îlot ; un congé n'existe que s'il y a du bord pour le porter.
                double from = Math.Max(left + s, middle + TabLeft), to = Math.Min(right - s, middle + TabRight);
                double round = Math.Min(16, Math.Min((to - from) / 2, deep - h + 6)), fillet = Math.Min(10, deep - h);
                all = new CombinedGeometry(GeometryCombineMode.Union, all, new RectangleGeometry(new Rect(from, h - 20, Math.Max(0, to - from), deep - h + 20), round, round));
                foreach (var side in new[] { -1, 1 })
                {
                    double edge = side < 0 ? from : to;
                    if (side < 0 ? edge - fillet < left + s + r : edge + fillet > right - s - r) continue;
                    var corner = new RectangleGeometry(new Rect(side < 0 ? edge - fillet : edge, h - 1, fillet, fillet + 1));
                    var hole = new EllipseGeometry(new Point(edge + side * fillet, h + fillet), fillet, fillet);
                    all = new CombinedGeometry(GeometryCombineMode.Union, all, new CombinedGeometry(GeometryCombineMode.Exclude, corner, hole));
                }
            }
            return Drip > 0.02 ? new CombinedGeometry(GeometryCombineMode.Union, all, Droplet(middle, right - s, h / 2)) : all;
        }

        protected override void OnRender(DrawingContext context)
        {
            context.DrawGeometry(Look.Now.Tint == null ? Ui.Brush("Ground") : new SolidColorBrush(Look.Now.Tint.Value), null, Outline);
        }

        // La goutte et le col qui la retient à l'encoche : il s'amincit quand elle s'éloigne, puis se rompt.
        Geometry Droplet(double middle, double wall, double y)
        {
            double x = middle + DropCenter, radius = DropRadius * Math.Min(1, 0.55 + 0.45 * Drip), gap = x - radius - wall;
            var drop = new EllipseGeometry(new Point(x, y), radius, radius);
            if (gap >= 8) return drop;
            double waist = radius * 0.8 * (1 - Math.Max(0, gap) / 8), mid = wall + Math.Max(0, gap) / 2;
            var neck = new StreamGeometry();
            using (var pen = neck.Open())
            {
                pen.BeginFigure(new Point(wall - 2, y - waist - 5), true, true);
                pen.QuadraticBezierTo(new Point(mid, y - waist), new Point(x, y - radius * 0.9), true, true);
                pen.LineTo(new Point(x, y + radius * 0.9), true, true);
                pen.QuadraticBezierTo(new Point(mid, y + waist), new Point(wall - 2, y + waist + 5), true, true);
            }
            return new CombinedGeometry(GeometryCombineMode.Union, drop, neck);
        }
    }

    // Le verre, posé sur l'encoche : séparé d'elle pour que son ombre ne soit pas recalculée à chaque image.
    class Pane : FrameworkElement
    {
        readonly Notch notch;
        public Backdrop Backdrop;
        ImageBrush brush;

        public Pane(Notch notch)
        {
            this.notch = notch;
            IsHitTestVisible = false;
            CacheMode = new BitmapCache(Depth.Pixels);  // sinon redécoupé à chaque ondulation des anneaux posés dessus
        }

        protected override void OnRender(DrawingContext context)
        {
            var image = Backdrop == null ? null : Backdrop.Fit(notch.Shape());
            if (image == null) return;
            if (brush == null || brush.ImageSource != image)
                brush = new ImageBrush(image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, image.Width, image.Height) };
            context.DrawGeometry(brush, null, notch.Outline);
        }
    }

    // Une seule marée pour toutes les vagues. Chacune avec son horloge, trois comptes au travail feraient redessiner
    // l'îlot trois fois plus souvent ; ensemble, ils tiennent dans la même image.
    static class Tide
    {
        static readonly HashSet<UIElement> carried = new HashSet<UIElement>();
        static AnimationClock clock;

        public static void Carry(UIElement item, DependencyProperty phase, bool on)
        {
            if (on == carried.Contains(item)) return;
            if (on) carried.Add(item); else carried.Remove(item);
            if (on && clock == null)
            {
                var flow = new DoubleAnimation(0, -2 * Math.PI, TimeSpan.FromMilliseconds(1000)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(flow, 15);  // visible toute la journée : rester économe
                clock = flow.CreateClock();
            }
            item.ApplyAnimationClock(phase, on ? clock : null);
            if (carried.Count > 0 || clock == null) return;
            clock.Controller.Remove();  // plus rien à porter : l'horloge s'arrête aussi
            clock = null;
        }
    }

    // L'icône de l'application dans un anneau qui se vide avec le quota. L'anneau ondule quand l'IA travaille.
    class Ring : Grid
    {
        class Arc : FrameworkElement
        {
            const double Radius = 16;
            public static readonly DependencyProperty LevelProperty = Make("Level"), PhaseProperty = Make("Phase"), SwellProperty = Make("Swell");
            public Brush Stroke;

            static DependencyProperty Make(string name)
            {
                return DependencyProperty.Register(name, typeof(double), typeof(Arc),
                    new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
            }

            protected override void OnRender(DrawingContext context)
            {
                double level = (double)GetValue(LevelProperty), phase = (double)GetValue(PhaseProperty), swell = (double)GetValue(SwellProperty);
                var center = new Point(ActualWidth / 2, ActualHeight / 2);
                context.DrawEllipse(null, new Pen(Ui.Brush("Track"), 3), center, Radius, Radius);
                if (level <= 0.2 || Stroke == null) return;
                bool full = level >= 99.5;
                double end = full ? 360 : Math.Max(12, level * 3.6);
                var shape = new StreamGeometry();
                using (var pen = shape.Open())
                {
                    int count = Math.Max(3, (int)(end / 4));
                    for (int k = 0; k <= count; k++)
                    {
                        double angle = end * k / count * Math.PI / 180, radius = Radius + swell * Math.Sin(11 * angle + phase);
                        var point = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
                        if (k == 0) pen.BeginFigure(point, false, full); else pen.LineTo(point, true, true);
                    }
                }
                shape.Freeze();
                context.DrawGeometry(null, new Pen(Stroke, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
            }
        }

        const double Swell = 1.4;
        readonly Arc arc = new Arc();
        readonly Image icon = new Image { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock glyph = new TextBlock { FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        readonly ScaleTransform loupe = new ScaleTransform(1, 1);
        bool working;

        public Ring()
        {
            Width = Height = 40;
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            Children.Add(arc);
            Children.Add(icon);
            Children.Add(glyph);
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = loupe;
        }

        public void Magnify(double scale)
        {
            Motion.Run(loupe, ScaleTransform.ScaleXProperty, scale, Motion.Quick + 60);
            Motion.Run(loupe, ScaleTransform.ScaleYProperty, scale, Motion.Quick + 60);
        }

        // left vaut -1 quand le quota n'est pas connu : l'anneau reste vide.
        public void Show(int left, ImageSource image, bool dim, string letters = "")
        {
            Opacity = dim ? 0.55 : 1;
            icon.Source = image;
            icon.Visibility = letters == "" ? Visibility.Visible : Visibility.Collapsed;
            glyph.Visibility = letters == "" ? Visibility.Collapsed : Visibility.Visible;
            glyph.Text = letters;
            glyph.Foreground = Ui.Brush("Ink");
            arc.Stroke = Ui.Level(Math.Max(0, left));
            arc.InvalidateVisual();
            Motion.Run(arc, Arc.LevelProperty, Math.Max(0, left), 700);
        }

        public void Restart() { working = !working; }

        public void Work(bool busy)
        {
            if (busy == working) return;
            working = busy;
            Motion.Run(arc, Arc.SwellProperty, busy ? Swell * Motion.Wave : 0, Motion.Slow);  // sans animation : ondulé mais immobile
            Tide.Carry(arc, Arc.PhaseProperty, busy && !Motion.Reduced);
        }
    }

    // Les icônes viennent des applications installées sur ce PC ; aucune n'est copiée dans le projet.
    static class Icons
    {
        static readonly Dictionary<string, ImageSource> known = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string path)
        {
            if (path == "") return null;
            // Les logos blancs existent aussi en version pour fond clair.
            var light = path.Replace("altform-unplated", "altform-lightunplated");
            if (Look.Now.Light && System.IO.File.Exists(light)) path = light;
            ImageSource image;
            if (known.TryGetValue(path, out image)) return image;
            try
            {
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                        image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                else
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(path);
                    bitmap.EndInit();
                    image = bitmap;
                }
                image.Freeze();
            }
            catch (Exception error)
            {
                // L'application vient peut-être d'être mise à jour : la case reste lisible sans icône.
                if (!(error is System.IO.IOException || error is UnauthorizedAccessException || error is NotSupportedException || error is ArgumentException)) throw;
                return null;
            }
            known[path] = image;
            return image;
        }
    }

    // Tache liquide derrière le compte au premier plan. Ses bords glissent d'un compte à l'autre à des
    // vitesses différentes : elle s'étire, puis se rassemble. Positions comptées en rang de compte.
    class Blob : FrameworkElement
    {
        public static readonly DependencyProperty HeadProperty = Make("Head"), TailProperty = Make("Tail");
        readonly StackPanel chips;
        int at = -1;

        public Blob(StackPanel chips) { this.chips = chips; IsHitTestVisible = false; Opacity = 0; }

        // Hauteur de la rangée des comptes. La bande qui la porte grandit quand une carte ouvre son détail :
        // la tache garde la hauteur de la rangée au lieu de descendre avec elle.
        double row;
        public double Row { get { return row > 0 ? row : ActualHeight; } set { if (value != row) { row = value; InvalidateVisual(); } } }

        static DependencyProperty Make(string name)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Blob),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public void Go(int index)
        {
            if (index == at) return;
            bool jump = at < 0, forward = index > at;
            at = index;
            Motion.Run(this, OpacityProperty, index < 0 ? 0 : 1, Motion.Base);
            if (index < 0) return;
            Motion.Run(this, HeadProperty, index, jump ? 0 : forward ? Motion.Long : Motion.Long / 2, forward ? Motion.Bounce : Motion.Out);
            Motion.Run(this, TailProperty, index, jump ? 0 : forward ? Motion.Long / 2 : Motion.Long, forward ? Motion.Out : Motion.Bounce);
        }

        double Edge(double rank, bool end)
        {
            int low = Math.Max(0, Math.Min(chips.Children.Count - 1, (int)Math.Floor(rank))), high = Math.Min(chips.Children.Count - 1, low + 1);
            return Side(low, end) + (Side(high, end) - Side(low, end)) * Math.Max(0, Math.Min(1, rank - low));
        }

        double Side(int index, bool end)
        {
            var chip = (FrameworkElement)chips.Children[index];
            return chip.TranslatePoint(new Point(end ? chip.ActualWidth : 0, 0), chips).X;
        }

        protected override void OnRender(DrawingContext context)
        {
            if (at < 0 || chips.Children.Count == 0) return;
            double from = Edge((double)GetValue(HeadProperty), false), to = Edge((double)GetValue(TailProperty), true);
            double spread = Math.Abs((double)GetValue(HeadProperty) - (double)GetValue(TailProperty));
            double tall = Row - 6 - 8 * Math.Min(1, spread), round = Math.Min(16, tall / 2);  // en s'étirant, elle s'amincit
            context.DrawRoundedRectangle(Ui.Brush("Spot"), null, new Rect(from, (Row - tall) / 2, Math.Max(tall, to - from), tall), round, round);
        }
    }

    // Deux mini-barres : 5 h au-dessus, 7 j en dessous. Elles ondulent quand l'IA travaille.
    class Bars : FrameworkElement
    {
        const double Long = 26;
        public static readonly DependencyProperty PhaseProperty = Make("Phase"), SwellProperty = Make("Swell");
        List<int> values = new List<int>();
        bool working;

        public Bars() { Width = Long + 4; Height = 18; }

        static DependencyProperty Make(string name)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Bars),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public void Show(List<int> left) { if (left.SequenceEqual(values)) return; values = left; InvalidateVisual(); }

        public void Restart() { working = !working; }

        public void Work(bool busy)
        {
            if (busy == working) return;
            working = busy;
            Motion.Run(this, SwellProperty, busy ? 1.5 * Motion.Wave : 0, Motion.Slow);  // sans animation : ondulé mais immobile
            Tide.Carry(this, PhaseProperty, busy && !Motion.Reduced);
        }

        static Pen Round(Brush brush) { return new Pen(brush, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; }

        protected override void OnRender(DrawingContext context)
        {
            double phase = (double)GetValue(PhaseProperty), swell = (double)GetValue(SwellProperty);
            for (int k = 0; k < Math.Max(1, values.Count); k++)
            {
                double y = values.Count < 2 ? Height / 2 : 4.5 + 9 * k;
                context.DrawLine(Round(Ui.Brush("Track")), new Point(2, y), new Point(2 + Long, y));
                if (k >= values.Count) continue;
                // À zéro, un point rouge reste au départ : une barre vide doit se voir.
                double end = Long * values[k] / 100;
                var line = new StreamGeometry();
                using (var pen = line.Open())
                {
                    pen.BeginFigure(new Point(2, y), false, false);
                    for (double x = 1; x < end; x++) pen.LineTo(new Point(2 + x, y + swell * Math.Min(1, x / 4) * Math.Sin(x * 0.7 + phase)), true, true);
                    pen.LineTo(new Point(2 + Math.Max(0.1, end), y + (end < 1 ? 0 : swell * Math.Min(1, end / 4) * Math.Sin(end * 0.7 + phase))), true, true);
                }
                line.Freeze();
                // Une limite à zéro bloque tout : l'autre s'efface.
                context.PushOpacity(values[k] > 0 && values.Contains(0) ? 0.35 : 1);
                context.DrawGeometry(null, Round(Ui.Level(values[k])), line);
                context.Pop();
            }
        }
    }

    // Les sessions du compte : un triangle et leur nombre en cours, deux traits pour celles qui attendent.
    // La forme suffit à les distinguer, la couleur ne fait qu'insister. Rien à compter : rien à l'écran.
    class Tally : StackPanel
    {
        const string Play = "M0,0 L7,4 L0,8 Z", Pause = "M0,0 H2.4 V8 H0 Z M4.6,0 H7 V8 H4.6 Z";
        readonly ScaleTransform pop = new ScaleTransform(1, 1);
        string shown;

        public Tally(Orientation orientation)
        {
            Orientation = orientation;
            VerticalAlignment = VerticalAlignment.Center;
            Background = Brushes.Transparent;  // l'infobulle répond aussi entre les chiffres
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = pop;
            Visibility = Visibility.Collapsed;
            ToolTipService.SetInitialShowDelay(this, 400);
            ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            ToolTipService.SetVerticalOffset(this, 8);
        }

        // « 3 en cours, 1 en attente, 2 inactives » ; vide quand rien n'est observable.
        public static string Words(Dictionary<string, object> account)
        {
            if (!Ui.Flag(account, "running")) return "";
            int busy = Ui.Int(account, "busy"), waiting = Ui.Int(account, "waiting"), idle = Ui.Int(account, "idle");
            var parts = new List<string>();
            if (busy > 0) parts.Add(busy + " en cours");
            // Codex et Antigravity ne montrent que leur travail en cours : ni attente, ni sessions inactives.
            var kind = Ui.Str(account, "app");
            if (kind == "claude" || kind == "opencode" || kind == "terminal")
            {
                if (waiting > 0) parts.Add(waiting + " en attente");
                if (idle > 0) parts.Add(idle + (idle > 1 ? " inactives" : " inactive"));
                int unknown = Ui.Int(account, "unknown");
                if (unknown > 0) parts.Add(unknown + " Codex (état inconnu)");
            }
            return string.Join(", ", parts.ToArray());
        }

        public void Show(Dictionary<string, object> account)
        {
            bool on = Settings.Sessions && Ui.Flag(account, "running");
            int busy = on ? Ui.Int(account, "busy") : 0, waiting = on ? Ui.Int(account, "waiting") : 0;
            var words = Words(account);
            ToolTip = words == "" ? null : words;
            var next = busy + "/" + waiting;
            if (next == shown) return;
            bool changed = shown != null;
            shown = next;
            Children.Clear();
            if (busy > 0) Add(Play, busy, "Ink");
            if (waiting > 0) Add(Pause, waiting, "Low");
            Visibility = Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!changed || Motion.Reduced || Children.Count == 0) return;
            foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            {
                pop.BeginAnimation(axis, null);
                pop.SetValue(axis, 0.6);
                Motion.Run(pop, axis, 1, Motion.Long, Motion.Bounce);
            }
        }

        void Add(string shape, int count, string brush)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            line.Margin = new Thickness(Orientation == Orientation.Horizontal ? 6 : 0, 0, 0, 0);
            line.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), Fill = Ui.Brush(brush), Width = 7, Height = 8, VerticalAlignment = VerticalAlignment.Center });
            var number = Ui.Text(count.ToString(), 10.5, brush, true);
            number.TextTrimming = TextTrimming.None;
            number.Margin = new Thickness(2, 0, 0, 0);
            number.LineHeight = 12;
            number.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            line.Children.Add(number);
            Depth.Halo(line);
            Children.Add(line);
        }
    }

    // Au repos : l'icône et les mini-barres, avec une initiale quand il faut distinguer deux comptes ou deux quotas.
    class Brief : StackPanel
    {
        readonly Image icon = new Image { Width = 18, Height = 18 };
        readonly TextBlock glyph = new TextBlock { FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        readonly Border accent = Ui.Stripe(new Dictionary<string, object>(), 16, new Thickness(0, 0, 5, 0));
        readonly Border flag = new Border
        {
            Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.Brush("Low"), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, -3, 0),
        };
        readonly StackPanel quotas = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Tally tally = new Tally(Orientation.Vertical) { Margin = new Thickness(4, 0, 0, 0) };
        string title = "";
        bool several;

        public Brief()
        {
            Orientation = Orientation.Horizontal;
            Height = Notch.Low - 6;
            Margin = new Thickness(5, 0, 5, 0);
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            var corner = new Grid { Margin = new Thickness(0, 0, 4, 0) };
            corner.Children.Add(icon);
            corner.Children.Add(glyph);
            corner.Children.Add(flag);
            Children.Add(accent);
            Children.Add(corner);
            Children.Add(quotas);
            Children.Add(tally);
        }

        public void Show(Dictionary<string, object> account, List<IGrouping<string, Dictionary<string, object>>> families)
        {
            bool running = Ui.Flag(account, "running");
            Opacity = 1;
            icon.Source = Icons.Get(Ui.Str(account, "icon"));
            var letters = Ui.Str(account, "glyph");
            icon.Visibility = letters == "" ? Visibility.Visible : Visibility.Collapsed;
            glyph.Visibility = letters == "" ? Visibility.Collapsed : Visibility.Visible;
            glyph.Text = letters;
            glyph.Foreground = Ui.Brush("Ink");
            accent.Background = Ui.Tint(account) ?? Brushes.Transparent;
            accent.Visibility = Ui.Tint(account) == null ? Visibility.Collapsed : Visibility.Visible;
            icon.Opacity = glyph.Opacity = quotas.Opacity = Ui.Str(account, "stale") != "" || !running ? 0.5 : 1;
            flag.Visibility = running && Ui.Int(account, "waiting") > 0 ? Visibility.Visible : Visibility.Collapsed;
            tally.Show(account);
            title = Ui.Str(account, "short");
            int count = Math.Max(1, families.Count);
            while (quotas.Children.Count > 2 * count) quotas.Children.RemoveAt(quotas.Children.Count - 1);
            while (quotas.Children.Count < 2 * count)
            {
                var initial = Ui.Text("", 11.5, "Ink", true);
                Depth.Halo(initial);
                quotas.Children.Add(initial);
                quotas.Children.Add(new Bars { VerticalAlignment = VerticalAlignment.Center });
            }
            for (int k = 0; k < count; k++)
            {
                var bars = (Bars)quotas.Children[2 * k + 1];
                bars.Show(families.Count == 0 ? new List<int>() : families[k].Take(2).Select(l => Ui.Int(l, "left")).ToList());
                var letter = (TextBlock)quotas.Children[2 * k];
                letter.Tag = families.Count > 1 ? families[k].Key : null;
                letter.TextTrimming = TextTrimming.None;
                letter.Margin = new Thickness(k == 0 ? 0 : 7, 0, 2, 0);
            }
            Mark(several);
        }

        public void Work(bool busy) { foreach (var bars in quotas.Children.OfType<Bars>()) bars.Work(busy); }
        public void Restart() { foreach (var bars in quotas.Children.OfType<Bars>()) bars.Restart(); }

        public void Mark(bool severalAccounts)
        {
            several = severalAccounts;
            foreach (var letter in quotas.Children.OfType<TextBlock>())
            {
                var name = letter.Tag as string ?? (several ? title : "");
                letter.Text = name == "" ? "" : name.Substring(0, 1).ToUpper();
            }
        }
    }

    // Le contenu d'un compte : icône et anneau, puis un petit tableau. Une ligne par limite (5 h, 7 j),
    // avec ce qui reste et le délai avant remise à zéro ; un bloc par quota (Gemini, trait, Claude pour Antigravity).
    class Cell : StackPanel
    {
        const double Tall = 50;
        public readonly Ring Ring = new Ring();
        readonly Border accent = Ui.Stripe(new Dictionary<string, object>(), 30, new Thickness(0, 0, 5, 0));
        readonly Tally tally = new Tally(Orientation.Horizontal);
        readonly StackPanel heading = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        readonly Grid table = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 0, 0, 1) };

        public Cell()
        {
            Orientation = Orientation.Horizontal;
            for (int k = 0; k < 3; k++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Height = Tall;
            Margin = new Thickness(0, 0, 10, 0);
            Children.Add(accent);
            Children.Add(Ring);
            Children.Add(table);
            Depth.Halo(table);
        }

        TextBlock Put(string text, int row, int column, double size, string brush, bool bold, double gap)
        {
            while (table.ColumnDefinitions.Count <= column) table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var block = Ui.Text(text, size, brush, bold);
            block.TextTrimming = TextTrimming.None;
            block.Margin = new Thickness(gap, 0, 0, 0);
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            table.Children.Add(block);
            return block;
        }

        // launch : compte fermé montré dans l'îlot agrandi. Ses chiffres sont dans l'infobulle, la place va à l'action.
        public void Show(Dictionary<string, object> account, List<Dictionary<string, object>> limits, bool launch)
        {
            bool running = Ui.Flag(account, "running"), loading = Ui.Flag(account, "loading");
            var families = limits.GroupBy(l => Ui.Str(l, "group")).ToList();
            // L'anneau suit la limite la plus basse, celle qui arrêtera le travail ; avec plusieurs quotas, le moins entamé.
            int left = families.Count == 0 ? -1 : families.Max(f => f.Min(l => Ui.Int(l, "left")));
            Ring.Show(left, Icons.Get(Ui.Str(account, "icon")), Ui.Str(account, "stale") != "" || !running, Ui.Str(account, "glyph"));
            accent.Background = Ui.Tint(account) ?? Brushes.Transparent;
            accent.Visibility = Ui.Tint(account) == null ? Visibility.Collapsed : Visibility.Visible;

            table.Children.Clear();
            table.ColumnDefinitions.Clear();
            heading.Children.Clear();
            tally.Show(account);
            if (launch)
            {
                var name = Put(Ui.Str(account, "short"), 0, 0, 12.5, "Ink", true, 0);
                name.MaxWidth = 130;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.HorizontalAlignment = HorizontalAlignment.Left;
                bool login = Ui.Str(account, "name") != "" && Ui.Flag(account, "signed_out");
                var act = Ui.Text(login ? "Se connecter" : "Ouvrir", 11.5, "Ink");
                act.TextTrimming = TextTrimming.None;
                var button = new Border { Child = act, Background = Ui.Brush("Track"), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetRow(button, 1);
                Grid.SetRowSpan(button, 2);
                table.Children.Add(button);
                return;
            }
            bool alone = families.Count < 2;
            if (alone)
            {
                bool waiting = running && Ui.Int(account, "waiting") > 0;
                var title = Put(Ui.Str(account, "short") + (waiting ? ", à toi" : ""), 0, 0, 12.5, waiting ? "Low" : "Ink", true, 0);
                title.MaxWidth = 130;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                table.Children.Remove(title);
                heading.Children.Add(title);
                heading.Children.Add(tally);
                // Une dernière colonne élastique absorbe un titre long : libellés, pourcentages et délais restent serrés.
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumnSpan(heading, 4);
                table.Children.Add(heading);
            }
            if (families.Count == 0)
            {
                Put(loading ? "lecture…" : "quota illisible", 1, 0, 11.5, "Muted", false, 0);
                return;
            }
            var rows = limits.Select(l => Ui.Str(l, "label")).Distinct().Take(2).ToList();
            for (int f = 0; f < families.Count; f++)
            {
                int column = 4 * f;  // libellé, reste, délai, puis le trait de séparation
                const double gap = 7;
                for (int row = 0; row < rows.Count; row++) Put(Ui.Pretty(rows[row]), row + 1, column, 11.5, "Muted", false, 0);
                if (!alone)
                {
                    var head = Put(families[f].Key, 0, column, 12.5, "Ink", true, 0);
                    head.HorizontalAlignment = HorizontalAlignment.Left;
                    Grid.SetColumnSpan(head, 3);
                }
                if (f > 0)
                {
                    var rule = new Border { Width = 1.5, Background = Ui.Brush("Edge"), Margin = new Thickness(16, 3, 16, 2) };
                    Grid.SetColumn(rule, column - 1);
                    Grid.SetRowSpan(rule, 3);
                    table.Children.Add(rule);
                }
                bool empty = families[f].Any(l => Ui.Int(l, "left") <= 0);
                foreach (var limit in families[f])
                {
                    int row = rows.IndexOf(Ui.Str(limit, "label")) + 1, value = Ui.Int(limit, "left");
                    if (row == 0) continue;
                    var percent = Put(value + " %", row, column + 1, 11.5, "Ink", true, gap);
                    percent.Foreground = Ui.Level(value);
                    percent.HorizontalAlignment = HorizontalAlignment.Right;
                    var when = Ui.Str(limit, "reset");
                    var reset = Put(when == "" ? "" : "\u21BB " + when, row, column + 2, 11.5, "Ink", false, 6);
                    // Une limite à zéro bloque tout : l'autre ne sert à rien d'ici là, elle s'efface.
                    if (empty && value > 0) percent.Opacity = reset.Opacity = 0.4;
                }
            }
        }
    }

    // Un compte dans l'îlot.
    class Chip : Button
    {
        public readonly string Key;
        public bool Running { get; private set; }
        public readonly Cell Cell = new Cell { Visibility = Visibility.Hidden, Opacity = 0 };
        public readonly Brief Brief = new Brief();
        // Le détail, au survol : seule cette carte s'agrandit, l'îlot grandit avec elle.
        readonly Border Detail = new Border { Visibility = Visibility.Hidden, Opacity = 0 };
        bool detailed;
        public bool Detailed { get { return detailed; } }
        // Alertes pas encore vues : une pastille sur la carte, leur texte dans le détail.
        readonly List<Dictionary<string, object>> flags = new List<Dictionary<string, object>>();
        bool seen;
        // L'îlot s'étire autour de la scène ; les deux vues se relaient par un fondu.
        public readonly Canvas Stage = new Canvas { ClipToBounds = true, Height = Notch.Low - 6, Width = 0 };
        double wide = -1;
        bool unfolded;
        readonly string app;
        public string App { get { return app; } }
        string description = "";
        bool highlighted;
        // Couleur d'état du compte. Le fond change en fondu ; le contour n'existe que s'il a besoin de toi.
        readonly SolidColorBrush tone = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), rim = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        string mood = "";

        readonly Shell shell;

        public Chip(string key, Shell shell)
        {
            this.shell = shell;
            Key = key;
            app = key.Split('|')[0];
            Style = Ui.Style("Pill");
            Background = tone;
            BorderBrush = rim;
            Stage.Children.Add(Brief);
            Stage.Children.Add(Cell);
            Canvas.SetLeft(Detail, 9);
            Canvas.SetTop(Detail, 6);
            Stage.Children.Add(Detail);
            VerticalAlignment = VerticalAlignment.Top;  // les voisins restent en haut quand l'îlot grandit
            Content = Stage;
            RenderTransformOrigin = new Point(0.5, 0.5);
            MouseEnter += (s, e) => shell.Bar.Hover(this);
            MouseLeave += (s, e) => shell.Bar.Away(this);
            GotKeyboardFocus += (s, e) => { if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) shell.Bar.Open(this); };
            LostKeyboardFocus += (s, e) => { if (detailed) shell.Bar.Open(null); };
            PreviewMouseDown += (s, e) => { if (!Inner(e.OriginalSource as DependencyObject)) shell.Bar.Open(null); };
            ContextMenuOpening += (s, e) => shell.Bar.Open(null);
            Click += (s, e) => { Unflag(); shell.Bar.Press(Key); };
            ContextMenu = new ContextMenu();  // reconstruit à chaque ouverture ; répond aussi à la touche Menu
            ContextMenuOpening += (s, e) => { e.Handled = true; shell.Menus.Account(Key, this); };
        }

        void Fade(FrameworkElement view, bool on)
        {
            if (on) view.Visibility = Visibility.Visible;
            Motion.Run(view, OpacityProperty, on ? 1 : 0, on ? Motion.Base : Motion.Quick, null, on ? 60 : 0,
                // Un fondu interrompu signale aussi sa fin : ne cacher la vue que si elle doit encore l'être.
                (s, e) => { if (view != Current) view.Visibility = Visibility.Hidden; });
        }

        FrameworkElement Current { get { return detailed ? Detail : unfolded ? (FrameworkElement)Cell : Brief; } }

        // Montre une vue, efface les deux autres.
        void Switch()
        {
            foreach (var view in new FrameworkElement[] { Brief, Cell, Detail })
                if (view == Current || view.Visibility == Visibility.Visible) Fade(view, view == Current);
        }

        // La vue arrive en rebondissant, un compte après l'autre.
        static void Pop(FrameworkElement view, int rank)
        {
            if (Motion.Reduced) return;
            var scale = new ScaleTransform(0.8, 0.8);
            view.RenderTransformOrigin = new Point(0, 0.5);
            view.RenderTransform = scale;
            Motion.Run(scale, ScaleTransform.ScaleXProperty, 1, Motion.Long, Motion.Bounce, rank * 45);
            Motion.Run(scale, ScaleTransform.ScaleYProperty, 1, Motion.Long, Motion.Bounce, rank * 45);
        }

        // Un compte arrive en s'ouvrant depuis rien, et part en se refermant : ses voisins glissent.
        public bool Leaving { get; private set; }

        public void Arrive()
        {
            Leaving = false;
            wide = 0;
            Stage.BeginAnimation(WidthProperty, null);
            Stage.Width = 0;
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Motion.Run(this, OpacityProperty, 1, Motion.Slow);
        }

        public void Leave()
        {
            if (Leaving) return;
            if (detailed) shell.Bar.Open(null);
            Leaving = true;
            Motion.Run(Stage, WidthProperty, 0, Motion.Base);
            Motion.Run(this, OpacityProperty, 0, Motion.Quick);
        }

        public void Stay()
        {
            if (!Leaving) return;
            Leaving = false;
            wide = 0;  // Fold lui rend sa largeur, depuis celle affichée
            Motion.Run(this, OpacityProperty, 1, Motion.Quick);
        }

        public void Fold(bool unfold, int rank)
        {
            if (Leaving) return;
            if (unfold != unfolded)
            {
                unfolded = unfold;
                if (!detailed)
                {
                    Switch();
                    Pop(Current, rank);
                }
                Pulse();
            }
            Resize();
        }

        // Ouvre ou referme le détail de cette carte.
        public void Open(bool on)
        {
            if (on == detailed || (on && Leaving)) return;  // une carte qui part peut toujours se refermer
            detailed = on;
            if (on) { seen = flags.Count > 0; Detail.Child = Details(); }
            else if (seen) Unflag();
            Tag = on ? "open" : null;  // le modèle « Pill » retire alors son fond de survol
            Paint();
            Switch();
            if (on && !Motion.Reduced) Flow.Cascade((Panel)Detail.Child, -6);
            else if (!on) Pop(Current, 0);
            Pulse();
            Resize();
        }

        // Hauteur dont le détail a besoin, marges comprises.
        public double DetailHeight
        {
            get
            {
                if (!detailed) return 0;
                Detail.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return Math.Ceiling(Detail.DesiredSize.Height) + 14;
            }
        }

        void Resize()
        {
            var view = Current;
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double target = Math.Ceiling(view.DesiredSize.Width) + (detailed ? 20 : 0);
            if (target == wide) return;
            // Rebond seulement en grandissant : en rétrécissant, il donnerait une largeur trop petite.
            if (wide < 0) Stage.Width = target;
            else if (target > wide) Motion.Run(Stage, WidthProperty, target, Motion.Long, Motion.Stretch);
            else Motion.Run(Stage, WidthProperty, target, 320);
            wide = target;
        }

        // Oublie l'état des ondulations : le prochain affichage les relance avec les réglages du moment.
        public void Restart()
        {
            Cell.Ring.Restart();
            Brief.Restart();
            Pulse();
        }

        // Seule la vue visible ondule, et rien ne bouge quand personne ne regarde (plein écran, session verrouillée).
        bool busy, asleep;
        void Pulse()
        {
            Cell.Ring.Work(busy && !asleep && unfolded && !detailed);
            Brief.Work(busy && !asleep && !unfolded && !detailed);
        }

        public void Rest(bool on) { if (asleep == on) return; asleep = on; Pulse(); }

        // Orange : il attend une réponse ou une connexion. Vert : il travaille. Sans couleur : il est arrêté.
        void Feel(Dictionary<string, object> account)
        {
            bool needs = Running && (Ui.Int(account, "waiting") > 0 || Ui.Flag(account, "signed_out"));
            var next = !Settings.Tones ? "" : needs ? "Needs" : Running && Ui.Int(account, "busy") > 0 ? "Works" : "";
            if (next == mood) return;
            mood = next;
            Paint();
        }

        // Fond : l'état du compte, sauf carte ouverte (elle prend la couleur de l'îlot).
        // Bordure : la couleur de l'alerte non vue, sinon orange s'il a besoin de toi ; ouverte, aussi verte s'il travaille.
        void Paint()
        {
            string fill = detailed ? "" : mood;
            Tint(tone, fill == "" ? tone.Color : Shade(fill), fill == "Needs" ? (Look.Now.Light ? 0.24 : 0.42) : fill == "Works" ? 0.3 : 0);
            string edge = flags.Count > 0 ? Severity(flags.OrderBy(f => Array.IndexOf(order, Ui.Str(f, "kind"))).First())
                        : mood == "Needs" ? mood : "";  // le travail en cours s'écrit dans la carte : pas de bordure verte
            Tint(rim, edge == "" ? rim.Color : Shade(edge), edge == "" ? 0 : 1);
        }

        static Color Shade(string key) { return ((SolidColorBrush)Ui.Brush(key)).Color; }

        static void Tint(SolidColorBrush brush, Color color, double part)
        {
            color.A = (byte)(255 * part);
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(color, Motion.Span(Motion.Slow)));
        }

        public void Highlight(bool on)
        {
            if (on == highlighted) return;
            highlighted = on;
            Describe();
        }

        void Describe() { AutomationProperties.SetName(this, (highlighted ? "Au premier plan. " : "") + description); }

        static readonly System.Web.Script.Serialization.JavaScriptSerializer print = new System.Web.Script.Serialization.JavaScriptSerializer();
        string drawn;

        public void Apply(Dictionary<string, object> account, bool launch)
        {
            Running = Ui.Flag(account, "running");
            Expire(account);
            // Le moteur envoie tous les comptes dès qu'un seul change : ne redessiner que celui-là.
            var next = print.Serialize(account) + launch + Settings.Sessions + Settings.Tones;
            if (next == drawn) return;
            drawn = next;
            Feel(account);
            var limits = Ui.List(account, "limits").Where(l => Ui.Flag(l, "main")).ToList();
            Cell.Show(account, limits, launch);
            Brief.Show(account, limits.GroupBy(l => Ui.Str(l, "group")).ToList());
            busy = Running && Ui.Int(account, "busy") > 0;
            Pulse();

            var doing = Settings.Sessions && Tally.Words(account) != "" ? Tally.Words(account) : Ui.Doing(account);
            var stale = Ui.Str(account, "stale");
            var tip = new StringBuilder(Ui.Str(account, "label") + Ui.Suffix(app));
            tip.Append(Running ? ", ouvert" : ", fermé");
            if (doing != "") tip.Append(", " + doing);
            if (Ui.Str(account, "note") != "") tip.Append("\n" + Ui.Str(account, "note"));
            foreach (var limit in limits)
            {
                var reset = Ui.Str(limit, "reset");
                tip.Append("\n" + Ui.Title(limit) + " : " + Ui.Int(limit, "left") + " % restants"
                           + (reset == "" ? "" : ", remis à zéro dans " + reset));
                var pace = Ui.Pace(limit);
                if (pace != "") tip.Append(",\n    " + pace);
            }
            if (limits.Count == 0 && !Ui.Flag(account, "loading")) tip.Append("\n" + Ui.Str(account, "issue"));
            if (Ui.Str(account, "detail") != "") tip.Append("\n" + Ui.Str(account, "detail"));
            if (stale != "") tip.Append("\n" + stale);
            description = tip.ToString().Replace("\n", ". ");
            Describe();
            peek = account;
            peekLimits = limits;
            peekDoing = doing;
            if (detailed) { Detail.Child = Details(); Resize(); if (shell.Bar != null) shell.Bar.Lift(); }
        }

        Dictionary<string, object> peek;
        List<Dictionary<string, object>> peekLimits = new List<Dictionary<string, object>>();
        string peekDoing = "";

        // Ce que montre le détail sous l'îlot, en bref : le compte et son état, puis une ligne par quota
        // (jauge, reste, remise à zéro, rythme). Le détail complet reste lu par le lecteur d'écran.
        public StackPanel Details()
        {
            var body = new StackPanel();
            Grid.SetIsSharedSizeScope(body, true);
            if (peek == null) return body;
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(Ui.Stripe(peek, 16, new Thickness(0, 0, 6, 0)));
            if (Ui.Str(peek, "glyph") != "")
            {
                var mark = Ui.Text(Ui.Str(peek, "glyph"), 14, "Ink");
                mark.Margin = new Thickness(0, 0, 7, 0);
                mark.TextTrimming = TextTrimming.None;
                top.Children.Add(mark);
            }
            else
            {
                var icon = new Image { Source = Icons.Get(Ui.Str(peek, "icon")), Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                top.Children.Add(icon);
            }
            var head = new TextBlock { FontFamily = Ui.Font("Text"), FontSize = 12.5, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
            head.Inlines.Add(new Run(Ui.Str(peek, "label")) { FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush("Ink") });
            head.Inlines.Add(new Run("  " + (Running ? "ouvert" : "fermé") + (peekDoing == "" ? "" : ", " + peekDoing)) { Foreground = Ui.Brush("Muted"), FontSize = 11.5 });
            top.Children.Add(head);
            body.Children.Add(top);
            if (Ui.Str(peek, "note") != "")
            {
                var note = Ui.Text(Ui.Str(peek, "note"), 11.5, "Muted");
                note.TextWrapping = TextWrapping.Wrap;
                note.MaxWidth = 300;
                note.Margin = new Thickness(0, 3, 0, 0);
                body.Children.Add(note);
            }
            foreach (var flag in flags.ToList())
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 1) };
                line.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Ui.Brush(Severity(flag)), Margin = new Thickness(4, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
                var words = Ui.Text(Ui.Str(flag, "text"), 12, "Ink", true);
                words.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(words);
                var one = flag;
                line.Children.Add(Cross("\uE711", "Effacer l'alerte : " + Ui.Str(flag, "text"), () => Drop(new[] { one })));
                body.Children.Add(line);
            }
            if (flags.Count > 1)
            {
                var all = Cross(null, "Tout effacer", () => Drop(flags.ToList()));
                all.HorizontalAlignment = HorizontalAlignment.Left;
                all.Margin = new Thickness(18, 2, 0, 2);
                body.Children.Add(all);
            }
            foreach (var limit in peekLimits)
            {
                int left = Ui.Int(limit, "left");
                var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "name" });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "value" });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = Ui.Text(Ui.Title(limit), 11.5, "Muted", true);
                name.Margin = new Thickness(0, 0, 8, 0);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                var gauge = new Grid { VerticalAlignment = VerticalAlignment.Center };
                gauge.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Brush("Track") });
                gauge.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Level(left), HorizontalAlignment = HorizontalAlignment.Left,
                                                Width = left <= 0 ? 0 : Math.Max(4, 58 * Math.Min(100, left) / 100.0) });
                Grid.SetColumn(gauge, 1);
                row.Children.Add(gauge);
                var value = Ui.Text(left + " %", 12, "Ink", true);
                value.Margin = new Thickness(8, 0, 0, 0);
                value.TextAlignment = TextAlignment.Right;
                value.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(value, 2);
                row.Children.Add(value);
                var words = new List<string>();
                var reset = Ui.Str(limit, "reset");
                if (reset != "") words.Add("↻ " + reset);
                var pace = Short(limit);
                if (pace != "") words.Add(pace);
                if (words.Count > 0)
                {
                    var more = Ui.Text(string.Join("  ·  ", words.ToArray()), 11.5, "Muted");
                    more.Margin = new Thickness(9, 0, 0, 0);
                    more.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(more, 3);
                    row.Children.Add(more);
                }
                body.Children.Add(row);
            }
            if (peekLimits.Count == 0 && !Ui.Flag(peek, "loading") && Ui.Str(peek, "issue") != "") body.Children.Add(Note(Ui.Str(peek, "issue")));
            if (Ui.Str(peek, "stale") != "") body.Children.Add(Note(Ui.Str(peek, "stale")));
            return body;
        }

        // Un petit bouton dans la carte ouverte : une croix, ou un mot. Son clic ne remonte pas jusqu'à la carte,
        // qui ouvrirait la fenêtre du compte.
        static Button Cross(string icon, string name, Action act)
        {
            var button = new Button
            {
                Style = Ui.Style("Soft"), MinHeight = 0, Padding = new Thickness(icon == null ? 8 : 5, 2, icon == null ? 8 : 5, 2), Margin = new Thickness(8, 0, 0, 0),
                Background = Brushes.Transparent, Foreground = Ui.Brush("Muted"), VerticalAlignment = VerticalAlignment.Center,
                Content = icon == null ? (object)name : new TextBlock { Text = icon, FontFamily = Ui.Font("Icons"), FontSize = 9.5 },
                FontSize = 11.5, FontWeight = FontWeights.Normal,
            };
            if (icon == null) AutomationProperties.SetName(button, "Effacer toutes les alertes");
            else { AutomationProperties.SetName(button, name); button.ToolTip = "Effacer"; }
            button.Click += (s, e) => { e.Handled = true; act(); };
            return button;
        }

        // Le pointeur vise un bouton du détail, pas la carte elle-même.
        bool Inner(DependencyObject at)
        {
            for (; at != null && at != this; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (at is Button) return true;
            return false;
        }

        // Retire des alertes (effacées, ou plus vraies) : la bordure change de couleur ou disparaît.
        public void Drop(IEnumerable<Dictionary<string, object>> gone)
        {
            var ids = new HashSet<int>(gone.Select(f => Ui.Int(f, "id")));
            if (flags.RemoveAll(f => ids.Contains(Ui.Int(f, "id"))) == 0) return;
            if (flags.Count == 0) seen = false;
            Paint();
            if (!detailed) return;
            Detail.Child = Details();
            Resize();
            shell.Bar.Lift();
        }

        public void Looked() { Drop(flags.Where(f => Ui.Str(f, "kind") == "done").ToList()); }

        public void Drop(int id) { Drop(flags.Where(f => Ui.Int(f, "id") == id).ToList()); }

        // Une alerte qui n'est plus vraie s'efface d'elle-même : quota remonté au-dessus du seuil franchi ou remis
        // à zéro, plus de session en attente, compte reconnecté, travail repris ou fenêtre regardée.
        void Expire(Dictionary<string, object> account)
        {
            if (flags.Count == 0) return;
            var limits = Ui.List(account, "limits");
            Drop(flags.Where(f =>
            {
                var kind = Ui.Str(f, "kind");
                if (kind == "low" && f.ContainsKey("label"))
                {
                    var limit = limits.FirstOrDefault(l => Ui.Str(l, "group") == Ui.Str(f, "group") && Ui.Str(l, "label") == Ui.Str(f, "label"));
                    return limit != null && Ui.Int(limit, "left") > Ui.Int(f, "level");
                }
                if (kind == "waiting") return Ui.Int(account, "waiting") == 0;
                if (kind == "login") return !Ui.Flag(account, "signed_out");
                if (kind == "done") return Ui.Int(account, "busy") > 0 || shell.Bar.Active == Key;
                return false;
            }).ToList());
        }

        // Une alerte arrive : la pastille apparaît, ou change de couleur, en rebondissant.
        public void Flag(Dictionary<string, object> alert)
        {
            flags.RemoveAll(f => Ui.Str(f, "kind") == Ui.Str(alert, "kind"));
            flags.Insert(0, alert);
            Paint();
            if (detailed) { seen = true; Detail.Child = Details(); Resize(); shell.Bar.Lift(); }
            if (Motion.Reduced || detailed) return;
            // La carte sursaute une fois pour se faire remarquer ; sa bordure garde la couleur de l'alerte.
            var scale = new ScaleTransform(1.12, 1.12);
            RenderTransform = scale;
            Motion.Run(scale, ScaleTransform.ScaleXProperty, 1, Motion.Long, Motion.Bounce);
            Motion.Run(scale, ScaleTransform.ScaleYProperty, 1, Motion.Long, Motion.Bounce);
        }

        static readonly string[] order = { "low", "login", "waiting", "done", "back" };

        // La couleur d'une alerte : le quota bas prend celle de son niveau, le reste celle de l'état du compte.
        static string Severity(Dictionary<string, object> alert)
        {
            var kind = Ui.Str(alert, "kind");
            if (kind == "low")
            {
                var text = Ui.Str(alert, "text");
                text = text.Substring(text.LastIndexOf(" : ") + 1);  // « Pro 2 : 4 % restants… » : lire après le nom
                var digits = new string(text.SkipWhile(ch => !char.IsDigit(ch)).TakeWhile(char.IsDigit).ToArray());
                int left;
                return int.TryParse(digits, out left) ? (left < 2 ? "Dead" : left < 5 ? "Empty" : left < 10 ? "Warn" : "Low") : "Empty";
            }
            return kind == "waiting" || kind == "login" ? "Needs" : "Works";
        }

        void Unflag()
        {
            seen = false;
            if (flags.Count == 0) return;
            flags.Clear();
            Paint();
        }

        // Le rythme en deux mots : « vide vers 16 h 40 » ou « tient ».
        static string Short(Dictionary<string, object> limit)
        {
            var pace = Ui.Pace(limit);
            if (pace == "") return "";
            if (pace.Contains("tient")) return "tient jusqu'au reset";
            var at = pace.IndexOf("vide vers ");
            var cut = pace.IndexOf(" (");
            return at < 0 ? "" : cut > at ? pace.Substring(at, cut - at) : pace.Substring(at);
        }

        static TextBlock Note(string text)
        {
            var note = Ui.Text(text, 11.5, "Muted");
            note.Margin = new Thickness(0, 5, 0, 0);
            note.TextWrapping = TextWrapping.Wrap;
            note.MaxWidth = 300;
            return note;
        }
    }

    // Une fenêtre couvre-t-elle tout l'écran principal (jeu, vidéo, diaporama) ? Lecture seule : rien n'est
    // activé ni déplacé. Une fenêtre seulement agrandie garde sa barre de titre et ne compte pas.
    static class FullScreen
    {
        const int Style = -16, Caption = 0x00C00000, Cloaked = 14;

        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);

        // Bureau, barre des tâches, Alt+Tab, menu Démarrer : des surfaces de Windows, parfois aussi grandes que l'écran.
        static readonly string[] shell = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
                                           "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow" };

        public static bool IsShell(IntPtr window)
        {
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            return Array.IndexOf(shell, name.ToString()) >= 0;
        }

        // Cette fenêtre couvre tout son écran, sans cadre : un vrai plein écran, pas une fenêtre agrandie.
        public static bool Covers(IntPtr window)
        {
            int hidden;
            Native.RECT rect;
            if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window) || IsShell(window)) return false;
            if (DwmGetWindowAttribute(window, Cloaked, out hidden, 4) == 0 && hidden != 0) return false;  // autre bureau virtuel
            var screen = Screens.Of(Screens.MonitorOf(window)).Bounds;
            if (screen.Right <= screen.Left || !Native.GetWindowRect(window, out rect)) return false;
            if (rect.Left > screen.Left || rect.Top > screen.Top || rect.Right < screen.Right || rect.Bottom < screen.Bottom) return false;
            // Barre des tâches masquée : une fenêtre agrandie couvre aussi l'écran.
            return !(IsZoomed(window) && (GetWindowLong(window, Style) & Caption) == Caption);
        }

        // held : la fenêtre plein écran déjà repérée. Elle le reste tant qu'on travaille sur un autre écran
        // ou qu'une surface de Windows passe devant. island : l'écran de l'îlot, le seul qui compte.
        public static bool Watch(ref IntPtr held, int self, IntPtr island)
        {
            var window = Native.GetForegroundWindow();
            int pid;
            Native.GetWindowThreadProcessId(window, out pid);
            if (pid != self && Screens.MonitorOf(window) == island && Covers(window)) { held = window; return true; }
            if (pid != self && Screens.MonitorOf(held) == island && Covers(held)
                && (window == IntPtr.Zero || IsShell(window) || Screens.MonitorOf(window) != island)) return true;
            held = IntPtr.Zero;
            return false;
        }
    }

    class Island : Window
    {
        const double Room = 230;  // hauteur de fenêtre : l'encoche dépliée sur un détail, son ombre et la loupe ; le reste est transparent et laisse passer les clics
        readonly Shell shell;
        readonly Notch notch = new Notch { Height = Room, VerticalAlignment = VerticalAlignment.Top };
        readonly Pane pane;
        readonly StackPanel chips = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Grid strip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Height = Notch.Low };
        readonly Blob blob;
        readonly DispatcherTimer folding, single, sweep;
        bool swept;
        readonly Button bubble;
        readonly TranslateTransform bubbleShift = new TranslateTransform();
        readonly Dictionary<string, Chip> byKey = new Dictionary<string, Chip>();
        readonly Dictionary<int, string> owners = new Dictionary<int, string>();
        static readonly int Self = Process.GetCurrentProcess().Id;
        Backdrop backdrop;
        IntPtr hwnd, covering;
        Display here;  // l'écran qui porte l'îlot
        readonly double span;  // largeur voulue de la fenêtre : Width suit un écran étroit, pas elle
        int callback, foreground, asked, edge, steady, listedPid;
        string listedName = "";
        bool registered, fullscreen, ready, unfolded, held;
        double widest;
        string active;
        public bool Reserved { get; private set; }
        public bool Covered { get { return fullscreen; } }  // une fenêtre en plein écran : ne rien montrer
        public string Active { get { return active; } }      // compte dont la fenêtre a le focus

        public Island(Shell shell, bool open = false, bool pinned = false)
        {
            this.shell = shell;
            clicked = open;
            Pinned = pinned;
            pane = new Pane(notch) { Height = Room, VerticalAlignment = VerticalAlignment.Top };
            Title = "Quotax";
            here = Screens.Choose(Screens.Mode, IntPtr.Zero, Self);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            ShowActivated = false;
            UseLayoutRounding = true;
            Width = span = Math.Min(1200, SystemParameters.PrimaryScreenWidth);
            Height = Room;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var shadow = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.5, Color = Colors.Black };
            shadow.Freeze();
            notch.Effect = shadow;
            notch.CacheMode = new BitmapCache();  // l'ombre n'est recalculée que si l'encoche change de largeur
            bubble = new Button
            {
                Style = Ui.Style("Bubble"), Content = "", ToolTip = "Comptes et réglages", RenderTransform = bubbleShift,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
            };
            AutomationProperties.SetName(bubble, "Comptes et réglages");
            bubble.Click += (s, e) => shell.Menus.General(bubble);
            notch.Moved += () =>
            {
                if (backdrop != null) pane.InvalidateVisual();
                bubbleShift.X = notch.DropCenter;
                bubbleShift.Y = (notch.Tall - 30) / 2;
                Restage();
                bubble.Opacity = Math.Max(0, Math.Min(1, notch.Drip * 2 - 1));
                bubble.IsHitTestVisible = notch.Drip > 0.6;
            };
            blob = new Blob(chips);
            chips.SizeChanged += (s, e) =>
            {
                if (!e.WidthChanged) return;
                notch.Span = Math.Max(110, chips.ActualWidth + 2 * Notch.Shoulder + 10);
                widest = Math.Max(widest, notch.Span);
                blob.InvalidateVisual();
            };
            folding = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Normal, (s, e) => { folding.Stop(); if (!held) clicked = false; Unfold(); }, Dispatcher);
            folding.Stop();
            single = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Input, (s, e) => { single.Stop(); shell.Show(wanted); }, Dispatcher);
            single.Stop();
            hovering = new DispatcherTimer(TimeSpan.FromMilliseconds(260), DispatcherPriority.Normal, (s, e) => { hovering.Stop(); if (hovered != null && hovered.IsMouseOver) Open(hovered); }, Dispatcher);
            hovering.Stop();
            leaving = new DispatcherTimer(TimeSpan.FromMilliseconds(160), DispatcherPriority.Normal, (s, e) => { leaving.Stop(); if (hovered == null && !(detailed != null && detailed.IsKeyboardFocusWithin)) Open(null); }, Dispatcher);
            leaving.Stop();
            sweep = new DispatcherTimer(TimeSpan.FromMilliseconds(Motion.Base), DispatcherPriority.Normal, (s, e) => { sweep.Stop(); swept = true; shell.Redraw(); swept = false; }, Dispatcher);
            sweep.Stop();
            IsKeyboardFocusWithinChanged += (s, e) => { if (!IsKeyboardFocusWithin && !IsMouseOver) clicked = false; Unfold(); };
            // Échap : referme le détail ouvert, sinon rend le focus à l'application précédente.
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Escape || e.Handled) return;
                e.Handled = true;
                if (detailed != null) { var back = detailed; Open(null); back.Focus(); }
                else { Keyboard.ClearFocus(); Unfold(); }
            };
            KeyboardNavigation.SetDirectionalNavigation(chips, KeyboardNavigationMode.Cycle);  // flèches entre les comptes
            KeyboardNavigation.SetTabNavigation(chips, KeyboardNavigationMode.Once);

            var layers = new Grid();
            layers.Children.Add(notch);
            layers.Children.Add(pane);
            layers.Children.Add(bubble);
            strip.Children.Add(blob);
            strip.Children.Add(chips);
            layers.Children.Add(strip);
            Content = layers;

            MouseEnter += (s, e) => { folding.Stop(); Unfold(); if (!Motion.Reduced) Swell(e.GetPosition(notch).X); };
            MouseMove += (s, e) =>
            {
                Magnify(e.GetPosition(chips).X);
                if (!Motion.Reduced) Motion.Run(notch, Notch.PointerProperty, e.GetPosition(notch).X, 260);  // le renflement suit, un peu en retard
            };
            MouseLeave += (s, e) => { Open(null); Magnify(double.NaN); Motion.Run(notch, Notch.BulgeProperty, 0, Motion.Long, Motion.Bounce); folding.Start(); };
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                pressed = Pointer();
                origin = Settings.Center;
                dragging = false;
                if (e.ClickCount < 2 || bubble.IsMouseOver) return;
                e.Handled = true;  // les clics suivants ne visent plus le compte
                if (e.ClickCount == 2) { single.Stop(); Spread(); }
            };
            PreviewMouseMove += Drag;
            PreviewMouseLeftButtonUp += Release;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                callback = Native.RegisterWindowMessage("MultiClaudeAppBar");
                HwndSource.FromHwnd(hwnd).AddHook(Hook);
                Place(Settings.Reserve);
                if (Look.Now.Tint != null && !Saver.On) pane.Backdrop = backdrop = new Backdrop(hwnd, Look.Now.Tint.Value, pane.InvalidateVisual);
            };
            StateChanged += (s, e) =>
            {
                if (WindowState != WindowState.Minimized) return;
                WindowState = WindowState.Normal;
                Summon();
            };
            // Clic sur l'icône de la barre des tâches. Windows active aussi l'îlot quand une autre fenêtre se ferme : l'ignorer.
            Activated += (s, e) => { if (ready && Native.PointerOnTaskbar()) Summon(); };
            ContextMenu = new ContextMenu();
            ContextMenuOpening += (s, e) => { e.Handled = true; shell.Menus.General(strip); };
            var slow = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (s, e) => { if (!fullscreen && !dragging) Settle(Reserved ? edge : here.Work.Top); }, Dispatcher);
            var quick = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) => { WatchScreen(); WatchFullscreen(); WatchForeground(); }, Dispatcher);
            Microsoft.Win32.SystemEvents.SessionSwitch += Lock;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += Plugged;
            Microsoft.Win32.SystemEvents.PowerModeChanged += Woke;
            Closed += (s, e) =>
            {
                hovering.Stop();
                leaving.Stop();
                Follow(false);
                foreach (var chip in byKey.Values) chip.Rest(true);  // ses vagues s'arrêtent avec lui
                Microsoft.Win32.SystemEvents.SessionSwitch -= Lock;  // événements globaux : ils garderaient l'îlot en mémoire
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= Plugged;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= Woke;
                slow.Stop();
                quick.Stop();
                folding.Stop();
                single.Stop();
                sweep.Stop();
                if (backdrop != null) backdrop.Stop();
                Release();
            };
        }

        double Scale { get { var source = PresentationSource.FromVisual(this); return source == null ? 1 : source.CompositionTarget.TransformToDevice.M11; } }

        // Un écran avec une autre définition : la fenêtre se redessine à la bonne taille, puis se replace.
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            Dispatcher.BeginInvoke(new Action(() => { if (hwnd != IntPtr.Zero) Retarget(true); }));
        }

        // Écran branché ou débranché, résolution ou échelle changée, réveil de la veille : tout se relit.
        void Plugged(object sender, EventArgs e) { Dispatcher.BeginInvoke(new Action(() => { if (hwnd != IntPtr.Zero) Retarget(true); })); }

        void Woke(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) Plugged(sender, e);
        }

        // Au survol, au clavier ou tant qu'un menu est ouvert : la goutte sort (et les noms, en icônes seules).
        void Unfold()
        {
            if (held) return;  // un menu est ouvert : ne pas bouger sous lui
            // Le focus laissé par un clic ne compte pas : l'îlot resterait déplié.
            bool keyboard = IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            var grow = Settings.Grow;
            bool open = grow == "always" || Pinned || (grow == "hover" && (IsMouseOver || keyboard)) || (grow == "click" && clicked);
            if (open == unfolded) return;
            unfolded = open;
            Fold();
            notch.Wobble(open && IsMouseOver ? Mouse.GetPosition(notch).X : double.NaN);
            // En se repliant, un grand rebond couperait le contenu : le ressort retenu suffit.
            Lift();
        }

        // La hauteur de l'îlot : repos, déplié, ou celle du détail ouvert. Il grandit en rebondissant.
        public void Lift()
        {
            double rest = unfolded ? Notch.High : Notch.Low;
            if (Math.Abs(rest - tallTarget) >= 0.5)
            {
                Motion.Run(notch, Notch.TallProperty, rest, Motion.Long, rest > tallTarget ? Motion.Bounce : Motion.Stretch);
                Motion.Run(notch, Notch.DripProperty, unfolded ? 1 : 0, unfolded ? Motion.Long : 260, unfolded ? Motion.Bounce : Motion.Soft, unfolded ? 90 : 0);
                tallTarget = rest;
            }
            // Seule la carte ouverte fait descendre l'îlot, en rebondissant ; refermée, la languette remonte.
            double deep = detailed == null ? 0 : Math.Min(Room - 24, Math.Max(rest, detailed.DetailHeight));
            if (Math.Abs(deep - tabTarget) < 0.5) return;
            bool grow = deep > tabTarget;
            if (tabTarget <= 0) { notch.SetValue(Notch.TabTallProperty, rest); Track(true); }  // elle part du bord de l'îlot, sous la carte
            tabTarget = deep;
            Follow(true);
            Motion.Run(notch, Notch.TabTallProperty, deep <= 0 ? rest : deep, Motion.Long, grow ? Motion.Bounce : Motion.Stretch, 0,
                (s, e) => { if (tabTarget <= 0) { notch.BeginAnimation(Notch.TabTallProperty, null); notch.SetValue(Notch.TabTallProperty, 0.0); Follow(false); } });
        }
        double tallTarget = Notch.Low, tabTarget;

        // La carte ouverte descend avec la languette ; les autres gardent la hauteur de l'îlot, en haut.
        void Restage()
        {
            strip.Height = notch.Deepest;
            blob.Row = notch.Tall;
            foreach (var chip in chips.Children.OfType<Chip>()) chip.Stage.Height = (chip == detailed ? Math.Max(notch.Tall, notch.TabTall) : notch.Tall) - 6;
        }
        Chip tabbed;

        // La languette suit sa carte, 3 points plus large de chaque côté, avec un petit ressort : d'une carte à
        // l'autre elle glisse au lieu de sauter. Le ressort ne tourne que pendant qu'une carte est ouverte.
        double pullLeft, pullRight;
        TimeSpan lastFrame;
        bool following;

        bool Target(out double left, out double right)
        {
            if (detailed != null) tabbed = detailed;
            left = right = 0;
            if (tabbed == null || !tabbed.IsVisible || notch.ActualWidth <= 0) return false;
            double middle = notch.ActualWidth / 2;
            left = tabbed.TranslatePoint(new Point(0, 0), notch).X - middle - 3;
            right = left + tabbed.ActualWidth + 6;
            return true;
        }

        void Track(bool now)
        {
            double left, right;
            if (!Target(out left, out right)) return;
            notch.TabLeft = left;
            notch.TabRight = right;
            pullLeft = pullRight = 0;
        }

        void Follow(bool on)
        {
            if (on == following) return;
            following = on;
            lastFrame = TimeSpan.Zero;
            if (on) CompositionTarget.Rendering += Spring;
            else CompositionTarget.Rendering -= Spring;
        }

        void Spring(object sender, EventArgs e)
        {
            double left, right;
            if (!Target(out left, out right)) return;
            if (Motion.Reduced) { notch.TabLeft = left; notch.TabRight = right; return; }
            var time = ((RenderingEventArgs)e).RenderingTime;
            double step = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Max(0, Math.Min(0.05, (time - lastFrame).TotalSeconds));
            lastFrame = time;
            if (step <= 0) return;
            const double stiff = 520, damp = 30;  // un peu sous l'amortissement critique : un léger rebond
            double nextLeft = notch.TabLeft, nextRight = notch.TabRight;
            pullLeft += ((left - nextLeft) * stiff - pullLeft * damp) * step;
            pullRight += ((right - nextRight) * stiff - pullRight * damp) * step;
            nextLeft += pullLeft * step;
            nextRight += pullRight * step;
            if (Math.Abs(nextLeft - notch.TabLeft) > 0.05) notch.TabLeft = nextLeft;
            if (Math.Abs(nextRight - notch.TabRight) > 0.05) notch.TabRight = nextRight;
        }

        // --- Le détail d'un compte. Survol : un court délai évite d'ouvrir en passant ; d'un compte à
        // l'autre, il suit sans attendre. Il se referme quand le pointeur quitte les comptes.
        Chip detailed, hovered;
        DispatcherTimer hovering, leaving;

        public void Flag(Dictionary<string, object> alert)
        {
            Chip chip;
            if (byKey.TryGetValue(Shell.KeyOf(alert), out chip)) { chip.Flag(alert); Peek(chip, alert); }
        }

        // --- Ouverture d'office : un événement important (quota sous 5 %, session qui attend, connexion expirée)
        // ouvre le détail du compte quelques secondes, avec le même rebond que le survol, puis le referme.
        // Jamais si le pointeur ou le clavier est sur l'îlot, si un détail est déjà ouvert, pendant un plein
        // écran ou un masquage ; au plus une fois par compte toutes les quelques minutes. Le focus n'est jamais pris.
        const int PeekSeconds = 7, PeekPause = 4 * 60;
        readonly Dictionary<string, DateTime> peeked = new Dictionary<string, DateTime>();
        DispatcherTimer peeking;
        Chip peekChip;

        public static bool Important(Dictionary<string, object> alert)
        {
            var kind = Ui.Str(alert, "kind");
            if (kind == "waiting" || kind == "login") return true;
            if (kind != "low") return false;
            var text = Ui.Str(alert, "text");
            text = text.Substring(text.LastIndexOf(" : ") + 1);
            var digits = new string(text.SkipWhile(ch => !char.IsDigit(ch)).TakeWhile(char.IsDigit).ToArray());
            int left;
            return int.TryParse(digits, out left) && left < 5;
        }

        void Peek(Chip chip, Dictionary<string, object> alert)
        {
            if (!Settings.AutoExpand || !Important(alert) || fullscreen || away || locked || dragging || held) return;
            if (detailed != null || hovered != null || IsMouseOver || IsKeyboardFocusWithin || chip.Leaving) return;
            DateTime last;
            if (peeked.TryGetValue(chip.Key, out last) && (DateTime.Now - last).TotalSeconds < PeekPause) return;
            peeked[chip.Key] = DateTime.Now;
            peekChip = chip;
            Open(chip);
            if (peeking == null) peeking = new DispatcherTimer(TimeSpan.FromSeconds(PeekSeconds), DispatcherPriority.Normal, (s, e) => EndPeek(), Dispatcher);
            peeking.Stop();
            peeking.Start();
        }

        void EndPeek()
        {
            peeking.Stop();
            var chip = peekChip;
            peekChip = null;
            // Le pointeur est arrivé entre-temps : c'est devenu un survol ordinaire, il se referme à son départ.
            if (chip == null || detailed != chip || IsMouseOver || hovered != null || chip.IsKeyboardFocusWithin) return;
            Open(null);
        }

        // Une alerte effacée depuis la notification disparaît aussi de sa carte.
        public void Dismiss(Dictionary<string, object> alert)
        {
            Chip chip;
            if (byKey.TryGetValue(Shell.KeyOf(alert), out chip)) chip.Drop(Ui.Int(alert, "id"));
        }

        public void Hover(Chip chip)
        {
            leaving.Stop();
            hovered = chip;
            if (dragging || held) return;
            if (detailed != null) { Open(chip); return; }
            hovering.Stop();
            hovering.Start();
        }

        public void Away(Chip chip)
        {
            if (hovered == chip) { hovered = null; hovering.Stop(); }
            leaving.Stop();
            leaving.Start();
        }

        public void Open(Chip chip)
        {
            hovering.Stop();
            leaving.Stop();
            if (chip == detailed) return;
            if (detailed != null) detailed.Open(false);
            // Une carte restée ouverte par erreur (refermée pendant qu'elle partait) ne doit pas rester grande et vide.
            foreach (var other in chips.Children.OfType<Chip>()) if (other != chip && other.Detailed) other.Open(false);
            detailed = chip;
            if (chip != null) chip.Open(true);
            if (backdrop != null) pane.InvalidateVisual();
            Lift();
            // D'une carte à l'autre de même hauteur, rien ne s'anime : placer la languette et les hauteurs tout de suite.
            Restage();
            if (chip != null && IsMouseOver) notch.Wobble(Mouse.GetPosition(notch).X);
        }

        // Un clic passe à la fenêtre du compte. Réglage « au clic » : le premier agrandit d'abord l'îlot.
        // Hors clavier, il attend un instant : un double-clic agrandit l'îlot et ne doit ouvrir aucune fenêtre.
        bool clicked;
        string wanted;
        public void Press(string key)
        {
            if (Settings.Grow == "click" && !unfolded) { clicked = true; Unfold(); return; }
            if (IsMouseOver) notch.Wobble(Mouse.GetPosition(notch).X);
            single.Stop();
            if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) { shell.Show(key); return; }
            wanted = key;
            single.Start();
        }

        // Double-clic : le grand affichage, avec aussi les comptes fermés ; un autre double-clic le replie.
        public void Spread()
        {
            if (!Pinned) { Pin(true); return; }
            Pinned = clicked = false;
            Refold();
            shell.Redraw();
        }

        // Raccourci « atteindre l'îlot » : le montre s'il était masqué et met le focus clavier sur le premier compte.
        public void FocusFirst()
        {
            if (away) Toggle();
            Activate();
            var first = chips.Children.OfType<Chip>().FirstOrDefault(c => !c.Leaving);
            if (first == null) { Summon(); return; }
            Keyboard.Focus(first);
        }

        // Le menu général, sans passer par la souris.
        public void Summon()
        {
            Activate();
            shell.Menus.General(strip);
        }

        public FrameworkElement Bubble { get { return bubble; } }
        public FrameworkElement Strip { get { return strip; } }
        public bool Unfolded { get { return unfolded; } }

        // Agrandi par un double-clic ou depuis le menu : il le reste jusqu'au prochain double-clic ou « Réduire ».
        public bool Pinned { get; private set; }

        public void Pin(bool on)
        {
            Pinned = on;
            if (!on)
            {
                clicked = false;
                if (Settings.Grow == "always") Settings.Grow = "never";
            }
            Refold();
            shell.Redraw();  // les comptes fermés entrent ou sortent
        }

        // Un réglage d'agrandissement vient de changer, menu ouvert : l'appliquer sans attendre sa fermeture.
        public void Refold()
        {
            bool was = held;
            held = false;
            if (Settings.Grow == "click" && !Pinned) clicked = clicked && unfolded;
            Unfold();
            held = was;
        }

        // Nouveau réglage d'animation : le montrer tout de suite.
        public void Preview()
        {
            notch.Wobble();
            foreach (var chip in byKey.Values) chip.Restart();
            shell.Redraw();
        }

        // Nouvel effet de verre, mêmes couleurs : remplacer seulement le fond.
        public void Reglass()
        {
            if (backdrop != null) backdrop.Stop();
            pane.Backdrop = backdrop = Look.Now.Tint == null || Saver.On ? null : new Backdrop(hwnd, Look.Now.Tint.Value, pane.InvalidateVisual);
            pane.InvalidateVisual();
        }

        public bool Shows(string key) { return chips.Children.OfType<Chip>().Any(c => c.Key == key); }

        public void Hold(bool on)
        {
            held = on;
            if (on) Open(null);  // un menu s'ouvre : le détail se referme
            if (!on && !IsMouseOver) clicked = false;
            if (!on && IsKeyboardFocusWithin) Keyboard.ClearFocus();
            Unfold();
        }

        void Fold()
        {
            var all = chips.Children.OfType<Chip>().ToList();
            for (int k = 0; k < all.Count; k++)
            {
                all[k].Brief.Mark(all.Count(c => c.App == all[k].App) > 1);
                all[k].Fold(unfolded, k);
            }
        }

        // Le bord se gonfle d'un coup sous le pointeur qui arrive.
        void Swell(double x)
        {
            notch.BeginAnimation(Notch.PointerProperty, null);
            notch.SetValue(Notch.PointerProperty, x);
            Motion.Run(notch, Notch.BulgeProperty, 1, Motion.Long, Motion.Bounce);
        }

        void Flow() { blob.Go(chips.Children.OfType<Chip>().ToList().FindIndex(c => c.Key == active)); }

        // Loupe : les cercles grossissent en cloche autour du pointeur.
        void Magnify(double x)
        {
            if (Motion.Reduced || dragging) return;
            foreach (var chip in chips.Children.OfType<Chip>())
            {
                double distance = (x - chip.Cell.TranslatePoint(new Point(20, 20), chips).X) / 50;
                chip.Cell.Ring.Magnify(double.IsNaN(x) ? 1 : 1 + 0.1 * Math.Exp(-distance * distance));
            }
        }

        // --- Place à l'écran
        public void Place(bool reserve)
        {
            Reserved = reserve;
            Settings.Reserve = reserve;
            if (!reserve) { Release(); Settle(here.Work.Top); return; }
            var data = Bar();
            if (!registered)
            {
                data.uCallbackMessage = callback;
                Native.SHAppBarMessage(Native.ABM_NEW, ref data);
                registered = true;
            }
            int tall = (int)Math.Round((Notch.Low + 4) * here.Scale);
            data.uEdge = Native.ABE_TOP;
            data.rc.Left = here.Bounds.Left;
            data.rc.Right = here.Bounds.Right;
            data.rc.Top = here.Bounds.Top;
            data.rc.Bottom = data.rc.Top + tall;
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref data);
            data.rc.Bottom = data.rc.Top + tall;
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
            Settle(data.rc.Top);
        }

        // Centré sur son écran, à la définition de cet écran, sans jamais en déborder.
        void Settle(int top)
        {
            edge = top;
            double scale = here.Scale;
            int width = Math.Min((int)Math.Round(span * scale), here.Width);
            int left = Screens.Fit(here.Middle, width, here.Bounds.Left, here.Bounds.Right);  // toujours au milieu, comme une encoche
            Native.SetWindowPos(hwnd, Native.Topmost, left, top, width, (int)Math.Round(Room * scale), Native.NoActivate);
        }

        static bool Same(Native.RECT a, Native.RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

        // L'écran voulu a changé (réglage, pointeur, fenêtre active), ou le sien a changé de taille ou d'échelle : s'y replacer.
        // Sa place réservée est rendue à l'ancien écran avant d'être prise sur le nouveau.
        void Retarget(bool force)
        {
            var want = Screens.Choose(Screens.Mode, here.Handle, Self);
            bool moved = want.Handle != here.Handle;
            if (!moved && !force && want.Dpi == here.Dpi && Same(want.Bounds, here.Bounds) && Same(want.Work, here.Work)) { steady = 0; return; }
            if (moved && !force && !Gone())
            {
                // Pas sous un menu ni un détail ouvert, et seulement si le choix tient deux relevés de suite.
                if (held || detailed != null || dragging || ++steady < 2) return;
            }
            steady = 0;
            here = want;
            if (Reserved) Release();
            Place(Reserved);
        }

        bool Gone() { return Screens.Of(here.Handle).Handle == IntPtr.Zero; }

        // Le choix de l'écran vient de changer dans les réglages.
        public void Reposition() { Retarget(true); }

        void WatchScreen()
        {
            if (hwnd != IntPtr.Zero) Retarget(false);
        }

        // --- Déplacement le long du bord
        Point pressed;
        double origin;
        bool dragging;

        static Point Pointer()
        {
            Native.POINT point;
            Native.GetCursorPos(out point);
            return new Point(point.X, point.Y);
        }

        // L'îlot reste centré : le glisser ne le déplace plus.
        void Drag(object sender, MouseEventArgs e)
        {
            return;
#pragma warning disable 0162
            if (e.LeftButton != MouseButtonState.Pressed) return;
            double moved = Pointer().X - pressed.X;
            if (!dragging && Math.Abs(moved) < 8 * Scale) return;
            dragging = true;
            Open(null);
            if (Mouse.Captured == null) Mouse.Capture(this);  // garder le geste si le pointeur sort de l'îlot
            Settings.Center = Math.Max(0.02, Math.Min(0.98, origin + moved / here.Width));
            Settle(edge);
#pragma warning restore 0162
        }

        void Release(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            e.Handled = true;  // un déplacement n'est pas un clic
            if (Mouse.Captured != null) Mouse.Captured.ReleaseMouseCapture();
            Settings.SaveCenter();
        }

        public void Recenter()
        {
            Settings.Center = 0.5;
            Settings.SaveCenter();
            Settle(edge);
        }

        Native.APPBARDATA Bar()
        {
            var data = new Native.APPBARDATA();
            data.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            data.hWnd = hwnd;
            return data;
        }

        void Release()
        {
            if (!registered) return;
            var data = Bar();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
            registered = false;
        }

        IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != callback) return IntPtr.Zero;
            if (wParam.ToInt32() == Native.ABN_POSCHANGED && Reserved) Place(true);
            handled = true;
            return IntPtr.Zero;
        }

        // Une vidéo, un jeu ou un diaporama en plein écran : l'îlot s'efface, sans prendre le focus.
        public void WatchFullscreen()
        {
            int state;
            bool presenting = Native.SHQueryUserNotificationState(out state) == 0 && state == 4;  // mode présentation de Windows
            shell.Presenting(presenting);
            bool covered = FullScreen.Watch(ref covering, Self, here.Handle);
            bool on = ((covered || presenting) && Settings.HideFullscreen) || Listed();
            if (on == fullscreen) return;
            fullscreen = on;
            Shade();
            if (!on) shell.Ring();  // les alertes retenues
        }

        // Masqué par le raccourci clavier ou par un plein écran : transparent, sans clic, au repos.
        bool away;
        void Shade()
        {
            bool off = fullscreen || away;
            Motion.Run(this, OpacityProperty, off ? 0 : 1, Motion.Base);
            IsHitTestVisible = !off;
            Rest();
        }

        // Raccourci clavier ou icône de la zone de notification : masque l'îlot (et rend sa place réservée) ou le remet.
        public bool Hidden { get { return away; } }
        public void Toggle()
        {
            away = !away;
            if (away) Release(); else Place(Reserved);
            Shade();
            if (!away) shell.Ring();
        }

        // Raccourci « agrandir ou réduire » : l'îlot réapparaît d'abord s'il était masqué.
        public void Expand()
        {
            if (away) { away = false; Shade(); }
            Spread();
        }

        // Un programme de la liste est devant, sur l'écran de l'îlot.
        bool Listed()
        {
            var apps = Settings.HideApps;
            if (apps == "") return false;
            var window = Native.GetForegroundWindow();
            int pid;
            Native.GetWindowThreadProcessId(window, out pid);
            if (pid == Self || pid == 0) { listedPid = 0; return false; }
            if (Screens.MonitorOf(window) != here.Handle) return false;
            if (pid != listedPid) { listedPid = pid; listedName = Hiders.NameOf(pid); }
            return Hiders.Has(apps, listedName);
        }

        // Personne ne regarde : plus de vague ni de lecture de l'écran.
        bool locked;
        void Rest()
        {
            foreach (var chip in byKey.Values) chip.Rest(fullscreen || away || locked);
            if (backdrop != null) backdrop.Paused = fullscreen || away || locked;
        }

        void Lock(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) locked = true;
            else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) locked = false;
            else return;
            Rest();
        }

        // Le compte dont la fenêtre a le focus est mis en avant. Sans fenêtre IA visible au premier plan
        // (bureau, autre application, fenêtre réduite), plus aucun compte n'est mis en avant.
        void WatchForeground()
        {
            if (!ready) return;
            var window = Native.GetForegroundWindow();
            int pid;
            Native.GetWindowThreadProcessId(window, out pid);
            if (pid == Self) return;  // nos menus : garder le dernier compte
            if (window == IntPtr.Zero || !Native.IsWindowVisible(window) || Native.IsIconic(window)) pid = 0;
            if (pid == foreground) return;
            string key = null;
            if (pid != 0 && !owners.TryGetValue(pid, out key) && IsClient(pid))
            {
                if (pid != asked) { asked = pid; shell.Engine.Send("do", "scan"); }  // fenêtre tout juste ouverte
                return;
            }
            foreground = pid;
            active = key;
            foreach (var chip in byKey.Values) chip.Highlight(chip.Key == key);
            Chip looked;
            if (key != null && byKey.TryGetValue(key, out looked)) looked.Looked();  // « a terminé » : sa fenêtre est sous les yeux
            Flow();
        }

        static bool IsClient(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return new[] { "claude", "chatgpt", "antigravity" }.Contains(process.ProcessName.ToLowerInvariant());
            }
            catch (Exception error)
            {
                if (error is ArgumentException || error is InvalidOperationException) return false;
                throw;
            }
        }

        // Position de l'encoche en pixels réels, pour que les boîtes s'ouvrent juste dessous, sur le même écran.
        public Rect Bounds()
        {
            Native.RECT rect;
            Native.GetWindowRect(hwnd, out rect);
            double scale = here.Scale, middle = (rect.Left + rect.Right) / 2.0;
            return new Rect(middle - notch.Span * scale / 2, rect.Top, notch.Span * scale, Notch.High * scale);
        }

        // Un compte fermé, absent de la barre compacte, qu'un clic peut ouvrir depuis l'îlot agrandi.
        bool Launches(string key, bool running) { return Pinned && !running && Settings.BarMode(key) == "open"; }

        TextBlock nobody;

        public void Apply(Dictionary<string, object> state)
        {
            foreground = 0;  // réévaluer avec les processus à jour
            owners.Clear();
            var seen = new List<string>();
            foreach (var app in Ui.List(state, "apps"))
                foreach (var account in Ui.List(app, "accounts"))
                {
                    var key = Shell.KeyOf(account);
                    seen.Add(key);
                    Chip chip;
                    if (!byKey.TryGetValue(key, out chip)) { chip = new Chip(key, shell); chip.Rest(fullscreen || locked); byKey[key] = chip; }
                    chip.Apply(account, Launches(key, Ui.Flag(account, "running")));
                    foreach (var pid in (IEnumerable)account["pids"]) owners[Convert.ToInt32(pid)] = key;
                }
            ready = true;
            Unfold();
            var shown = seen.Where(k => { var mode = Settings.BarMode(k); return mode == "always" || (mode == "open" && byKey[k].Running) || Launches(k, byKey[k].Running); }).ToList();
            var before = chips.Children.OfType<Chip>().ToList();
            foreach (var chip in before.Where(c => shown.Contains(c.Key))) chip.Stay();
            if (chips.Children.Count > 0 && shown.SequenceEqual(before.Select(c => c.Key))) { Fold(); return; }
            // Ceux qui partent se referment d'abord ; la liste est refaite juste après.
            var gone = before.Where(c => !shown.Contains(c.Key)).ToList();
            if (gone.Count > 0 && shown.Count > 0 && !swept && !Motion.Reduced)
            {
                foreach (var chip in gone) chip.Leave();
                Fold();
                if (!sweep.IsEnabled) { sweep.Interval = Motion.Span(Motion.Base); sweep.Start(); }
                return;
            }
            chips.Children.Clear();
            foreach (var key in shown)
            {
                var chip = byKey[key];
                chips.Children.Add(chip);
                if (!before.Contains(chip) && before.Count > 0 && !Motion.Reduced)
                    chip.Arrive();
                else chip.Stay();
            }
            Fold();
            notch.Wobble();
            Flow();
            if (shown.Count > 0) return;
            if (nobody == null) { nobody = Ui.Text("Aucun compte ouvert", 13, "Muted"); nobody.Margin = new Thickness(14, 0, 14, 0); }
            chips.Children.Add(nobody);
        }
    }
}
