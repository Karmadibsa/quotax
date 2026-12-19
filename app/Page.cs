// La page de réglages : une fenêtre ordinaire, quatre rubriques. Tout s'applique tout de suite, l'îlot sert d'aperçu.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    class SettingsPage : Window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        static readonly string[] tabs = { "Apparence|", "Îlot|", "Alertes|", "Planifier|", "Comptes|", "Historique|", "Aide|" };
        readonly Shell shell;
        string tab, drawn = "";
        ScrollViewer view;
        Grid root, stage;
        Glider rail;
        bool capturing;  // une combinaison de touches est en cours de saisie

        public SettingsPage(Shell shell, string tab)
        {
            this.shell = shell;
            this.tab = tab;
            Title = "Réglages de Quotax";
            Width = 780;
            Height = 620;
            MinWidth = 700;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SourceInitialized += (s, e) => Frame();
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape && !capturing) Close(); };
            Build();
        }

        public void Go(string next)
        {
            int rank = Array.FindIndex(tabs, one => one.Split('|')[0] == next);
            if (next != tab && rank >= 0) rail.Pick(rank);  // la sélection glisse, puis Turn
        }

        // Change de rubrique. Le contenu suit le sens du menu : il monte quand on descend dans la liste.
        void Turn(string next)
        {
            if (next == tab) return;
            Func<string, int> rank = name => Array.FindIndex(tabs, one => one.Split('|')[0] == name);
            double way = rank(next) > rank(tab) ? 1 : -1;
            tab = next;
            Flow.Dissolve(stage, view, -10 * way, Motion.Quick);
            var body = Fill();
            view.ScrollToTop();
            Flow.Cascade(body, 16 * way);
        }

        // Barre de titre aux couleurs du style (Windows 11 ; ailleurs, seulement claire ou sombre).
        void Frame()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            Func<string, int> paint = key => { var c = ((SolidColorBrush)Ui.Brush(key)).Color; return c.R | c.G << 8 | c.B << 16; };
            int dark = Look.Now.Light ? 0 : 1, back = paint("Surface"), ink = paint("Ink");
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            DwmSetWindowAttribute(handle, 35, ref back, 4);
            DwmSetWindowAttribute(handle, 36, ref ink, 4);
        }

        // Nouvelles couleurs : tout redessiner au même endroit, l'ancienne page se fond dans la nouvelle.
        public void Repaint()
        {
            double at = view.VerticalOffset;
            var focus = IsKeyboardFocusWithin ? System.Windows.Input.Keyboard.FocusedElement as DependencyObject : null;
            var name = focus == null ? "" : AutomationProperties.GetName(focus);
            var before = root;
            Frame();
            Build();
            Flow.Dissolve(root, before, 0, Motion.Slow);
            UpdateLayout();
            view.ScrollToVerticalOffset(at);
            if (name != "") Refocus(root, name);
        }

        static bool Refocus(DependencyObject from, string name)
        {
            for (int k = 0; k < VisualTreeHelper.GetChildrenCount(from); k++)
            {
                var child = VisualTreeHelper.GetChild(from, k);
                var control = child as Control;
                if (control != null && control.Focusable && AutomationProperties.GetName(control) == name) return control.Focus();
                if (Refocus(child, name)) return true;
            }
            return false;
        }

        // L'état des comptes a changé : ne redessiner que si cela se voit, pour ne pas perdre le focus.
        public void Refresh() { if (Seen() != drawn) { if (tab == "Aide") News(); else if (tab == "Historique") { drawn = Seen(); Plot(); } else Repaint(); } }

        static string Seen(string file) { try { var info = new System.IO.FileInfo(file); return info.Exists ? info.Length.ToString() : "0"; } catch (ArgumentException) { return ""; } }

        string Seen()
        {
            if (tab == "Alertes") return (shell.Alerts != null).ToString();
            if (tab == "Historique") return Seen(shell.HistoryFile) + string.Join(",", shell.Accounts().Select(a => Ui.Str(a, "label")).ToArray());
            if (tab == "Aide") return shell.Version + Ui.Str(shell.Update, "version") + Ui.Str(shell.Update, "step") + shell.Diagnosing + Ui.Str(shell.Diagnostic, "text").Length;
            if (tab == "Planifier")
                return string.Join("|", shell.Plans.Select(p => Ui.Str(p, "id") + Ui.Str(p, "status")).ToArray()) + "#" + shell.Accounts().Count()
                    + "#" + Ui.Str(shell.SessionList, "app") + Ui.Str(shell.SessionList, "name") + Ui.List(shell.SessionList, "items").Count();
            if (tab != "Comptes") return "";
            return string.Join("\n", shell.Accounts().Select(a => Shell.KeyOf(a) + Ui.Str(a, "label") + Ui.Flag(a, "running") + Ui.Flag(a, "signed_out") + Ui.Str(a, "icon") + Ui.Str(a, "note") + Ui.Str(a, "tint") + Ui.Str(a, "glyph")).ToArray());
        }

        void Build()
        {
            drawn = Seen();
            Background = Ui.Brush("Surface");
            Foreground = Ui.Brush("Ink");
            FontFamily = Ui.Font("Text");
            FontSize = 13;

            rail = new Glider(Orientation.Vertical, "Raised", "Ink") { Width = 170, Margin = new Thickness(12, 12, 0, 12), VerticalAlignment = VerticalAlignment.Top };
            foreach (var one in tabs)
            {
                var name = one.Split('|')[0];
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = one.Split('|')[1], FontFamily = Ui.Font("Icons"), FontSize = 15, Width = 28, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
                rail.Add(new RadioButton { Content = row, Style = Ui.Style("Tab"), GroupName = "tabs" }, name, name == tab, () => Turn(name));
            }
            view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            stage = new Grid { ClipToBounds = true };
            stage.Children.Add(view);
            var page = new DockPanel();
            DockPanel.SetDock(rail, Dock.Left);
            page.Children.Add(rail);
            page.Children.Add(stage);
            root = new Grid { Background = Background };
            root.Children.Add(page);
            Content = root;
            Fill();
        }

        Panel Fill()
        {
            drawn = Seen();
            var body = new StackPanel { Margin = new Thickness(28, 18, 28, 28), MaxWidth = 620 };
            if (tab == "Apparence") Appearance(body);
            else if (tab == "Îlot") Place(body);
            else if (tab == "Alertes") Warnings(body);
            else if (tab == "Planifier") Planner(body);
            else if (tab == "Comptes") People(body);
            else if (tab == "Historique") History(body);
            else Help(body);
            view.Content = body;
            return body;
        }

        void Later(Action act) { Dispatcher.BeginInvoke(act, DispatcherPriority.Background); }

        // --- Rubriques
        void Appearance(Panel body)
        {
            Head(body, "Style", null);
            var looks = new WrapPanel { Margin = new Thickness(-4, 0, 0, 0) };
            foreach (var one in Look.All)
            {
                var look = one;
                var tile = new StackPanel { Width = 92 };
                // Un îlot miniature dans les couleurs du style.
                var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                foreach (var tone in new[] { 1, 0.75, 0.5 })
                    bars.Children.Add(new Border { Width = 14, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(2), Opacity = tone, Background = look.Light ? Brushes.Black : Brushes.White });
                tile.Children.Add(new Border { Height = 30, CornerRadius = new CornerRadius(0, 0, 13, 13), Background = new SolidColorBrush(look.Shade), BorderBrush = Ui.Brush("Edge"), BorderThickness = new Thickness(1), Child = bars });
                tile.Children.Add(new TextBlock { Text = look.Label, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) });
                var button = new RadioButton { Content = tile, Style = Ui.Style("Tile"), IsChecked = look == Look.Now, GroupName = "looks" };
                AutomationProperties.SetName(button, look.Label);
                button.Checked += (s, e) => Later(() => shell.Restyle(look.Key));
                looks.Children.Add(button);
            }
            body.Children.Add(looks);

            if (Look.Now.Tint != null)
            {
                Head(body, "Effet de verre", "Plus il est poussé, plus le fond passe à travers. « Liquide » se lit moins bien sur un fond clair.");
                body.Children.Add(Choice(new[] { "Léger", "Moyen", "Poussé", "Liquide" }, Settings.Glass, rank =>
                {
                    bool clear = Depth.Now.Clear;
                    Settings.Glass = rank;
                    if (Depth.Now.Clear == clear) shell.Bar.Reglass();  // mêmes couleurs de texte : seul le verre change
                    else Later(() => shell.Restyle(Look.Now.Key));
                }));
            }

            Head(body, "Animations", SystemParameters.ClientAreaAnimation ? null : "Elles sont coupées dans les réglages de Windows.");
            body.Children.Add(Choice(Motion.Levels, Settings.Motion, rank => { Settings.Motion = rank; shell.Retime(); }));
            Head(body, "Vitesse des animations", null);
            body.Children.Add(Choice(Motion.Speeds, Settings.Speed, rank => { Settings.Speed = rank; shell.Retime(); }));

            Head(body, "Mode économie", "Relevés moins fréquents, verre simplifié et animations coupées. « Auto » l'active sur batterie ou en économie d'énergie Windows.");
            body.Children.Add(Choice(Saver.Modes, Settings.Saver, rank => { Settings.Saver = rank; Saver.Update(); ShowSaver(); }));
            saverHint = Ui.Text("", 12.5, "Muted");
            saverHint.Margin = new Thickness(0, 10, 0, 0);
            saverHint.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(saverHint);
            ShowSaver();
            Saver.Changed -= ShowSaver;
            Saver.Changed += ShowSaver;
            Closed += (s, e) => Saver.Changed -= ShowSaver;
        }

        TextBlock saverHint;
        void ShowSaver()
        {
            if (saverHint == null) return;
            saverHint.Text = Saver.On ? "Mode économie actif (" + Saver.Reason + ") : relevés espacés, verre et animations réduits." : "Mode économie inactif : tout tourne normalement.";
        }

        void Place(Panel body)
        {
            Head(body, "Agrandir l'îlot", "Un double-clic l'agrandit toujours, quel que soit ce choix.");
            var grows = new[] { "never", "click", "hover", "always" };
            body.Children.Add(Choice(new[] { "Double-clic seul", "Au clic", "Au survol", "Toujours" }, Array.IndexOf(grows, Settings.Grow),
                rank => { Settings.Grow = grows[rank]; shell.Bar.Refold(); }));

            Head(body, "Affichage", null);
            body.Children.Add(Switch("Colorer les comptes selon leur état", "Orange : il a besoin de toi. Vert : il travaille. Sans couleur : il est arrêté.",
                Settings.Tones, on => { Settings.Tones = on; shell.Redraw(); }));
            body.Children.Add(Switch("Afficher le nombre de sessions", null, Settings.Sessions, on => { Settings.Sessions = on; shell.Redraw(); }));

            Head(body, "Mode discret", "Remplace les noms des comptes par « Compte 1 », « Compte 2 »… sur l'îlot, les cartes, les infobulles, les notifications et les réglages. Les quotas et les icônes restent visibles. Ce n'est pas une protection contre les captures d'écran.");
            body.Children.Add(Switch("Mode discret", "Raccourci : Ctrl+Alt+D, ou le menu de l'îlot.", Settings.Discreet, on => { Settings.Discreet = on; shell.Rediscreet(); }));
            body.Children.Add(Switch("Aussi pendant le mode présentation de Windows", "S'active seul quand Windows passe en mode présentation.", Settings.DiscreetAuto, on => { Settings.DiscreetAuto = on; shell.Rediscreet(); }));

            Head(body, "Écran de l'îlot", "Il reste centré en haut de cet écran, quelle que soit sa définition. S'il est débranché, l'îlot passe sur l'écran principal.");
            var screens = Screens.Modes;
            body.Children.Add(Choice(new[] { "Écran principal", "Écran du pointeur", "Écran de la fenêtre active" }, Array.IndexOf(screens, Screens.Mode),
                rank => { Settings.Screen = screens[rank]; shell.Bar.Reposition(); }));

            Head(body, "Place à l'écran", null);
            body.Children.Add(Switch("Réserver sa place en haut de l'écran", "Les fenêtres agrandies s'arrêtent sous l'îlot.", shell.Bar.Reserved, on => shell.Bar.Place(on)));
            body.Children.Add(Switch("Masquer l'îlot en plein écran", "Jeu, vidéo ou diaporama qui couvre l'écran de l'îlot. Une fenêtre seulement agrandie ne le masque pas. Les alertes attendent le retour de l'îlot.",
                Settings.HideFullscreen, on => { Settings.HideFullscreen = on; shell.Bar.WatchFullscreen(); }));
            body.Children.Add(Switch("Ouvrir le détail d'un compte sur un événement important", "Quota sous 5 %, session qui attend ou connexion expirée : la carte s'ouvre quelques secondes, sans prendre le focus. Jamais pendant un survol ou un plein écran, au plus une fois par compte toutes les 4 minutes.",
                Settings.AutoExpand, on => Settings.AutoExpand = on));
            body.Children.Add(Switch("Lancer au démarrage de Windows", null, Settings.AtStartup, on => Settings.AtStartup = on));

            HideList(body);

            Head(body, "Raccourcis clavier", "Ils marchent même quand une autre application a le focus. Clique sur une combinaison, puis tape la nouvelle (Échap annule).");
            foreach (var one in Keys.All) Shortcuts(body, one);
        }

        // Une ligne par raccourci : son nom, sa combinaison (à retaper), sa désactivation, et le message si elle est prise.
        void Shortcuts(Panel body, Shortcut one)
        {
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var message = Ui.Text(Keys.Error(one.Id), 12, "Low");
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(0, 2, 0, 4);
            message.Visibility = message.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            Action<string> report = text => { message.Text = text; message.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; };

            Button combo = null;
            Action show = () => { var now = Keys.Get(one.Id); combo.Content = now == "" ? "Désactivé" : now; };
            combo = Ui.Button("", "Soft", (s, e) =>
            {
                capturing = true;
                combo.Content = "Tape la combinaison…";
            }, one.Label);
            combo.MinWidth = 150;
            combo.LostKeyboardFocus += (s, e) => { if (capturing) { capturing = false; show(); } };
            combo.PreviewKeyDown += (s, e) =>
            {
                if (!capturing) return;
                var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                e.Handled = true;
                if (key == System.Windows.Input.Key.Escape) { capturing = false; show(); return; }
                var text = Keys.Describe(System.Windows.Input.Keyboard.Modifiers, key);
                if (text == "") { if (!IsModifier(key)) report("Ajoute Ctrl, Alt ou Win à la touche."); return; }
                capturing = false;
                report(Keys.Set(one.Id, text));
                show();
            };
            show();
            var off = Push("Désactiver", () => { report(Keys.Set(one.Id, "")); show(); }, one.Label);
            var back = Push("Par défaut", () => { report(Keys.Set(one.Id, one.Default)); show(); }, one.Label);
            DockPanel.SetDock(back, Dock.Right);
            DockPanel.SetDock(off, Dock.Right);
            off.Margin = new Thickness(0, 0, 6, 0);
            combo.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(combo, Dock.Right);
            var name = Ui.Text(one.Label, 13, "Ink");
            name.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(back);
            line.Children.Add(off);
            line.Children.Add(combo);
            line.Children.Add(name);
            body.Children.Add(line);
            body.Children.Add(message);
        }

        static bool IsModifier(System.Windows.Input.Key key)
        {
            return key == System.Windows.Input.Key.LeftCtrl || key == System.Windows.Input.Key.RightCtrl || key == System.Windows.Input.Key.LeftAlt || key == System.Windows.Input.Key.RightAlt
                || key == System.Windows.Input.Key.LeftShift || key == System.Windows.Input.Key.RightShift || key == System.Windows.Input.Key.LWin || key == System.Windows.Input.Key.RWin || key == System.Windows.Input.Key.System;
        }

        void HideList(Panel body)
        {
            Head(body, "Programmes qui masquent l'îlot", "L'îlot s'efface tant qu'un de ces programmes est devant, sur son écran, même sans plein écran. Il revient dès que tu changes de fenêtre.");
            ProgramList(body);
        }

        // La liste des programmes : un nom par ligne, un champ pour en ajouter, ou le programme qu'on va mettre devant.
        void ProgramList(Panel body)
        {
            var list = new StackPanel();
            Action fill = null;
            fill = () =>
            {
                list.Children.Clear();
                var names = Hiders.Parse(Settings.HideApps);
                if (names.Count == 0) list.Children.Add(Ui.Text("Aucun programme.", 12.5, "Muted"));
                foreach (var one in names)
                {
                    var name = one;
                    var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
                    var remove = Ui.Button("Retirer", "Soft", (s, e) => { Settings.HideApps = Hiders.Without(Settings.HideApps, name); shell.Bar.WatchFullscreen(); fill(); }, "Retirer " + name + " de la liste");
                    DockPanel.SetDock(remove, Dock.Right);
                    line.Children.Add(remove);
                    var text = Ui.Text(name, 13, "Ink");
                    text.VerticalAlignment = VerticalAlignment.Center;
                    line.Children.Add(text);
                    list.Children.Add(line);
                }
            };
            fill();
            body.Children.Add(list);

            var add = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
            var box = new TextBox { MaxLength = 60, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(box, "Nom du programme à ajouter, sans .exe");
            var ok = Ui.Button("Ajouter", "Soft", (s, e) => { }, "Ajouter ce programme à la liste");
            Action commit = () =>
            {
                if (Hiders.Clean(box.Text) == "") return;
                Settings.HideApps = Hiders.With(Settings.HideApps, box.Text);
                box.Text = "";
                shell.Bar.WatchFullscreen();
                fill();
            };
            ok.Click += (s, e) => commit();
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; commit(); } };
            DockPanel.SetDock(ok, Dock.Right);
            add.Children.Add(ok);
            add.Children.Add(box);
            body.Children.Add(add);
            body.Children.Add(Ui.Text("Le nom du programme, comme dans le Gestionnaire des tâches, sans .exe (par exemple vlc ou POWERPNT).", 12, "Muted"));

            // Plus simple : mettre le programme devant, il est lu quatre secondes plus tard.
            Button pick = null;
            int left = 0;
            DispatcherTimer wait = null;
            pick = Push("Ajouter le programme que je mets devant", () =>
            {
                if (wait != null && wait.IsEnabled) return;
                left = 4;
                pick.Content = "Passe sur le programme… " + left;
                wait = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (s, e) =>
                {
                    if (--left > 0) { pick.Content = "Passe sur le programme… " + left; return; }
                    wait.Stop();
                    pick.Content = "Ajouter le programme que je mets devant";
                    int pid;
                    Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                    var found = pid == System.Diagnostics.Process.GetCurrentProcess().Id ? "" : Hiders.NameOf(pid);
                    if (found == "") return;  // les réglages eux-mêmes ne comptent pas
                    Settings.HideApps = Hiders.With(Settings.HideApps, found);
                    shell.Bar.WatchFullscreen();
                    fill();
                }, Dispatcher);
                wait.Start();
            });
            Closed += (s, e) => { if (wait != null) wait.Stop(); };
            body.Children.Add(Row(pick));
        }

        void Warnings(Panel body)
        {
            var alerts = shell.Alerts;
            if (alerts == null) { Head(body, "Alertes", "Lecture en cours…"); return; }
            Func<string, string, string, UIElement> rule = (text, note, name) =>
                Switch(text, note, Ui.Flag(alerts, name), on => shell.Engine.Send("do", "alerts", "set", name, "value", on));
            var levels = Menus.Words(alerts, "levels");

            Head(body, "Me prévenir quand", null);
            body.Children.Add(rule("Un quota est bientôt épuisé", null, "low"));
            var steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            foreach (var one in new[] { 25, 10, 5 })
            {
                var level = one;
                var box = new CheckBox { Content = level + " %", Style = Ui.Style("Step"), IsChecked = levels.Contains(level.ToString()), Margin = new Thickness(0, 0, 6, 0) };
                AutomationProperties.SetName(box, "Prévenir à " + level + " % restants");
                Live(box);
                box.Click += (s, e) => shell.Engine.Send("do", "alerts", "set", "level", "level", level, "value", box.IsChecked == true);
                steps.Children.Add(box);
            }
            body.Children.Add(steps);
            body.Children.Add(rule("Un quota est revenu", null, "back"));
            body.Children.Add(rule("Une session attend ma réponse", "Claude seulement.", "waiting"));
            body.Children.Add(rule("Un travail est terminé", "À partir de 30 secondes de travail.", "done"));
            body.Children.Add(rule("Une connexion a expiré", null, "login"));

            Head(body, "Comment", null);
            body.Children.Add(rule("Aussi dans les notifications Windows", null, "windows"));
            body.Children.Add(rule("Silence la nuit", "De 22 h à 8 h.", "night"));
            body.Children.Add(Switch("Silence pendant 1 heure", null, Ui.Flag(alerts, "quiet"), on => shell.Engine.Send("do", "alerts", "set", "quiet", "value", on)));
            body.Children.Add(Row(Push("Essayer une alerte", () =>
            {
                var first = shell.Accounts().OrderByDescending(a => Ui.Flag(a, "running")).FirstOrDefault();
                if (first != null) shell.Do("alerts", first, "set", "try");
            })));
        }

        // --- Messages planifiés : le moteur envoie par la ligne de commande officielle, jamais par des frappes.
        string planKey = "", planSession = "", planMessage = "", planTime = "";
        int planWhen;  // 0 : au prochain reset du quota, 1 : à une heure

        static double Epoch(DateTime local) { return (local.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }
        static DateTime FromEpoch(double seconds) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime(); }

        void Planner(Panel body)
        {
            var people = shell.Accounts().Where(a => Ui.Str(a, "app") == "claude" || Ui.Str(a, "app") == "codex").ToList();
            Head(body, "Planifier un message", "Reprend une conversation à l'heure choisie, avec la ligne de commande officielle de Claude ou de Codex. Rien ne part si le PC est en veille : la tâche est alors marquée « manqué ».");
            if (people.Count == 0) { body.Children.Add(Ui.Text("Aucun compte Claude ou Codex.", 13, "Muted")); }
            else
            {
                if (!people.Any(a => Shell.KeyOf(a) == planKey)) { planKey = Shell.KeyOf(people[0]); planSession = ""; AskSessions(people[0]); }
                var account = people.First(a => Shell.KeyOf(a) == planKey);
                var label = Ui.Text("Compte", 13, "Ink");
                label.Margin = new Thickness(0, 4, 0, 6);
                body.Children.Add(label);
                body.Children.Add(Choice(people.Select(a => Ui.Str(a, "label")).ToList(), people.IndexOf(account), rank =>
                {
                    planKey = Shell.KeyOf(people[rank]);
                    planSession = "";
                    AskSessions(people[rank]);
                    Later(Repaint);
                }));

                var which = Ui.Text("Conversation", 13, "Ink");
                which.Margin = new Thickness(0, 16, 0, 6);
                body.Children.Add(which);
                var list = shell.SessionList;
                var items = Ui.Str(list, "app") == Ui.Str(account, "app") && Ui.Str(list, "name") == Ui.Str(account, "name") ? Ui.List(list, "items").Take(8).ToList() : new List<Dictionary<string, object>>();
                if (items.Count == 0) body.Children.Add(Ui.Text("Aucune conversation récente trouvée pour ce compte.", 12.5, "Muted"));
                foreach (var one in items)
                {
                    var id = Ui.Str(one, "id");
                    var words = Ui.Str(one, "title") + (Ui.Str(one, "cwd") == "" ? "" : "  ·  " + System.IO.Path.GetFileName(Ui.Str(one, "cwd").TrimEnd('\\', '/')));
                    var pick = new RadioButton { Content = words, Style = Ui.Style("Tab"), GroupName = "sessions", IsChecked = id == planSession };
                    AutomationProperties.SetName(pick, words);
                    pick.Click += (s, e) => planSession = id;
                    body.Children.Add(pick);
                }

                var box = Field(body, "Message", planMessage, true);
                box.TextChanged += (s, e) => planMessage = box.Text;
                var note = Ui.Text("Il est gardé sur ce PC jusqu'à l'envoi, puis effacé. N'y mets ni mot de passe ni clé.", 12, "Muted");
                note.Margin = new Thickness(0, 4, 0, 0);
                body.Children.Add(note);

                var when = Ui.Text("Quand", 13, "Ink");
                when.Margin = new Thickness(0, 16, 0, 6);
                body.Children.Add(when);
                body.Children.Add(Choice(new[] { "Au prochain reset du quota", "À une heure" }, planWhen, rank => { planWhen = rank; Later(Repaint); }));
                TextBox time = null;
                if (planWhen == 1)
                {
                    time = Field(body, "Heure (par exemple 14:10, aujourd'hui ou demain)", planTime, false);
                    time.MaxLength = 5;
                    time.Width = 100;
                    time.HorizontalAlignment = HorizontalAlignment.Left;
                    time.TextChanged += (s, e) => planTime = time.Text;
                }
                body.Children.Add(Row(Push("Planifier", () =>
                {
                    if (planSession == "") { shell.Say("Choisis une conversation.", "error"); return; }
                    double at = 0;
                    if (planWhen == 1)
                    {
                        DateTime parsed;
                        if (!DateTime.TryParseExact(planTime.Trim(), new[] { "H:mm", "HH:mm" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsed))
                        { shell.Say("Écris l'heure comme 14:10.", "error"); return; }
                        var target = DateTime.Today.Add(parsed.TimeOfDay);
                        if (target <= DateTime.Now) target = target.AddDays(1);
                        at = Epoch(target);
                    }
                    var chosen = items.FirstOrDefault(i => Ui.Str(i, "id") == planSession);
                    shell.Engine.Send("do", "plan", "app", Ui.Str(account, "app"), "name", Ui.Str(account, "name"), "session", planSession,
                        "title", Ui.Str(chosen, "title"), "cwd", Ui.Str(chosen, "cwd"), "message", planMessage,
                        "when", planWhen == 0 ? "reset" : "time", "at", at);
                    planMessage = "";
                    Later(Repaint);
                })));
            }

            Head(body, "Messages planifiés", "Un envoi qui n'a pas pu partir à l'heure n'est jamais renvoyé en retard sans toi.");
            var plans = shell.Plans.ToList();
            if (plans.Count == 0) body.Children.Add(Ui.Text("Rien de planifié.", 13, "Muted"));
            foreach (var plan in plans)
            {
                var id = Ui.Str(plan, "id");
                bool waiting = Ui.Str(plan, "status") == "planned";
                var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var drop = Push(waiting ? "Annuler" : "Retirer", () => { shell.Engine.Send("do", waiting ? "plan_cancel" : "plan_forget", "id", id); }, Ui.Str(plan, "title"));
                DockPanel.SetDock(drop, Dock.Right);
                line.Children.Add(drop);
                var texts = new StackPanel();
                var owner = shell.Find(Ui.Str(plan, "app") + "|" + Ui.Str(plan, "name"));
                texts.Children.Add(Ui.Text((owner == null ? Ui.Str(plan, "app") : Ui.Str(owner, "label")) + "  ·  " + Ui.Str(plan, "title"), 13, "Ink"));
                var state = FromEpoch(Convert.ToDouble(plan["at"])).ToString("HH:mm 'le' dd/MM") + "  ·  " + Ui.Str(plan, "label")
                    + (Ui.Str(plan, "detail") == "" || waiting ? "" : " (" + Ui.Str(plan, "detail") + ")") + (Ui.Str(plan, "when") == "reset" ? "  ·  au reset du quota" : "");
                texts.Children.Add(Ui.Text(state, 12, Ui.Str(plan, "status") == "failed" || Ui.Str(plan, "status") == "missed" || Ui.Str(plan, "status") == "unknown" ? "Low" : "Muted"));
                line.Children.Add(texts);
                body.Children.Add(line);
            }
        }

        void AskSessions(Dictionary<string, object> account)
        {
            shell.Engine.Send("do", "sessions", "app", Ui.Str(account, "app"), "name", Ui.Str(account, "name"));
        }

        void People(Panel body)
        {
            Head(body, "Comptes", "Choisis quand chaque compte apparaît dans l'îlot.");
            var muted = shell.Alerts == null ? new List<string>() : Menus.Words(shell.Alerts, "muted");
            var accounts = shell.Accounts().ToList();
            if (accounts.Count == 0) body.Children.Add(Ui.Text("Lecture en cours…", 13, "Muted"));
            for (int k = 0; k < accounts.Count; k++)
            {
                var account = accounts[k];
                var key = Shell.KeyOf(account);
                var app = Ui.Str(account, "app");
                bool running = Ui.Flag(account, "running"), login = Ui.Str(account, "name") != "" && Ui.Flag(account, "signed_out");

                var top = new DockPanel { Margin = new Thickness(0, k == 0 ? 4 : 14, 0, 0) };
                var acts = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(acts, Dock.Right);
                acts.Children.Add(Push("Renommer", () => shell.Menus.Rename(shell.Find(key) ?? account), Ui.Str(account, "label")));
                var look = Push("Identité", () => shell.Menus.Identity(shell.Find(key) ?? account), Ui.Str(account, "label"));
                look.Margin = new Thickness(8, 0, 0, 0);
                acts.Children.Add(look);
                if (running)
                {
                    var again = Push("Redémarrer", () => shell.Do("restart", shell.Find(key) ?? account), Ui.Str(account, "label"));
                    again.Margin = new Thickness(8, 0, 0, 0);
                    acts.Children.Add(again);
                }
                var open = Push(login ? "Se connecter" : running ? "Afficher" : "Ouvrir", () => shell.Show(key), Ui.Str(account, "label"));
                open.Margin = new Thickness(8, 0, 0, 0);
                acts.Children.Add(open);
                top.Children.Add(acts);
                top.Children.Add(Ui.Stripe(account, 30, new Thickness(0, 0, 8, 0)));
                if (Ui.Str(account, "glyph") != "")
                {
                    var mark = Ui.Text(Ui.Str(account, "glyph"), 20, "Ink");
                    mark.Width = 26;
                    mark.TextAlignment = TextAlignment.Center;
                    mark.Margin = new Thickness(0, 0, 11, 0);
                    mark.TextTrimming = TextTrimming.None;
                    top.Children.Add(mark);
                }
                else
                {
                    var icon = new Image { Source = Icons.Get(Ui.Str(account, "icon")), Width = 26, Height = 26, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
                    RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                    top.Children.Add(icon);
                }
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                names.Children.Add(Ui.Text(Ui.Str(account, "label"), 14, "Ink", true));
                names.Children.Add(Ui.Text((app == "codex" ? "Codex, " : app == "claude" ? "Claude, " : "") + (login ? "déconnecté" : running ? "ouvert" : "fermé"), 12, "Muted"));
                if (Ui.Str(account, "note") != "") names.Children.Add(Ui.Text(Ui.Str(account, "note"), 12, "Muted"));
                top.Children.Add(names);
                body.Children.Add(top);

                var modes = new[] { "open", "always", "never" };
                var second = new DockPanel { Margin = new Thickness(37, 8, 0, 0), LastChildFill = false };
                second.Children.Add(Choice(new[] { "Quand il est ouvert", "Toujours", "Jamais" }, Array.IndexOf(modes, Settings.BarMode(key)),
                    rank => { Settings.SetBarMode(key, modes[rank]); shell.Redraw(); }));
                if (shell.Alerts != null)
                {
                    var bell = Switch("Alertes", null, !muted.Contains(key), on => shell.Engine.Send("do", "alerts", "set", "account", "account", key, "value", on));
                    AutomationProperties.SetName(bell, "Alertes de " + Ui.Str(account, "label"));
                    DockPanel.SetDock(bell, Dock.Right);
                    second.Children.Add(bell);
                }
                body.Children.Add(second);
                var badges = new[] { "off", "dot", "initial" };
                var third = new DockPanel { Margin = new Thickness(37, 8, 0, 0), LastChildFill = false };
                third.Children.Add(Ui.Text("Pastille dans la barre des tâches", 12, "Muted"));
                var badge = Choice(new[] { "Aucune", "Couleur", "Initiale" }, Array.IndexOf(badges, Settings.Badge(key)),
                    rank => { Settings.SetBadge(key, badges[rank]); shell.Mark(); });
                badge.Margin = new Thickness(10, 0, 0, 0);
                third.Children.Add(badge);
                body.Children.Add(third);
                if (k < accounts.Count - 1) body.Children.Add(new Border { Height = 1, Background = Ui.Brush("Line"), Margin = new Thickness(0, 14, 0, 0) });
            }

            Head(body, "En arrière-plan", null);
            body.Children.Add(Switch("Fermer pour de bon un compte resté en arrière-plan",
                "Fenêtre fermée, il peut continuer à tourner caché près de l'horloge. Sans session au travail depuis 1 min 30, Quotax le ferme pour libérer la mémoire.",
                shell.CloseHidden, on => shell.Engine.Send("do", "close_hidden", "value", on)));

            body.Children.Add(Switch("Proposer de rouvrir les comptes après une mise à jour",
                "Quand Claude ou Codex se met à jour, Windows ferme leurs fenêtres. Quotax propose alors de rouvrir celles qui étaient ouvertes, sans rien lancer sans ton accord.",
                shell.OfferRelaunch, on => shell.Engine.Send("do", "offer_relaunch", "value", on)));

            Head(body, "Ajouter ou supprimer", null);
            var more = new WrapPanel();
            foreach (var button in new[] { Push("Ajouter un compte Claude", () => shell.Menus.Add("claude", "Claude")), Push("Ajouter un compte Codex", () => shell.Menus.Add("codex", "Codex")),
                                           Push("Supprimer (menu complet)", () => shell.Engine.Send("do", "menu")) })
            {
                button.Margin = new Thickness(0, 0, 8, 8);
                more.Children.Add(button);
            }
            body.Children.Add(more);
        }

        // --- Historique : ce qui restait sur chaque quota, et l'estimation au rythme actuel.
        int range;
        StackPanel plots;

        void History(Panel body)
        {
            Head(body, "Historique", "Ce qui restait sur chaque quota, relevé toutes les 5 minutes. Gardé 30 jours sur ce PC, rien n'est envoyé.");
            body.Children.Add(Choice(new[] { "24 heures", "7 jours" }, range, rank => { range = rank; Plot(); }));
            plots = new StackPanel();
            body.Children.Add(plots);
            Plot();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
            row.Children.Add(Push("Exporter en CSV…", Export));
            var clear = Push("Effacer l'historique…", () => shell.Ask(new Box("Effacer tout l'historique des quotas ? Les estimations repartent de zéro.", "Effacer",
                text => shell.Engine.Send("do", "history", "set", "clear"), null)));
            clear.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(clear);
            body.Children.Add(row);
        }

        // Les relevés : une ligne JSON chacun. Une ligne coupée par un arrêt brutal est ignorée.
        List<Dictionary<string, object>> Samples()
        {
            var found = new List<Dictionary<string, object>>();
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            try
            {
                using (var stream = new System.IO.FileStream(shell.HistoryFile, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                using (var reader = new System.IO.StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        try { var one = json.DeserializeObject(line) as Dictionary<string, object>; if (one != null && one.ContainsKey("t")) found.Add(one); }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }  // chemin pas encore connu
            return found;
        }

        void Plot()
        {
            if (plots == null) return;
            plots.Children.Clear();
            double now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), from = now - (range == 0 ? 86400 : 7 * 86400);
            var samples = Samples().Where(s => Convert.ToDouble(s["t"]) >= from).ToList();
            var colors = Look.Now.Light ? new[] { Color.FromRgb(0x25, 0x7d, 0xe0), Color.FromRgb(0xf4, 0x72, 0x30) }
                                        : new[] { Color.FromRgb(0x33, 0x8c, 0xed), Color.FromRgb(0xe7, 0x66, 0x24) };
            foreach (var account in shell.Accounts())
            {
                var key = Shell.KeyOf(account);
                var mine = samples.Where(s => Ui.Str(s, "k") == key).ToList();
                if (mine.Count == 0) continue;
                var app = Ui.Str(account, "app");
                var title = Ui.Text(Ui.Str(account, "label") + Ui.Suffix(app), 14, "Ink", true);
                title.Margin = new Thickness(0, plots.Children.Count == 0 ? 14 : 26, 0, 0);
                plots.Children.Add(title);
                foreach (var family in mine.GroupBy(s => Ui.Str(s, "g")))
                {
                    if (family.Key != "") { var name = Ui.Text(family.Key, 12.5, "Muted", true); name.Margin = new Thickness(0, 8, 0, 0); plots.Children.Add(name); }
                    var traces = family.GroupBy(s => Ui.Str(s, "l")).OrderBy(g => g.Key == "5h" ? 0 : 1).Take(2).Select((g, rank) => new Trace
                    {
                        Name = Ui.Pretty(g.Key), Color = colors[rank],
                        Points = g.Select(s => new Sample { Time = Convert.ToDouble(s["t"]), Left = Convert.ToDouble(s["left"]), Reset = s.ContainsKey("r") ? Convert.ToDouble(s["r"]) : 0 }).OrderBy(p => p.Time).ToList(),
                    }).ToList();
                    // Légende : chaque limite, sa couleur, et ce qu'elle annonce au rythme actuel.
                    var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
                    foreach (var trace in traces)
                    {
                        var limit = Ui.List(account, "limits").FirstOrDefault(l => Ui.Str(l, "group") == family.Key && Ui.Pretty(Ui.Str(l, "label")) == trace.Name);
                        var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 2) };
                        item.Children.Add(new Border { Width = 14, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(trace.Color), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                        item.Children.Add(Ui.Text(trace.Name, 12.5, "Ink", true));
                        var pace = Ui.Pace(limit);
                        if (pace != "") item.Children.Add(Ui.Text(", " + pace, 12.5, "Muted"));
                        legend.Children.Add(item);
                    }
                    plots.Children.Add(legend);
                    plots.Children.Add(new Trend(traces, from, now));
                }
            }
            if (plots.Children.Count > 0) return;
            var none = Ui.Text("Pas encore de relevé sur cette période. Les courbes se remplissent au fil des relevés.", 13, "Muted");
            none.TextWrapping = TextWrapping.Wrap;
            none.Margin = new Thickness(0, 14, 0, 0);
            plots.Children.Add(none);
        }

        // Pour un tableur : séparateur point-virgule et UTF-8 avec BOM, comme l'attend Excel en français.
        void Export()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "historique-quotas.csv", Filter = "Tableur CSV|*.csv", DefaultExt = ".csv" };
            if (dialog.ShowDialog(this) != true) return;
            var labels = shell.Accounts().ToDictionary(Shell.KeyOf, a => Ui.Str(a, "label"));
            var lines = new List<string> { "Date;Compte;Quota;Limite;Restant (%);Remise à zéro" };
            Func<object, string> date = t => { var v = Convert.ToDouble(t); return v <= 0 ? "" : DateTimeOffset.FromUnixTimeSeconds((long)v).LocalDateTime.ToString("yyyy-MM-dd HH:mm"); };
            Func<string, string> cell = s => s.IndexOfAny(new[] { ';', '"', '\n' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
            foreach (var s in Samples())
            {
                string key = Ui.Str(s, "k"), name;
                lines.Add(string.Join(";", new[] { date(s["t"]), cell(labels.TryGetValue(key, out name) ? name : key), cell(Ui.Str(s, "g")), Ui.Pretty(Ui.Str(s, "l")),
                    Ui.Str(s, "left"), s.ContainsKey("r") ? date(s["r"]) : "" }));
            }
            try { System.IO.File.WriteAllLines(dialog.FileName, lines, new System.Text.UTF8Encoding(true)); shell.Say("Historique exporté : " + (lines.Count - 1) + " relevés", "ok"); }
            catch (System.IO.IOException error) { shell.Say("Export impossible : " + error.Message, "error"); }
            catch (UnauthorizedAccessException) { shell.Say("Export impossible : ce dossier est protégé.", "error"); }
        }

        // --- Signaler : la page GitHub s'ouvre déjà remplie, c'est l'utilisateur qui l'envoie.
        const string Issues = "https://github.com/Karmadibsa/quotax/issues";
        string subject = "", details = "";
        int kind;
        bool facts = true;

        // La ligne de version change sur place : un texte en cours de saisie ne bouge pas.
        TextBlock release, releaseNote, diagLines, shownFacts;
        Button check, install, diagExport, diagRefresh;

        void News()
        {
            drawn = Seen();
            var step = Ui.Str(shell.Update, "step");
            var next = Ui.Str(shell.Update, "version");
            bool auto = Ui.Flag(shell.Update, "auto");
            release.Text = next == "" ? "Quotax " + shell.Version : "Quotax " + next + " est disponible";
            releaseNote.Text = step == "checking" ? "Recherche d'une nouvelle version…"
                : step == "installing" || step == "ready" ? "Installation en cours, l'îlot va redémarrer."
                : next == "" ? "Aucune version plus récente trouvée."
                : auto ? "Tu as la version " + shell.Version + ". Le téléchargement est vérifié, et l'ancienne version est gardée."
                : "Tu as la version " + shell.Version + ". Cette copie se met à jour depuis GitHub.";
            check.IsEnabled = step == "";
            install.IsEnabled = step == "";
            install.Content = auto ? "Installer" : "Voir sur GitHub";
            AutomationProperties.SetName(install, (string)install.Content);
            install.Visibility = next == "" ? Visibility.Collapsed : Visibility.Visible;
            check.Content = next == "" ? "Vérifier" : "Nouveautés";
            AutomationProperties.SetName(check, next == "" ? "Vérifier les mises à jour" : "Voir les nouveautés");
            check.Visibility = next != "" && !auto ? Visibility.Collapsed : Visibility.Visible;
            if (diagLines != null) Diag();
        }

        // Le diagnostic vient du moteur, déjà expurgé : on affiche exactement ce qui pourra être exporté.
        void Diag()
        {
            var report = shell.Diagnostic;
            diagLines.Text = report != null ? string.Join("\n", Menus.Words(report, "summary").ToArray()) : shell.Diagnosing ? "Lecture en cours…" : "";
            diagRefresh.IsEnabled = !shell.Diagnosing;
            diagExport.IsEnabled = report != null && !shell.Diagnosing;
            if (shownFacts != null) shownFacts.Text = Report.Facts(shell);
        }

        void Help(Panel body)
        {
            release = Ui.Text("", 14, "Ink", true);
            releaseNote = Ui.Text("", 12, "Muted");
            releaseNote.TextWrapping = TextWrapping.Wrap;
            releaseNote.Margin = new Thickness(0, 3, 0, 0);
            AutomationProperties.SetLiveSetting(releaseNote, AutomationLiveSetting.Polite);
            check = Push("Vérifier", () => { if (Ui.Str(shell.Update, "version") == "") shell.Engine.Send("do", "check_update"); else shell.Browse(Ui.Str(shell.Update, "url")); });
            install = Ui.Button("Installer", "Primary", (s, e) => shell.Upgrade());
            install.Margin = new Thickness(8, 0, 0, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            buttons.Children.Add(check);
            buttons.Children.Add(install);
            var words = new StackPanel();
            words.Children.Add(release);
            words.Children.Add(releaseNote);
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
            DockPanel.SetDock(buttons, Dock.Right);
            top.Children.Add(buttons);
            top.Children.Add(words);
            body.Children.Add(top);
            News();

            Head(body, "Diagnostic", "Ce que Quotax sait de ton installation. Tout reste sur ce PC : rien n'est envoyé. Les noms de comptes, e-mails, dossiers personnels et jetons sont masqués.");
            diagLines = Ui.Text("", 12, "Muted");
            diagLines.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(diagLines, AutomationLiveSetting.Polite);
            body.Children.Add(diagLines);
            diagRefresh = Push("Actualiser", () => shell.Engine.Send("do", "diagnostic"));
            diagExport = Push("Exporter le rapport", () => new ReportView(shell, Ui.Str(shell.Diagnostic, "text")) { Owner = this }.ShowDialog());
            diagExport.Margin = new Thickness(8, 0, 0, 0);
            var diagRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            diagRow.Children.Add(diagRefresh);
            diagRow.Children.Add(diagExport);
            body.Children.Add(diagRow);
            if (shell.Diagnostic == null && !shell.Diagnosing) shell.Engine.Send("do", "diagnostic");

            Head(body, "Assistant de bienvenue", "Revoir ce que Quotax a trouvé sur ce PC, choisir ce que l'îlot affiche et rappeler ses gestes et raccourcis.");
            body.Children.Add(Push("Ouvrir l'assistant…", shell.Welcome));

            Head(body, "Sauvegarder les réglages", "Un fichier avec le style, les animations, l'îlot, les noms des comptes, les alertes et les options. Jamais les connexions, jetons, sessions, profils ni l'historique des quotas : à toi de les reconnecter sur un autre PC. Avant toute restauration, tu vois ce qui change et tu confirmes.");
            var saves = new StackPanel { Orientation = Orientation.Horizontal };
            saves.Children.Add(Push("Exporter…", SaveSettings));
            var load = Push("Restaurer…", LoadSettings);
            load.Margin = new Thickness(8, 0, 0, 0);
            saves.Children.Add(load);
            var undo = Push("Annuler la dernière restauration", () => shell.Engine.Send("do", "backup", "set", "undo"));
            undo.Margin = new Thickness(8, 0, 0, 0);
            saves.Children.Add(undo);
            body.Children.Add(saves);

            Head(body, "Signaler un problème ou une idée", "La page GitHub s'ouvre déjà remplie. Rien ne part avant que tu valides là-bas. Il faut un compte GitHub, et le message sera public.");
            body.Children.Add(Choice(new[] { "Un problème", "Une idée" }, kind, rank => kind = rank));

            var title = Field(body, "En une phrase", subject, false);
            var text = Field(body, "Ce que tu faisais, et ce qui s'est passé", details, true);
            var send = Ui.Button("Continuer sur GitHub", "Primary", (s, e) => shell.Browse(Report.Link(Issues, subject, details, kind == 1, facts ? Report.Facts(shell) : "")));
            send.IsEnabled = subject.Trim() != "";
            title.TextChanged += (s, e) => { subject = title.Text; send.IsEnabled = subject.Trim() != ""; };
            text.TextChanged += (s, e) => details = text.Text;

            var shown = Ui.Text(Report.Facts(shell), 12, "Muted");
            shown.TextWrapping = TextWrapping.Wrap;
            shownFacts = shown;
            Diag();
            shown.Opacity = facts ? 1 : 0.35;
            var join = Switch("Joindre les infos techniques", "Sans nom de compte ni connexion. Voici tout ce qui est joint :", facts,
                on => { facts = on; Motion.Run(shown, OpacityProperty, on ? 1 : 0.35, Motion.Base); });
            join.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(join);
            body.Children.Add(shown);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
            row.Children.Add(send);
            var all = Push("Voir les signalements", () => shell.Browse(Issues));
            all.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(all);
            body.Children.Add(row);
        }

        void SaveSettings()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "reglages-quotax.json", Filter = "Réglages Quotax|*.json", DefaultExt = ".json" };
            if (dialog.ShowDialog(this) == true) shell.Engine.Send("do", "backup", "set", "export", "path", dialog.FileName);
        }

        void LoadSettings()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Réglages Quotax|*.json", DefaultExt = ".json" };
            if (dialog.ShowDialog(this) == true) shell.Engine.Send("do", "backup", "set", "import", "path", dialog.FileName);
        }

        static TextBox Field(Panel body, string label, string value, bool tall)
        {
            var name = Ui.Text(label, 13, "Ink");
            name.Margin = new Thickness(0, 16, 0, 6);
            body.Children.Add(name);
            var box = new TextBox { Text = value, MaxLength = tall ? 3000 : 120 };
            if (tall) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.Height = 110; box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
            AutomationProperties.SetName(box, label);
            body.Children.Add(box);
            return box;
        }

        // --- Éléments
        static void Head(Panel body, string text, string note)
        {
            var title = Ui.Text(text, 16, "Ink", true);
            title.Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 26, 0, note == null ? 10 : 3);
            AutomationProperties.SetName(title, text);
            body.Children.Add(title);
            if (note == null) return;
            var words = Ui.Text(note, 12.5, "Muted");
            words.TextWrapping = TextWrapping.Wrap;
            words.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(words);
        }

        // Toute la ligne répond au clic.
        internal static CheckBox Switch(string text, string note, bool on, Action<bool> set)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text(text, 13, "Ink"));
            if (note != null)
            {
                var more = Ui.Text(note, 12, "Muted");
                more.TextWrapping = TextWrapping.Wrap;
                words.Children.Add(more);
            }
            var box = new CheckBox { Content = words, Style = Ui.Style("Switch"), IsChecked = on };
            AutomationProperties.SetName(box, text);
            if (note != null) AutomationProperties.SetHelpText(box, note);
            Live(box);
            box.Click += (s, e) => set(box.IsChecked == true);
            return box;
        }

        // En place dès le premier affichage, animé ensuite.
        static void Live(CheckBox box)
        {
            box.Loaded += (s, e) => Flow.Settle(box, false);
            RoutedEventHandler change = (s, e) => { if (box.IsLoaded) Flow.Settle(box, true); };
            box.Checked += change;
            box.Unchecked += change;
        }

        static FrameworkElement Choice(IList<string> names, int current, Action<int> pick)
        {
            var row = new Glider(Orientation.Horizontal, "PrimaryFill", "OnPrimary");
            for (int k = 0; k < names.Count; k++)
            {
                int rank = k;
                row.Add(new RadioButton { Content = names[k], Style = Ui.Style("Segment") }, names[k], k == current, () => pick(rank));
            }
            return new Border { Child = row, Background = Ui.Brush("Raised"), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
        }

        static Button Push(string text, Action act, string about = null)
        {
            return Ui.Button(text, "Soft", (s, e) => act(), about == null ? text : text + " " + about);
        }

        static FrameworkElement Row(FrameworkElement item)
        {
            item.HorizontalAlignment = HorizontalAlignment.Left;
            item.Margin = new Thickness(0, 12, 0, 0);
            return item;
        }
    }

    // Le contenu d'un signalement. Jamais de nom de compte, de dossier personnel ni de connexion.
    static class Report
    {
        public static string Facts(Shell shell)
        {
            var lines = new List<string>();
            lines.Add("Quotax " + (shell.Version == "" ? "(version inconnue)" : shell.Version));
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                lines.Add("Windows, version " + (key == null ? "inconnue" : key.GetValue("CurrentBuildNumber") + "." + key.GetValue("UBR")) + ", écran à " + Math.Round(Depth.Pixels * 100) + " %");
            lines.Add("Style " + Look.Now.Label.ToLower() + (Look.Now.Tint == null ? "" : ", effet " + (Settings.Glass + 1) + " sur 4") + ", animations " + Motion.Levels[Math.Max(0, Math.Min(3, Settings.Motion))].ToLower());
            var apps = shell.Accounts().GroupBy(a => Ui.Str(a, "app")).Select(g => g.Count() + " " + (Ui.Accent(g.Key))).ToArray();
            lines.Add("Comptes : " + (apps.Length == 0 ? "aucun" : string.Join(", ", apps)));
            var error = LastError(shell);
            if (error != "") lines.Add("Dernière erreur : " + error);
            if (shell.Diagnostic != null) lines.AddRange(Menus.Words(shell.Diagnostic, "summary").Skip(1).Select(l => "- " + l));
            return string.Join("\n", lines.ToArray());
        }

        static string LastError(Shell shell)
        {
            try
            {
                var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Program.Exe), "data", Program.ErrorLog);
                if (!System.IO.File.Exists(file)) file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file), "multiclaude-error.log");
                if (!System.IO.File.Exists(file)) return "";
                var last = System.IO.File.ReadAllText(file).Split(new[] { "\r\n\r\n" }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
                return Clean(string.Join("\n", last.Split('\n').Take(8).Select(l => l.TrimEnd()).ToArray()),
                    shell.Accounts().SelectMany(a => new[] { Ui.Str(a, "label"), Ui.Str(a, "name"), Ui.Str(a, "original") }));
            }
            catch (System.IO.IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        public static string Clean(string text, IEnumerable<string> names)
        {
            var hidden = names.Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName, Environment.MachineName });
            foreach (var one in hidden.Where(n => n.Length > 2).Distinct().OrderByDescending(n => n.Length))
                text = System.Text.RegularExpressions.Regex.Replace(text, System.Text.RegularExpressions.Regex.Escape(one), "[masqué]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return text.Length > 1200 ? text.Substring(0, 1200) + "…" : text;
        }

        // GitHub refuse les adresses trop longues : couper les infos techniques d'abord, puis le texte.
        public static string Link(string issues, string subject, string details, bool idea, string facts)
        {
            Func<string> link = () => issues + "/new?labels=" + (idea ? "enhancement" : "bug") + "&title=" + Uri.EscapeDataString(subject.Trim())
                + "&body=" + Uri.EscapeDataString(details.Trim() + (facts == "" ? "" : "\n\n---\n**Infos techniques**\n```\n" + facts + "\n```"));
            while (link().Length > 7000 && facts.Length > 400) facts = Cut(facts);
            while (link().Length > 7000 && details.Length > 100) details = Cut(details);
            return link();
        }

        static string Cut(string text)
        {
            int at = text.Length - 100;
            if (char.IsHighSurrogate(text[at - 1])) at--;  // ne pas couper un caractère en deux
            return text.Substring(0, at);
        }
    }

    // L'aperçu du rapport : exactement ce qui sera écrit dans le fichier. Rien n'est envoyé.
    class ReportView : Window
    {
        public ReportView(Shell shell, string text)
        {
            Title = "Rapport de diagnostic";
            Width = 640;
            Height = 520;
            MinWidth = 420;
            MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.Brush("Surface");
            Foreground = Ui.Brush("Ink");
            FontFamily = Ui.Font("Text");
            FontSize = 13;
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };

            var note = Ui.Text("Voici exactement ce qui sera enregistré. Les noms de comptes, e-mails, dossiers personnels et jetons sont déjà masqués. Rien n'est envoyé : tu peux joindre le fichier toi-même à un signalement.", 12.5, "Muted");
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(18, 16, 18, 10);
            var box = new TextBox { Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, Margin = new Thickness(18, 0, 18, 0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            AutomationProperties.SetName(box, "Contenu du rapport");

            var save = Ui.Button("Enregistrer…", "Primary", (s, e) => Save(shell, text));
            var copy = Ui.Button("Copier", "Soft", (s, e) => Copy(shell, text));
            var close = Ui.Button("Fermer", "Soft", (s, e) => Close());
            copy.Margin = close.Margin = new Thickness(8, 0, 0, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 12, 18, 16) };
            row.Children.Add(save);
            row.Children.Add(copy);
            row.Children.Add(close);

            var page = new DockPanel();
            DockPanel.SetDock(note, Dock.Top);
            DockPanel.SetDock(row, Dock.Bottom);
            page.Children.Add(note);
            page.Children.Add(row);
            page.Children.Add(box);
            Content = page;
        }

        void Save(Shell shell, string text)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "diagnostic-quotax.json", Filter = "Rapport JSON|*.json|Texte|*.txt", DefaultExt = ".json" };
            if (dialog.ShowDialog(this) != true) return;
            try { System.IO.File.WriteAllText(dialog.FileName, text, new System.Text.UTF8Encoding(false)); shell.Say("Rapport enregistré", "ok"); Close(); }
            catch (System.IO.IOException error) { shell.Say("Enregistrement impossible : " + error.Message, "error"); }
            catch (UnauthorizedAccessException) { shell.Say("Enregistrement impossible : ce dossier est protégé.", "error"); }
        }

        void Copy(Shell shell, string text)
        {
            try { Clipboard.SetText(text); shell.Say("Rapport copié", "ok"); }
            catch (System.Runtime.InteropServices.ExternalException) { shell.Say("Copie impossible : le presse-papiers est occupé.", "error"); }
        }
    }
}
