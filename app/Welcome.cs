// L'assistant de premier lancement : trois pages courtes, ignorables à tout moment, qui ne modifient rien sans clic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MultiClaude
{
    class WelcomeWindow : Window
    {
        readonly Shell shell;
        readonly Dictionary<string, bool> shown = new Dictionary<string, bool>();  // compte -> visible dans l'îlot
        bool startup;
        int step;
        readonly StackPanel page = new StackPanel();
        readonly TextBlock counter = Ui.Text("", 12, "Muted");
        readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button skip, back, next;

        static readonly string[] Included = { "claude", "codex", "antigravity" };  // les applications que l'îlot suit

        public WelcomeWindow(Shell shell)
        {
            this.shell = shell;
            startup = Settings.AtStartup;
            Title = "Bienvenue dans Quotax";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            UseLayoutRounding = true;
            Background = Ui.Brush("Surface");
            Foreground = Ui.Brush("Ink");
            FontFamily = Ui.Font("Text");
            FontSize = 13;
            System.Windows.Media.TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            skip = Ui.Button("Passer", "Soft", (s, e) => Close());
            back = Ui.Button("Retour", "Soft", (s, e) => Go(step - 1));
            next = Ui.Button("Suivant", "Primary", (s, e) => { if (step == 2) Finish(); else Go(step + 1); });
            back.Margin = new Thickness(0, 0, 8, 0);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(skip);
            buttons.Children.Add(back);
            buttons.Children.Add(next);
            var bottom = new DockPanel { Margin = new Thickness(0, 22, 0, 0), LastChildFill = true };
            DockPanel.SetDock(left, Dock.Left);
            bottom.Children.Add(left);
            bottom.Children.Add(buttons);

            var root = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
            counter.Margin = new Thickness(0, 0, 0, 10);
            AutomationProperties.SetLiveSetting(counter, AutomationLiveSetting.Polite);
            root.Children.Add(counter);
            root.Children.Add(page);
            root.Children.Add(bottom);
            Content = root;

            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
            Closed += (s, e) => { try { Settings.Welcomed = true; } catch (Exception) { } shell.WelcomeClosed(this); };
            Loaded += (s, e) => { Activate(); Go(0); };
        }

        // Le moteur a répondu : redessiner la première page, et seulement elle.
        public void Refresh() { if (step == 0 || step == 1) Go(step); }

        static string KeyOf(string app, string name) { return app + "|" + name; }

        void Go(int to)
        {
            step = Math.Max(0, Math.Min(2, to));
            page.Children.Clear();
            counter.Text = "Étape " + (step + 1) + " sur 3";
            back.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
            next.Content = step == 2 ? "Terminer" : "Suivant";
            AutomationProperties.SetName(next, step == 2 ? "Terminer" : "Suivant");
            if (step == 0) Found(); else if (step == 1) Choose(); else Tour();
            next.Focus();
        }

        static void Title_(Panel body, string text, string note)
        {
            var title = Ui.Text(text, 18, "Ink", true);
            AutomationProperties.SetName(title, text);
            body.Children.Add(title);
            var words = Ui.Text(note, 12.5, "Muted");
            words.TextWrapping = TextWrapping.Wrap;
            words.Margin = new Thickness(0, 4, 0, 12);
            body.Children.Add(words);
        }

        IEnumerable<Dictionary<string, object>> Found_() { return Ui.List(shell.Discovery, "items"); }

        // 1. Ce que Quotax a trouvé.
        void Found()
        {
            Title_(page, "Voici ce que Quotax a trouvé", "Il a seulement cherché les applications installées et les comptes déjà créés. Rien n'est ouvert ni modifié.");
            if (!shell.Discovered)
            {
                var wait = Ui.Text("Recherche en cours…", 13, "Muted");
                AutomationProperties.SetLiveSetting(wait, AutomationLiveSetting.Polite);
                page.Children.Add(wait);
                return;
            }
            var items = Found_().ToList();
            if (items.Count == 0) { page.Children.Add(Ui.Text("La recherche a échoué. Tu peux continuer : l'îlot montrera les comptes dès qu'il les voit.", 13, "Muted")); return; }
            foreach (var item in items)
            {
                bool installed = Ui.Flag(item, "installed");
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
                var mark = new TextBlock
                {
                    Text = installed ? "\uE73E" : "\uE711", FontFamily = Ui.Font("Icons"), FontSize = 15, Width = 26, VerticalAlignment = VerticalAlignment.Top,
                    Foreground = Ui.Brush(installed ? "Plenty" : "Muted"), Margin = new Thickness(0, 1, 0, 0),
                };
                AutomationProperties.SetName(mark, installed ? "Installé" : "Absent");
                DockPanel.SetDock(mark, Dock.Left);
                row.Children.Add(mark);
                var words = new StackPanel();
                var accounts = Ui.List(item, "accounts").ToList();
                words.Children.Add(Ui.Text(Ui.Str(item, "display") + (installed ? "" : " : absent"), 14, installed ? "Ink" : "Muted", true));
                var detail = installed
                    ? (accounts.Count <= 1 ? "Installé" : "Installé, " + accounts.Count + " comptes : ") + (accounts.Count > 1 ? string.Join(", ", accounts.Select(a => Ui.Str(a, "label")).ToArray()) : "")
                    : Ui.Str(item, "hint");
                var text = Ui.Text(detail, 12, "Muted");
                text.TextWrapping = TextWrapping.Wrap;
                words.Children.Add(text);
                row.Children.Add(words);
                page.Children.Add(row);
            }
        }

        // 2. Ce que l'îlot affiche, et le démarrage de Windows.
        void Choose()
        {
            Title_(page, "Que veux-tu voir dans l'îlot ?", "Décoche ce que tu ne veux pas suivre. Tu pourras tout changer dans Réglages > Comptes.");
            var installed = Found_().Where(i => Ui.Flag(i, "installed") && Included.Contains(Ui.Str(i, "key"))).ToList();
            if (installed.Count == 0)
                page.Children.Add(Ui.Text(shell.Discovered ? "Aucune application suivie n'est installée pour l'instant." : "Recherche en cours…", 13, "Muted"));
            foreach (var item in installed)
                foreach (var account in Ui.List(item, "accounts"))
                {
                    var key = KeyOf(Ui.Str(item, "key"), Ui.Str(account, "name"));
                    if (!shown.ContainsKey(key)) shown[key] = Settings.BarMode(key) != "never";
                    var label = Ui.Str(account, "label") + " (" + Ui.Str(item, "display") + ")";
                    page.Children.Add(SettingsPage.Switch(label, null, shown[key], on => { shown[key] = on; }));
                }
            var line = new Border { Height = 1, Background = Ui.Brush("Edge"), Margin = new Thickness(0, 10, 0, 6) };
            page.Children.Add(line);
            page.Children.Add(SettingsPage.Switch("Lancer Quotax au démarrage de Windows", "Désactivé par défaut. Réglable plus tard dans Réglages > Îlot.", startup, on => startup = on));
        }

        // 3. Les gestes de l'îlot et les raccourcis.
        void Tour()
        {
            Title_(page, "L'îlot en trois gestes", "Il reste en haut de l'écran et se fait discret.");
            Action<string, string> line = (head, text) =>
            {
                var row = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
                row.Children.Add(Ui.Text(head, 13.5, "Ink", true));
                var words = Ui.Text(text, 12.5, "Muted");
                words.TextWrapping = TextWrapping.Wrap;
                row.Children.Add(words);
                page.Children.Add(row);
            };
            line("Survol", "Passe la souris sur un compte : une infobulle donne ses quotas et ses délais. L'îlot peut aussi s'agrandir au survol (Réglages > Îlot).");
            line("Clic", "Un clic ouvre le compte, ou le ramène devant s'il est déjà ouvert. Clic droit : le menu du compte.");
            line("Double-clic", "Un double-clic sur l'îlot l'agrandit ou le réduit.");
            var keys = Ui.Text("Raccourcis, même dans une autre application", 13.5, "Ink", true);
            keys.Margin = new Thickness(0, 12, 0, 4);
            page.Children.Add(keys);
            foreach (var one in Keys.All)
            {
                var combo = Keys.Get(one.Id);
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var code = Ui.Text(combo == "" ? "désactivé" : combo, 12.5, "Ink", true);
                DockPanel.SetDock(code, Dock.Right);
                row.Children.Add(code);
                row.Children.Add(Ui.Text(one.Label, 12.5, "Muted"));
                page.Children.Add(row);
            }
        }

        // Ce qui est choisi ne s'applique qu'ici, à la fin.
        void Finish()
        {
            foreach (var pick in shown) Settings.SetBarMode(pick.Key, pick.Value ? "open" : "never");
            if (startup != Settings.AtStartup) Settings.AtStartup = startup;
            shell.Redraw();
            Close();
        }
    }
}
