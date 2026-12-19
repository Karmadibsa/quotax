// Les styles de l'îlot : noir, blanc, ou verre teinté qui floute ce qui passe derrière.
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    class Look
    {
        public string Key, Label;
        public bool Light;
        public Color? Tint;  // seulement pour le verre
        Dictionary<string, string> colors = new Dictionary<string, string>();

        static Look Make(string key, string label, string colors, bool light = false)
        {
            return new Look { Key = key, Label = label, Light = light, colors = colors.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToDictionary(c => c.Split('=')[0], c => c.Split('=')[1]) };
        }

        // Sur du verre, le fond varie : textes et niveaux plus clairs, pour rester lisibles devant une page blanche.
        static Look Glass(string key, string label, byte r, byte g, byte b, string surface)
        {
            var look = Make(key, label, "Ink=#FFFFFF Muted=#E2E2E8 Track=#48FFFFFF Edge=#66FFFFFF Spot=#14FFFFFF Plenty=#8DF5B0 Low=#FFE66B Warn=#FFB060 Empty=#FF7A70 Dead=#E0303A " + surface);
            look.Tint = Color.FromRgb(r, g, b);
            return look;
        }

        public static readonly Look[] All =
        {
            Make("black", "Noir", ""),
            Make("white", "Blanc", "Ground=#FFFFFF Surface=#FFFFFF Raised=#ECECEF Spot=#E9E9ED Line=#DCDCE0 Track=#D6D6DB Edge=#7C7C85 Ink=#1B1B1E Muted=#5A5A62 "
                 + "Claude=#B04418 Codex=#2A5BCB Antigravity=#0C766C Focus=#1B1B1E PrimaryFill=#1B1B1E OnPrimary=#FFFFFF Glow=#000000 Needs=#F07800 Works=#1F9D55 Plenty=#14803C Low=#B98900 Warn=#E06A00 Empty=#D3261A Dead=#7E0A12", true),
            Glass("glass", "Verre", 22, 23, 27, "Surface=#1C1D20 Raised=#33353A Line=#3D3F45"),
            Glass("blue", "Verre bleu", 8, 26, 58, "Surface=#131C2C Raised=#25344D Line=#324563"),
            Glass("violet", "Verre violet", 34, 16, 58, "Surface=#1E172C Raised=#372B4E Line=#483A63"),
            Glass("rose", "Verre rose", 54, 14, 34, "Surface=#291721 Raised=#48293A Line=#5C384B"),
            Glass("green", "Verre vert", 8, 38, 30, "Surface=#12211D Raised=#233A34 Line=#304C44"),
        };

        public static Look Now = All[0];

        // Contraste élevé de Windows : uniquement les couleurs du système, choisies par l'utilisateur.
        static Dictionary<string, string> Contrast()
        {
            Func<Color, string> hex = c => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            string back = hex(SystemColors.WindowColor), text = hex(SystemColors.WindowTextColor), accent = hex(SystemColors.HotTrackColor),
                   mute = hex(SystemColors.GrayTextColor), select = hex(SystemColors.HighlightColor);
            return new Dictionary<string, string>
            {
                { "Ground", back }, { "Surface", back }, { "Raised", back }, { "Spot", back }, { "Glow", text }, { "Line", text }, { "Track", back },
                { "Edge", text }, { "Ink", text }, { "Muted", text }, { "Focus", select }, { "PrimaryFill", text }, { "OnPrimary", back },
                { "Claude", accent }, { "Codex", accent }, { "Antigravity", accent }, { "Plenty", accent }, { "Low", text }, { "Warn", text },
                { "Empty", text }, { "Dead", mute }, { "Needs", select }, { "Works", accent },
            };
        }

        // Facteur de « Taille du texte » de Windows (100 à 225 %), 1 si non réglé.
        public static double TextScale()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility"))
                {
                    var value = key == null ? null : key.GetValue("TextScaleFactor");
                    if (value is int) return Math.Max(1, Math.Min(2.25, (int)value / 100.0));
                }
            }
            catch (Exception) { }
            return 1;
        }

        // Couleur d'ensemble, pour les vignettes des réglages.
        public Color Shade
        {
            get
            {
                if (Tint == null) return Light ? Colors.White : Colors.Black;
                var c = Tint.Value;
                return Color.FromRgb((byte)(c.R + 50), (byte)(c.G + 50), (byte)(c.B + 50));
            }
        }

        // Charge le thème avec les couleurs du style choisi, pour l'îlot, les menus et les boîtes.
        public static void Use(string key)
        {
            bool contrast = SystemParameters.HighContrast;
            Now = contrast ? All[0] : All.FirstOrDefault(l => l.Key == key) ?? All[0];
            string theme;
            using (var reader = new StreamReader(typeof(Look).Assembly.GetManifestResourceStream("theme.xaml"))) theme = reader.ReadToEnd();
            var colors = new Dictionary<string, string>(Now.colors);
            if (Now.Tint != null && Depth.Now.Clear) { colors["Plenty"] = "#B8FFD0"; colors["Low"] = "#FFEF94"; colors["Warn"] = "#FFC58A"; colors["Empty"] = "#FF958C"; colors["Dead"] = "#F04850"; colors["Muted"] = "#FFFFFF"; }
            if (contrast) colors = Contrast();
            foreach (var color in colors)
                theme = Regex.Replace(theme, "(<SolidColorBrush x:Key=\"" + color.Key + "\" Color=\")[^\"]+", "${1}" + color.Value);
            // Taille du texte de Windows (Accessibilité > Taille du texte) : les polices du thème la suivent.
            double zoom = TextScale();
            if (zoom > 1.001)
                theme = Regex.Replace(theme, "FontSize=\"([0-9.]+)\"", m => "FontSize=\"" + (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * zoom).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "\"");
            // Les durées du thème sont des noms : elles suivent les réglages d'animation.
            foreach (var span in new Dictionary<string, int> { { "Quick", Motion.Quick }, { "Base", Motion.Base }, { "Slow", Motion.Slow } })
                theme = theme.Replace("Duration=\"" + span.Key + "\"", "Duration=\"" + Motion.Span(span.Value) + "\"");
            var merged = Application.Current.Resources.MergedDictionaries;
            merged.Clear();
            Ui.Theme = (ResourceDictionary)XamlReader.Parse(theme);
            merged.Add(Ui.Theme);
        }
    }

    // Jusqu'où va le verre : flou, clarté maximale sous le texte, part de teinte, courbure et irisation des bords.
    class Depth
    {
        public string Label;
        public int Blur;         // rayon, en points lus (un pour 4 x 4 pixels)
        public double Rim = 16;  // largeur du bord courbé
        public double Cap, Fade; // clarté maximale ; plus Fade est petit, plus le fond passe tel quel
        public double Tint, Bend, Prism;
        public bool Clear;       // textes encore plus clairs, sur un halo sombre

        public static double Pixels = Zoom();  // pixels par unité : 1,5 sur un écran réglé à 150 %

        static double Zoom()
        {
            using (var screen = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return screen.DpiX / 96;
        }

        public static void Halo(UIElement text)
        {
            if (Look.Now.Tint == null || !Now.Clear) return;
            text.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
            text.CacheMode = new BitmapCache(Pixels);  // sinon le halo serait redessiné à chaque ondulation voisine
        }

        public static readonly Depth[] All =
        {
            new Depth { Label = "Léger", Blur = 5, Cap = 38, Fade = 90, Tint = 1, Bend = 6, Prism = 0 },
            new Depth { Label = "Moyen", Blur = 4, Cap = 56, Fade = 62, Tint = 0.85, Bend = 14, Prism = 0.06 },
            new Depth { Label = "Poussé", Blur = 4, Cap = 100, Fade = 100, Tint = 0.65, Bend = 24, Prism = 0.14, Clear = true },
            new Depth { Label = "Verre liquide (moins lisible sur fond clair)", Blur = 3, Cap = 125, Fade = 115, Tint = 0.35, Bend = 64, Prism = 0.3, Rim = 25, Clear = true },
        };

        public static Depth Now { get { return All[Math.Max(0, Math.Min(All.Length - 1, Settings.Glass))]; } }
    }

    // Le contour de l'îlot à un instant donné, en unités de la fenêtre.
    struct Shape
    {
        public double Width, Height, Span, Tall, Drop;
        public double[] Wave;  // décalage du bord bas pour chaque colonne, ou null s'il est droit
    }

    // Le fond du verre : la bande d'écran derrière l'îlot est lue en petit, floutée, puis courbée près des
    // bords comme à travers une lentille. Lecture rapide quand l'écran bouge, lente quand il est immobile.
    // L'image reste en mémoire, rien n'est enregistré.
    class Backdrop
    {
        const int Small = 4, Quick = 66, Calm = 250, Still = 500;  // un point lu pour 4 x 4 pixels ; millisecondes
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int fw, int fh, int op);

        class Scene { public byte[] Vivid, Toned; public int Wide, Tall; }

        readonly IntPtr window;
        readonly Depth depth = Depth.Now;
        readonly Action show;
        readonly DispatcherTimer timer;
        readonly byte[][] tones = new byte[3][];  // par couleur : clarté d'entrée vers clarté adoucie
        byte[] last;
        int quiet, reading;
        Scene scene;
        Shape shape;
        public bool Paused;

        // L'îlot est retiré des captures d'écran, sinon il se refléterait dans son propre verre.
        public Backdrop(IntPtr window, Color tint, Action show)
        {
            this.window = window;
            this.show = show;
            var add = new double[] { tint.B, tint.G, tint.R };
            for (int c = 0; c < 3; c++)
                tones[c] = Enumerable.Range(0, 256).Select(v => (byte)(add[c] * depth.Tint + depth.Cap * (1 - Math.Exp(-v / depth.Fade)))).ToArray();
            if (!SetWindowDisplayAffinity(window, 0x11)) return;  // Windows trop ancien : la teinte seule
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(Calm), DispatcherPriority.Background, (s, e) => Read(), Dispatcher.CurrentDispatcher);
            timer.Start();
            Read();
        }

        public void Stop() { if (timer != null) timer.Stop(); }

        // Le verre pour cette forme, dessiné dans la même image qu'elle ; null tant que l'écran n'a pas été lu.
        public WriteableBitmap Fit(Shape now)
        {
            bool bent = !now.Equals(shape);
            shape = now;
            if (scene == null || now.Width <= 0) return null;
            if (bent || cols == 0) Paint(true);
            return glass;
        }

        void Read()
        {
            if (Paused || Interlocked.CompareExchange(ref reading, 1, 0) != 0) return;
            Native.RECT at;
            Native.GetWindowRect(window, out at);
            var now = shape;
            ThreadPool.QueueUserWorkItem(state =>
            {
                bool changed = false;
                try
                {
                    int w = Math.Max(2, (at.Right - at.Left) / Small), h = Math.Max(2, (at.Bottom - at.Top) / Small);
                    var raw = Grab(at, w, h);
                    changed = raw != null && Differs(raw, last, w, h, now);
                    if (changed)
                    {
                        last = raw;
                        var next = Develop(Smooth(Smooth(raw, w, h, depth.Blur), w, h, depth.Blur), w, h);
                        timer.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            bool first = scene == null;
                            scene = next;
                            if (first) show(); else if (cols > 0) Paint(false);
                        }), DispatcherPriority.Render);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref reading, 0);
                    quiet = changed ? 0 : quiet + 1;
                    var pace = TimeSpan.FromMilliseconds(quiet < 8 ? Quick : quiet < 30 ? Calm : Still);
                    timer.Dispatcher.BeginInvoke(new Action(() => { if (timer.Interval != pace) timer.Interval = pace; }));
                }
            });
        }

        // Ce qui bouge à côté de l'îlot ne se voit pas dans le verre : ne comparer que les colonnes utiles.
        static bool Differs(byte[] a, byte[] b, int w, int h, Shape now)
        {
            if (b == null || a.Length != b.Length || now.Width <= 0) return true;
            double reach = Math.Max(now.Span / 2, now.Drop + Notch.DropRadius) + 24;
            int from = Math.Max(0, (int)((0.5 - reach / now.Width) * w)), to = Math.Min(w, (int)((0.5 + reach / now.Width) * w) + 1);
            int rows = Math.Min(h, (int)((now.Tall + 16) / now.Height * h) + 1);
            for (int y = 0; y < rows; y++)
                for (int i = (y * w + from) * 4, end = (y * w + to) * 4; i < end; i++)
                    if (a[i] != b[i]) return true;
            return false;
        }

        // Couleurs ravivées, puis la version adoucie sur laquelle se pose le texte.
        Scene Develop(byte[] bytes, int w, int h)
        {
            var toned = new byte[bytes.Length];
            for (int i = 0; i < bytes.Length; i += 4)
            {
                double gray = 0.11 * bytes[i] + 0.59 * bytes[i + 1] + 0.3 * bytes[i + 2];
                for (int c = 0; c < 3; c++)
                {
                    int vivid = (int)Math.Max(0, Math.Min(255, gray + (bytes[i + c] - gray) * 1.5));
                    bytes[i + c] = (byte)vivid;
                    toned[i + c] = tones[c][vivid];
                }
            }
            return new Scene { Vivid = bytes, Toned = toned, Wide = w, Tall = h };
        }

        static byte[] Grab(Native.RECT at, int wide, int tall)
        {
            using (var bitmap = new System.Drawing.Bitmap(wide, tall, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                bool ok;
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                {
                    IntPtr to = graphics.GetHdc(), from = GetDC(IntPtr.Zero);
                    SetStretchBltMode(to, 4);
                    ok = StretchBlt(to, 0, 0, wide, tall, from, at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top, 0x00CC0020);
                    ReleaseDC(IntPtr.Zero, from);
                    graphics.ReleaseHdc(to);
                }
                if (!ok) return null;  // écran verrouillé
                var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, wide, tall), ImageLockMode.ReadOnly, bitmap.PixelFormat);
                var bytes = new byte[wide * tall * 4];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                bitmap.UnlockBits(data);
                return bytes;
            }
        }

        // Flou en deux passes, une par axe, au coût indépendant du rayon.
        static byte[] Smooth(byte[] from, int wide, int tall, int radius)
        {
            return Slide(Slide(from, wide, tall, 4, wide * 4, radius), tall, wide, wide * 4, 4, radius);
        }

        static byte[] Slide(byte[] from, int length, int lines, int step, int jump, int radius)
        {
            var to = new byte[from.Length];
            int size = 2 * radius + 1;
            for (int line = 0; line < lines; line++)
                for (int c = 0; c < 3; c++)
                {
                    int start = line * jump + c, end = start + (length - 1) * step, sum = 0;
                    for (int k = -radius; k <= radius; k++) sum += from[Math.Max(start, Math.Min(end, start + k * step))];
                    for (int k = 0; k < length; k++)
                    {
                        int at = start + k * step;
                        to[at] = (byte)(sum / size);
                        sum += from[Math.Min(end, at + (radius + 1) * step)] - from[Math.Max(start, at - radius * step)];
                    }
                }
            return to;
        }

        // --- La lentille. La carte (où regarder, quel reflet) n'est refaite que si l'îlot change de forme ;
        // une nouvelle image d'écran ne fait que la relire.
        int cols, lines, left, right, bottom;
        int[] look = new int[0];     // par point et par couleur : position lue, en 1/256 de point
        byte[] open, shine, shade;   // par point : fond dégagé, lumière ajoutée, ombre
        bool[] flat;
        int[] across = new int[0], down = new int[0];  // au centre, plat, la position ne dépend que de la colonne et de la ligne
        byte[] back = new byte[0];
        WriteableBitmap glass;

        void Paint(bool bent)
        {
            if (bent) Map(scene.Wide, scene.Tall, shape);
            Draw(scene);
            if (glass == null || glass.PixelWidth != cols || glass.PixelHeight != lines)
                glass = new WriteableBitmap(cols, lines, 96, 96, PixelFormats.Bgr32, null);
            if (right > left && bottom > 0) glass.WritePixels(new Int32Rect(left, 0, right - left, bottom), back, cols * 4, left * 4);
        }

        // Un bord bombé, comme celui d'une goutte : la pente, forte au bord et nulle au centre, dévie le regard
        // vers l'intérieur selon la loi de la réfraction (indice 1,5). Table de 0 (bord) à 1 (début du plat).
        static readonly double[] lens = Enumerable.Range(0, 257).Select(k =>
        {
            double t = Math.Max(0.004, k / 256.0), flat = 1 - t, dome = Math.Pow(1 - flat * flat * flat * flat, 0.25);
            double slope = flat * flat * flat / (dome * dome * dome), angle = Math.Atan(slope);
            return dome * Math.Tan(angle - Math.Asin(Math.Sin(angle) / 1.5)) * 1.5;
        }).ToArray();

        // Plus un point est près du bord, plus il montre ce qui se trouve vers l'intérieur. La clarté est
        // plafonnée sous le texte et se libère au bord, où rien n'est à lire.
        void Map(int wide, int tall, Shape now)
        {
            cols = (int)now.Width;
            lines = (int)now.Height;
            int count = cols * lines;
            if (flat == null || flat.Length != count)
            {
                look = new int[count * 6];
                open = new byte[count];
                shine = new byte[count];
                shade = new byte[count];
                flat = new bool[count];
            }
            if (across.Length != cols || down.Length != lines)
            {
                across = Enumerable.Range(0, cols).Select(x => Spot((x + 0.5) * wide / cols, wide)).ToArray();
                down = Enumerable.Range(0, lines).Select(y => Spot((y + 0.5) * tall / lines, tall)).ToArray();
            }
            if (back.Length != count * 4) back = new byte[count * 4];
            double middle = now.Width / 2, half = now.Span / 2 - Notch.Shoulder, round = Math.Min(20, now.Tall - Notch.Shoulder);
            double rim = Math.Min(depth.Rim, now.Tall * 0.45), strong = Math.Min(1, depth.Bend / 24);
            double bend = depth.Bend * Math.Min(1, now.Tall / Notch.High), sx = (double)wide / cols, sy = (double)tall / lines;
            left = Math.Max(0, (int)(middle - now.Span / 2 - 3));
            right = Math.Min(cols, (int)(middle + Math.Max(now.Span / 2, now.Drop + Notch.DropRadius) + 4));
            double lowest = now.Wave == null ? 0 : Math.Max(0, now.Wave.Max());
            bottom = Math.Min(lines, (int)(now.Tall + lowest + 4));
            for (int y = 0; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int i = y * cols + x;
                    double px = x + 0.5 - middle, py = y + 0.5, nx, ny, inside, edge = rim;
                    if (Math.Abs(px) > now.Span / 2 + 2)
                    {
                        double dx = px - now.Drop, dy = py - now.Tall / 2, far = Math.Sqrt(dx * dx + dy * dy);
                        inside = Notch.DropRadius - far;
                        edge = Math.Min(rim, 12);
                        nx = far < 0.01 ? 0 : dx / far;
                        ny = far < 0.01 ? 0 : dy / far;
                    }
                    else
                    {
                        if (now.Wave != null) py -= now.Wave[x] * Math.Min(1, py / now.Tall);
                        // Distance au bord d'un rectangle aux coins bas arrondis ; le haut est soudé à l'écran.
                        double ax = Math.Abs(px) - (half - round), ay = py - (now.Tall - round), side = px < 0 ? -1 : 1;
                        if (ax > 0 && ay > 0)
                        {
                            double far = Math.Sqrt(ax * ax + ay * ay);
                            inside = round - far;
                            nx = side * ax / far;
                            ny = ay / far;
                        }
                        else if (ax > ay) { inside = round - ax; nx = side; ny = 0; }
                        else { inside = round - ay; nx = 0; ny = 1; }
                    }
                    flat[i] = inside >= edge;
                    if (flat[i]) continue;
                    double at = Math.Max(0, inside / edge), pull = lens[(int)(at * 256)] * bend, rise = Math.Max(0, Math.Min(1, py / 14));
                    double clear = Math.Max(0, Math.Min(1, 1 - inside / (edge * 0.5)));
                    open[i] = (byte)(255 * clear * clear * rise * strong * 0.75);
                    // Un trait de lumière net sur l'arête, plus vif face à la lumière (haut gauche) et à l'opposé, puis une ombre fine.
                    double facing = Math.Abs(nx * 0.6 + ny * 0.8), line = Math.Max(0, 1 - Math.Abs(inside - 0.9) / 1.3), soft = Math.Max(0, Math.Min(1, 1 - inside / 7));
                    shine[i] = (byte)(rise * (150 * strong * line * (0.25 + 0.75 * facing) + 55 * soft * soft * (0.3 + 0.7 * facing)));
                    shade[i] = (byte)(255 * (1 - 0.22 * strong * rise * Math.Max(0, 1 - Math.Abs(inside - 4) / 3)));
                    for (int c = 0; c < 3; c++)
                    {
                        double shift = pull * (1 + (c - 1) * depth.Prism);
                        look[i * 6 + c * 2] = Spot((px + middle - nx * shift) * sx, wide);
                        look[i * 6 + c * 2 + 1] = Spot((y + 0.5 - ny * shift) * sy, tall);
                    }
                }
        }

        static int Spot(double at, int size) { return (int)(Math.Max(0, Math.Min(size - 1.02, at - 0.5)) * 256); }

        void Draw(Scene from)
        {
            int row = from.Wide * 4;
            byte[] toned = from.Toned, vivid = from.Vivid;
            for (int y = 0; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int i = y * cols + x, to = i * 4, at = i * 6;
                    if (flat[i])
                    {
                        int ux = across[x], uy = down[y], cell = (uy >> 8) * row + (ux >> 8) * 4;
                        ux &= 255;
                        uy &= 255;
                        int a = (256 - ux) * (256 - uy), b = ux * (256 - uy), d = (256 - ux) * uy, e = ux * uy;
                        for (int c = 0; c < 3; c++, cell++)
                            back[to + c] = (byte)((a * toned[cell] + b * toned[cell + 4] + d * toned[cell + row] + e * toned[cell + row + 4]) >> 16);
                        continue;
                    }
                    int free = open[i], dark = shade[i], light = shine[i];
                    for (int c = 0; c < 3; c++)
                    {
                        int ux = look[at + c * 2], uy = look[at + c * 2 + 1], cell = (uy >> 8) * row + (ux >> 8) * 4 + c;
                        ux &= 255;
                        uy &= 255;
                        int a = (256 - ux) * (256 - uy), b = ux * (256 - uy), d = (256 - ux) * uy, e = ux * uy;
                        int value = (a * toned[cell] + b * toned[cell + 4] + d * toned[cell + row] + e * toned[cell + row + 4]) >> 16;
                        if (free > 0)
                            value += ((((a * vivid[cell] + b * vivid[cell + 4] + d * vivid[cell + row] + e * vivid[cell + row + 4]) >> 16) - value) * free) >> 8;
                        value = ((value * (dark + 1)) >> 8) + light;
                        back[to + c] = (byte)(value > 255 ? 255 : value);
                    }
                }
        }
    }
}
