// L'icône de Quotax dans la zone de notification : clic pour montrer ou masquer l'îlot,
// clic droit pour ouvrir un compte, régler, actualiser ou quitter. Aussi le support des notifications Windows.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace MultiClaude
{
    static class Tray
    {
        static NotifyIcon icon;
        static Shell shell;
        static Action click;
        static string summary = "";

        public static void Start(Shell owner)
        {
            shell = owner;
            icon = new NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Program.Exe), Text = "Quotax", Visible = true };
            icon.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) shell.Bar.Toggle();
                else if (e.Button == MouseButtons.Right) Menu();
            };
            icon.BalloonTipClicked += (s, e) => { var act = click; click = null; if (act != null) act(); };
        }

        // L'infobulle : le nombre de comptes ouverts et le quota le plus bas. Jamais de nom de compte.
        public static void Update()
        {
            if (icon == null) return;
            var accounts = shell.Accounts().ToList();
            var left = accounts.SelectMany(a => Ui.List(a, "limits").Where(l => Ui.Flag(l, "main"))).Select(l => Ui.Int(l, "left")).ToList();
            var text = "Quotax";
            if (accounts.Count > 0)
            {
                int open = accounts.Count(a => Ui.Flag(a, "running"));
                text += " · " + open + "/" + accounts.Count + " ouverts";
                if (left.Count > 0) text += " · min " + left.Min() + " %";
            }
            if (text == summary) return;
            summary = text;
            icon.Text = text.Length > 63 ? text.Substring(0, 63) : text;  // Windows coupe à 63 caractères
        }

        public static void Notify(string text, Action open)
        {
            if (icon == null) return;
            click = open;
            icon.ShowBalloonTip(8000, "Quotax", text, ToolTipIcon.None);
        }

        static void Menu()
        {
            var menu = new ContextMenuStrip();
            foreach (var account in shell.Accounts())
            {
                var key = Shell.KeyOf(account);
                var app = Ui.Str(account, "app");
                var verb = Ui.Flag(account, "running") ? "Afficher " : Ui.Flag(account, "signed_out") ? "Connecter " : "Ouvrir ";
                var suffix = app == "antigravity" ? "" : app == "codex" ? " (Codex)" : " (Claude)";
                menu.Items.Add(verb + Ui.Str(account, "label").Replace("&", "&&") + suffix, null, (s, e) => shell.Show(key));
            }
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(!shell.Bar.Hidden ? "Masquer l'îlot" : "Montrer l'îlot", null, (s, e) => shell.Bar.Toggle());
            menu.Items.Add(new ToolStripMenuItem("Mode discret", null, (s, e) => shell.ToggleDiscreet()) { Checked = Settings.Discreet });
            menu.Items.Add("Actualiser", null, (s, e) => shell.Engine.Send("do", "refresh"));
            menu.Items.Add("Réglages…", null, (s, e) => shell.Configure("Apparence"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quitter", null, (s, e) => shell.Quit());
            menu.Closed += (s, e) => menu.Dispose();
            // Avec la souris, le menu s'ouvre au curseur ; une barre d'état sans îlot visible reste utilisable.
            menu.Show(Control.MousePosition);
        }

        // Retirée avant de quitter : pas d'icône fantôme dans la zone de notification.
        public static void Hide()
        {
            if (icon == null) return;
            icon.Visible = false;
            icon.Dispose();
            icon = null;
        }
    }
}
