// Les raccourcis clavier globaux : enregistrés avec RegisterHotKey (pas de crochet clavier), libérés à la fermeture.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace MultiClaude
{
    class Shortcut
    {
        public string Id, Label, Default;
        public Action Run;
    }

    static class Keys
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

        const int Taken = 1409;  // ERROR_HOT_KEY_ALREADY_REGISTERED
        const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8, NoRepeat = 0x4000;
        static string Store { get { return Settings.Key + @"\Keys"; } }

        public static readonly List<Shortcut> All = new List<Shortcut>();
        static readonly Dictionary<string, string> errors = new Dictionary<string, string>();
        static HwndSource sink;

        public static void Start(Shell shell)
        {
            All.Clear();
            All.Add(new Shortcut { Id = "show", Label = "Afficher ou masquer l'îlot", Default = "Ctrl+Alt+I", Run = () => shell.Bar.Toggle() });
            All.Add(new Shortcut { Id = "expand", Label = "Agrandir ou réduire l'îlot", Default = "Ctrl+Alt+X", Run = () => shell.Bar.Expand() });
            All.Add(new Shortcut { Id = "refresh", Label = "Actualiser les quotas", Default = "Ctrl+Alt+R", Run = () => shell.Engine.Send("do", "refresh") });
            All.Add(new Shortcut { Id = "settings", Label = "Ouvrir les réglages", Default = "Ctrl+Alt+P", Run = () => shell.Configure("Îlot") });
            All.Add(new Shortcut { Id = "next", Label = "Passer à la fenêtre de compte suivante", Default = "Ctrl+Alt+N", Run = () => shell.NextWindow() });
            All.Add(new Shortcut { Id = "focus", Label = "Aller sur l'îlot au clavier", Default = "Ctrl+Alt+J", Run = () => shell.Bar.FocusFirst() });
            All.Add(new Shortcut { Id = "discreet", Label = "Activer ou couper le mode discret", Default = "Ctrl+Alt+D", Run = () => shell.ToggleDiscreet() });
            // Une fenêtre invisible rien que pour recevoir WM_HOTKEY.
            sink = new HwndSource(new HwndSourceParameters("MultiClaudeKeys") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0 });
            sink.AddHook(Hook);
            foreach (var one in All) Apply(one.Id);
            var failed = All.Where(one => errors.ContainsKey(one.Id)).ToList();
            if (failed.Count > 0)
                shell.Say(failed.Count == 1
                    ? "Le raccourci « " + failed[0].Label + " » (" + Get(failed[0].Id) + ") est déjà pris. Change-le dans Réglages > Îlot."
                    : failed.Count + " raccourcis clavier sont déjà pris. Change-les dans Réglages > Îlot.", "error");
        }

        public static void Stop()
        {
            if (sink == null) return;
            for (int k = 0; k < All.Count; k++) UnregisterHotKey(sink.Handle, k + 1);
            sink.Dispose();
            sink = null;
        }

        static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != 0x0312) return IntPtr.Zero;  // WM_HOTKEY
            int at = wParam.ToInt32() - 1;
            handled = true;
            if (at >= 0 && at < All.Count) All[at].Run();
            return IntPtr.Zero;
        }

        // « Ctrl+Alt+I », ou « » si désactivé. Absent : le raccourci par défaut.
        public static string Get(string id)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Store))
            {
                var value = key == null ? null : key.GetValue(id) as string;
                return value ?? All.First(one => one.Id == id).Default;
            }
        }

        public static string Error(string id) { string text; return errors.TryGetValue(id, out text) ? text : ""; }

        // Enregistre le nouveau raccourci (« » pour le désactiver). Rend le message d'erreur, ou « » si tout va bien.
        public static string Set(string id, string combo)
        {
            if (combo != "")
            {
                var other = All.FirstOrDefault(one => one.Id != id && string.Equals(Get(one.Id), combo, StringComparison.OrdinalIgnoreCase));
                if (other != null) return combo + " sert déjà à « " + other.Label + " ».";
            }
            var before = Get(id);
            Save(id, combo);
            var problem = Apply(id);
            if (problem != "") { Save(id, before); Apply(id); }  // on garde l'ancien : rien n'est écrasé
            return problem;
        }

        static void Save(string id, string combo)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Store)) key.SetValue(id, combo);
        }

        static string Apply(string id)
        {
            if (sink == null) return "";
            int number = All.FindIndex(one => one.Id == id) + 1;
            UnregisterHotKey(sink.Handle, number);
            errors.Remove(id);
            uint mods, vk;
            var combo = Get(id);
            if (!Parse(combo, out mods, out vk)) return "";  // désactivé
            if (RegisterHotKey(sink.Handle, number, mods | NoRepeat, vk)) return "";
            var text = Marshal.GetLastWin32Error() == Taken
                ? combo + " est déjà pris par une autre application. Choisis une autre combinaison."
                : combo + " n'a pas pu être enregistré : " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
            errors[id] = text;
            return text;
        }

        public static bool Parse(string combo, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrEmpty(combo)) return false;
            foreach (var part in combo.Split('+'))
            {
                if (part == "Ctrl") mods |= Ctrl;
                else if (part == "Alt") mods |= Alt;
                else if (part == "Maj") mods |= Shift;
                else if (part == "Win") mods |= Win;
                else
                {
                    Key key;
                    if (!Enum.TryParse(part, out key)) return false;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                }
            }
            return vk != 0 && mods != 0;
        }

        // Le texte d'une combinaison tapée, ou « » si ce n'en est pas une (il faut au moins Ctrl, Alt ou Win).
        public static string Describe(ModifierKeys mods, Key key)
        {
            if (key == Key.System) key = Key.None;
            if (key == Key.None || key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return "";
            if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return "";
            var parts = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((mods & ModifierKeys.Shift) != 0) parts.Add("Maj");
            if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
            parts.Add(key.ToString());
            return string.Join("+", parts.ToArray());
        }
    }
}
