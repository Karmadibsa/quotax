// Les actions : deux petits menus, une boîte pour les questions, un message bref pour les résultats.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace MultiClaude
{
    class Menus
    {
        readonly Shell shell;
        ContextMenu shown;

        public Menus(Shell shell) { this.shell = shell; }

        static MenuItem Item(string text, Action act, bool check = false)
        {
            var item = new MenuItem { Header = text, IsChecked = check };
            // Après la fermeture du menu, pour qu'une boîte ouverte par l'action garde le focus.
            if (act != null) item.Click += (s, e) => item.Dispatcher.BeginInvoke(act, DispatcherPriority.Input);
            return item;
        }

        // Un réglage : il s'applique tout de suite et le menu reste ouvert pour en essayer un autre.
        static MenuItem Toggle(string text, bool on, Action<bool> set)
        {
            var item = new MenuItem { Header = text, IsChecked = on, StaysOpenOnClick = true };
            item.Click += (s, e) => { item.IsChecked = !item.IsChecked; set(item.IsChecked); };
            return item;
        }

        static MenuItem Title(string text) { return new MenuItem { Header = text, IsEnabled = false }; }
        static Separator Line() { return new Separator { Style = (Style)Ui.Theme[typeof(Separator)] }; }

        // Une liste de textes reçue du moteur.
        public static List<string> Words(Dictionary<string, object> map, string key)
        {
            return ((System.Collections.IEnumerable)map[key]).Cast<object>().Select(v => v.ToString()).ToList();
        }

        // En haut du menu : les gestes du quotidien, à un clic.
        MenuItem Quick()
        {
            var row = new UniformGrid { Rows = 1 };
            var turn = new RotateTransform();
            row.Children.Add(Fast("\uE72C", "Actualiser", "Relever les quotas maintenant", turn, () =>
            {
                shell.Engine.Send("do", "refresh");
                turn.BeginAnimation(RotateTransform.AngleProperty, null);
                Motion.Run(turn, RotateTransform.AngleProperty, 360, 700, Motion.Soft);
            }));
            bool open = shell.Bar.Unfolded;
            row.Children.Add(Fast(open ? "\uE73F" : "\uE740", open ? "Réduire" : "Agrandir", open ? "Revenir à la barre compacte" : "Voir les délais et tous les comptes (ou double-clic sur l'îlot)", null, () =>
            {
                shown.IsOpen = false;  // l'îlot change de hauteur : ne pas passer sous le menu
                shell.Bar.Pin(!open);
            }));
            return new MenuItem { Header = row, Style = Ui.Style("Quick"), StaysOpenOnClick = true };
        }

        static Button Fast(string icon, string text, string tip, Transform turn, Action act)
        {
            var glyph = new TextBlock
            {
                Text = icon, FontFamily = Ui.Font("Icons"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = turn ?? Transform.Identity,
            };
            var label = new TextBlock { Text = text, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
            var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 7) };
            stack.Children.Add(glyph);
            stack.Children.Add(label);
            var button = new Button { Content = stack, Style = Ui.Style("Soft"), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(2), ToolTip = tip };
            AutomationProperties.SetName(button, text);
            button.Click += (s, e) => { e.Handled = true; act(); };
            return button;
        }

        void Show(FrameworkElement anchor, IEnumerable<Control> items)
        {
            if (shown != null) shown.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, VerticalOffset = 8 };
            foreach (var item in items) menu.Items.Add(item);
            menu.Opened += (s, e) => Flow.Unroll(menu);
            menu.Closed += (s, e) => { if (shown == menu) { shown = null; shell.Bar.Hold(false); } };
            shown = menu;
            shell.Bar.Hold(true);
            menu.IsOpen = true;
        }

        // Clic droit sur un compte.
        public void Account(string key, FrameworkElement anchor)
        {
            var account = shell.Find(key);
            if (account == null) return;
            var label = Ui.Str(account, "label");
            bool named = Ui.Str(account, "name") != "", running = Ui.Flag(account, "running");
            var items = new List<Control> { Quick(), Title(label) };
            if (named && Ui.Flag(account, "signed_out")) items.Add(Item("Se connecter…", () => shell.Do("login", account)));
            else items.Add(Item(running ? "Afficher" : "Ouvrir", () => shell.Show(key)));
            if (running) items.Add(Item("Redémarrer", () => shell.Do("restart", account)));  // une session au travail : le moteur demande d'abord
            if (running) items.Add(Item("Fermer…", () => AskClose(account)));
            items.Add(Item("Renommer…", () => Rename(account)));
            items.Add(Item("Description et couleur…", () => Identity(account)));
            var alerts = shell.Alerts;
            if (alerts != null)
                items.Add(Toggle("Alertes de ce compte", !Words(alerts, "muted").Contains(key), on => shell.Engine.Send("do", "alerts", "set", "account", "account", key, "value", on)));
            if (named) items.Add(Item("Se connecter avec un autre compte…", () => shell.Do("login", account)));
            items.Add(Line());
            var mode = Settings.BarMode(key);
            foreach (var choice in new[] { "open|Dans l'îlot quand il est ouvert", "always|Toujours dans l'îlot", "never|Jamais dans l'îlot" })
            {
                var parts = choice.Split('|');
                items.Add(Item(parts[1], () => { Settings.SetBarMode(key, parts[0]); shell.Redraw(); }, mode == parts[0]));
            }
            items.Add(Line());
            items.Add(Item("Réglages…", () => shell.Configure("Apparence")));
            Show(anchor, items);
        }

        // Bouton rond, clic droit sur l'îlot, icône de la barre des tâches. Les réglages ont leur page (Page.cs).
        public void General(FrameworkElement anchor) { Show(anchor, Full()); }

        List<Control> Full() { var items = Everything(); items.Insert(0, Quick()); items.Insert(1, Line()); return items; }

        List<Control> Everything()
        {
            var items = new List<Control>();
            var version = Ui.Str(shell.Update, "version");
            if (version != "" && Ui.Str(shell.Update, "step") != "installing") { items.Add(Item((Ui.Flag(shell.Update, "auto") ? "Installer" : "Voir") + " la version " + version + "…", shell.Upgrade)); items.Add(Line()); }
            // Les comptes absents de l'îlot : un clic les ouvre.
            foreach (var account in shell.Accounts().Where(a => !Ui.Flag(a, "running") || !shell.Bar.Shows(Shell.KeyOf(a))))
            {
                var key = Shell.KeyOf(account);
                var app = Ui.Str(account, "app");
                var verb = Ui.Flag(account, "running") ? "Afficher " : Ui.Flag(account, "signed_out") ? "Connecter " : "Ouvrir ";
                var suffix = Ui.Suffix(app);
                items.Add(Item(verb + Ui.Str(account, "label") + suffix, () => shell.Show(key)));
            }
            if (items.Count > 0 && !(items[items.Count - 1] is Separator)) items.Add(Line());
            if (shell.EngineFailed) items.Add(Item("Relancer le moteur", () => shell.Engine.Restart()));
            if (shell.Interrupted) items.Add(Item("Restaurer la connexion interrompue…", () => shell.Engine.Send("do", "menu")));
            if (shell.Alerts != null)
                items.Add(Toggle("Silence pendant 1 heure", Ui.Flag(shell.Alerts, "quiet"), on => shell.Engine.Send("do", "alerts", "set", "quiet", "value", on)));
            items.Add(Toggle("Mode discret", Settings.Discreet, on => shell.ToggleDiscreet()));
            items.Add(Item("Gérer les comptes…", () => shell.Configure("Comptes")));
            items.Add(Item("Réglages…", () => shell.Configure("Apparence")));
            items.Add(Item("Signaler un problème…", () => shell.Configure("Aide")));
            items.Add(Line());
            items.Add(Item("Quitter Quotax", shell.Quit));
            return items;
        }

        // Le nom affiché change tout de suite, compte ouvert ou non ; le dossier du profil ne bouge pas.
        public void Rename(Dictionary<string, object> account)
        {
            shell.Ask(new Box("Nom affiché. Vide pour revenir à « " + Ui.Str(account, "original") + " ».", "Enregistrer",
                text => shell.Do("rename", account, "label", text), null, Ui.Str(account, "label")));
        }

        // Palette accessible (Okabe-Ito) : mêmes identifiants que le moteur, qui seul valide ce qui est enregistré.
        static readonly string[][] Palette =
        {
            new[] { "orange", "Orange", "#E69F00" }, new[] { "sky", "Bleu ciel", "#56B4E9" }, new[] { "green", "Vert", "#009E73" },
            new[] { "yellow", "Jaune", "#F0E442" }, new[] { "blue", "Bleu", "#0072B2" }, new[] { "red", "Rouge", "#D55E00" }, new[] { "pink", "Rose", "#CC79A7" },
        };

        // Description, couleur et glyphe d'un compte. Le dossier du profil ne bouge pas ; un champ vide efface la valeur.
        public void Identity(Dictionary<string, object> account)
        {
            string color = Ui.Str(account, "color");
            TextBox note = null, glyph = null;
            shell.Ask(new Box("Description et couleur de « " + Ui.Str(account, "label") + " ».", "Enregistrer",
                text => shell.Do("identity", account, "note", note.Text, "color", color, "glyph", glyph.Text), null, null, body =>
                {
                    body.Children.Add(Ui.Text("Description, 80 caractères au plus", 12, "Muted"));
                    ((TextBlock)body.Children[body.Children.Count - 1]).Margin = new Thickness(0, 10, 0, 3);
                    note = new TextBox { Text = Ui.Str(account, "note"), MaxLength = 80 };
                    AutomationProperties.SetName(note, "Description du compte");
                    body.Children.Add(note);
                    body.Children.Add(Ui.Text("Couleur", 12, "Muted"));
                    ((TextBlock)body.Children[body.Children.Count - 1]).Margin = new Thickness(0, 10, 0, 3);
                    var swatches = new WrapPanel();
                    var chosen = new List<Border>();
                    Action paint = () => { foreach (var s in chosen) s.BorderBrush = (string)s.Tag == color ? Ui.Brush("Ink") : Brushes.Transparent; };
                    Action<string, string, Brush> add = (id, name, fill) =>
                    {
                        var swatch = new Border { Tag = id, Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2.5), Margin = new Thickness(0, 0, 6, 0),
                                                  Background = fill, Focusable = true, Cursor = Cursors.Hand, ToolTip = name };
                        AutomationProperties.SetName(swatch, name);
                        Action pick = () => { color = id; paint(); };
                        swatch.MouseLeftButtonUp += (s, e) => pick();
                        swatch.KeyDown += (s, e) => { if (e.Key == Key.Space || e.Key == Key.Enter) { pick(); e.Handled = true; } };
                        chosen.Add(swatch);
                        swatches.Children.Add(swatch);
                    };
                    add("", "Aucune couleur", Ui.Brush("Track"));
                    foreach (var tint in Palette) add(tint[0], tint[1], (Brush)new BrushConverter().ConvertFromString(tint[2]));
                    paint();
                    body.Children.Add(swatches);
                    body.Children.Add(Ui.Text("Émoji ou initiale, à la place de l'icône dans l'îlot", 12, "Muted"));
                    ((TextBlock)body.Children[body.Children.Count - 1]).Margin = new Thickness(0, 10, 0, 3);
                    glyph = new TextBox { Text = Ui.Str(account, "glyph"), MaxLength = 8, Width = 70, HorizontalAlignment = HorizontalAlignment.Left };
                    AutomationProperties.SetName(glyph, "Émoji ou initiale");
                    body.Children.Add(glyph);
                    return note;
                }));
        }

        public void Add(string app, string display)
        {
            shell.Ask(new Box("Nom du nouveau compte " + display, "Créer",
                text => { if (text.Trim() != "") shell.Engine.Send("do", "new", "app", app, "name", text.Trim()); }, null, ""));
        }

        // Fermer arrête les sessions en cours : toujours demander.
        void AskClose(Dictionary<string, object> account)
        {
            shell.Ask(new Box("Fermer " + Ui.Str(account, "label") + " ? Les sessions en cours dans cette fenêtre s'arrêtent.", "Fermer",
                text => shell.Do("close", account), null));
        }
    }

    // Carte flottante sous l'îlot : socle commun de la boîte et du message.
    class Card : Window
    {
        const double Shadow = 16;
        readonly Border card;
        readonly TranslateTransform slide = new TranslateTransform(0, -14);

        protected Card(double width)
        {
            Title = "Quotax";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            card = new Border
            {
                Background = Ui.Brush("Surface"),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(Shadow), MaxWidth = width,
                Opacity = 0, RenderTransform = slide,
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black },
            };
            Content = card;
        }

        protected UIElement Body { set { card.Child = value; } }

        // bar : l'encoche en pixels réels. La boîte se pose dessous, sur le même écran, à la définition de cet écran.
        public void Appear(Rect bar)
        {
            Action pin = () =>
            {
                var window = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (window == IntPtr.Zero) return;
                int middle = (int)Math.Round(bar.Left + bar.Width / 2);
                var display = Screens.At(middle, (int)bar.Top);
                double scale = display.Scale, gap = Shadow * scale, edge = 6 * scale;
                int wide = (int)Math.Round(ActualWidth * scale), tall = (int)Math.Round(ActualHeight * scale);
                int left = Screens.Fit(middle, wide, display.Bounds.Left - (int)Math.Round(gap - edge), display.Bounds.Right + (int)Math.Round(gap - edge));
                Native.SetWindowPos(window, IntPtr.Zero, left, (int)Math.Round(bar.Bottom + 8 * scale - gap), wide, tall, Native.NoActivate | Native.NoZOrder);
            };
            SizeChanged += (s, e) => pin();
            DpiChanged += (s, e) => pin();
            Show();
            pin();
            Motion.Run(card, OpacityProperty, 1, Motion.Base);
            Motion.Run(slide, TranslateTransform.YProperty, 0, Motion.Long, Motion.Bounce);
        }

        // Repart d'où elle est venue, même en pleine arrivée.
        protected void Vanish()
        {
            card.IsHitTestVisible = false;
            Motion.Run(slide, TranslateTransform.YProperty, -10, Motion.Quick, Motion.Soft);
            Motion.Run(card, OpacityProperty, 0, Motion.Quick, Motion.Soft, 0, (s, e) => Close());
        }
    }

    // Une question : un texte, parfois un champ, et deux boutons. Se fermer sans répondre vaut « Annuler ».
    class Box : Card
    {
        readonly Action<string> accept;
        readonly Action refuse;
        bool answered;

        public Box(string text, string yes, Action<string> accept, Action refuse, string value = null, Func<StackPanel, UIElement> extra = null) : base(340)
        {
            this.accept = accept;
            this.refuse = refuse;
            var body = new StackPanel { Width = 306 };
            var words = Ui.Text(text, 13, "Ink");
            words.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(words);
            TextBox field = null;
            if (value != null)
            {
                field = new TextBox { Text = value, MaxLength = 40, Margin = new Thickness(0, 10, 0, 0) };
                AutomationProperties.SetName(field, text);
                body.Children.Add(field);
            }
            UIElement first = extra == null ? null : extra(body);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var no = Ui.Button("Annuler", "Soft", (s, e) => Answer(false, ""));
            var ok = Ui.Button(yes, "Primary", (s, e) => Answer(true, field == null ? "" : field.Text));
            ok.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(no);
            buttons.Children.Add(ok);
            body.Children.Add(buttons);
            Body = body;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Answer(false, ""); e.Handled = true; }
                else if (e.Key == Key.Enter && field != null && field.IsKeyboardFocused) { Answer(true, field.Text); e.Handled = true; }
            };
            Loaded += (s, e) =>
            {
                Activate();
                if (field != null) { field.Focus(); field.SelectAll(); } else if (first != null) first.Focus(); else no.Focus();  // Entrée ne ferme rien par accident
            };
            Closed += (s, e) => { if (!answered) { answered = true; if (refuse != null) refuse(); } };
        }

        void Answer(bool yes, string text)
        {
            if (answered) return;
            answered = true;
            if (yes) accept(text); else if (refuse != null) refuse();
            Vanish();
        }

        // La question n'a plus lieu d'être : partir sans répondre.
        public void Withdraw() { if (answered) return; answered = true; Vanish(); }
    }

    // Les alertes : une ligne par événement, un clic passe au compte. Reste affichée tant que la souris est dessus.
    class Notice : Card
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        readonly StackPanel body = new StackPanel { Margin = new Thickness(-10, -6, -10, -6) };
        readonly Action<string> open;
        bool leaving;
        public Action<Dictionary<string, object>> Dismissed;  // une ligne effacée : l'alerte quitte aussi sa carte
        public int Count { get { return body.Children.Count; } }

        public Notice(List<Dictionary<string, object>> lines, Action<string> open) : base(460)
        {
            this.open = open;
            ShowActivated = false;
            foreach (var line in lines.Skip(Math.Max(0, lines.Count - 4))) body.Children.Add(Line(line));
            Body = body;
            timer.Tick += (s, e) => Leave();
            Loaded += (s, e) => timer.Start();
            MouseEnter += (s, e) => timer.Stop();
            MouseLeave += (s, e) => { if (!leaving) timer.Start(); };
            MouseRightButtonUp += (s, e) => Leave();
            Closed += (s, e) => timer.Stop();
        }

        // De nouvelles lignes, quatre au plus. Faux si le message est déjà en train de partir.
        public bool Add(List<Dictionary<string, object>> lines)
        {
            if (leaving) return false;
            foreach (var line in lines)
            {
                var row = Line(line);
                body.Children.Add(row);
                Flow.Open(row);
            }
            while (body.Children.Count > 4) body.Children.RemoveAt(0);
            if (!IsMouseOver) { timer.Stop(); timer.Start(); }
            return true;
        }

        FrameworkElement Line(Dictionary<string, object> line)
        {
            var kind = Ui.Str(line, "kind");
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            row.Children.Add(new TextBlock
            {
                Text = kind == "low" ? "\uE7BA" : kind == "back" ? "\uE72C" : kind == "waiting" ? "\uE8BD" : kind == "login" ? "\uE72E" : kind == "update" ? "\uE896" : "\uE73E",
                Foreground = Ui.Brush(kind == "low" || kind == "login" ? "Empty" : kind == "waiting" ? "Low" : "Plenty"),
                FontFamily = Ui.Font("Icons"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            });
            var words = Ui.Text(Ui.Str(line, "text"), 13, "Ink");
            words.TextWrapping = TextWrapping.Wrap;
            words.MaxWidth = 380;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            row.Children.Add(words);
            var button = new Button { Content = row, Style = Ui.Style("Soft"), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 0, 10, 0) };
            AutomationProperties.SetName(button, Ui.Str(line, "text"));
            button.Click += (s, e) => { Leave(); open(Shell.KeyOf(line)); };
            // Une croix efface cette ligne seulement ; la dernière effacée ferme le message.
            var shell = new DockPanel();
            var cross = new Button
            {
                Style = Ui.Style("Soft"), Background = Brushes.Transparent, Foreground = Ui.Brush("Muted"), MinHeight = 0, Padding = new Thickness(7, 4, 7, 4),
                Content = new TextBlock { Text = "\uE711", FontFamily = Ui.Font("Icons"), FontSize = 10 }, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Effacer",
            };
            AutomationProperties.SetName(cross, "Effacer l'alerte : " + Ui.Str(line, "text"));
            cross.Click += (s, e) =>
            {
                body.Children.Remove(shell);
                if (Dismissed != null) Dismissed(line);
                if (body.Children.Count == 0) Leave();
            };
            DockPanel.SetDock(cross, Dock.Right);
            shell.Children.Add(cross);
            shell.Children.Add(button);
            return shell;
        }

        void Leave() { leaving = true; timer.Stop(); Vanish(); }
    }

    // Un résultat ou une erreur : s'efface tout seul, ou d'un clic. Ne prend jamais le focus.
    class Toast : Card
    {
        readonly DispatcherTimer timer = new DispatcherTimer();

        public Toast(string text, string level) : base(420)
        {
            ShowActivated = false;
            Focusable = false;
            var words = Ui.Text(text, 13, level == "error" ? "Empty" : level == "ok" ? "Plenty" : "Ink");
            words.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            Body = words;
            AutomationProperties.SetName(this, text);
            Loaded += (s, e) => { var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(words); if (peer != null) peer.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged); };
            timer.Interval = TimeSpan.FromSeconds(level == "wait" ? 180 : level == "error" ? 9 : 3.5);  // « wait » : jusqu'au message suivant
            timer.Tick += (s, e) => { timer.Stop(); Vanish(); };
            Loaded += (s, e) => timer.Start();
            MouseLeftButtonUp += (s, e) => { timer.Stop(); Vanish(); };
            Closed += (s, e) => timer.Stop();
        }
    }
}
