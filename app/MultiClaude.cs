// Quotax.exe : un îlot en haut de l'écran (Island.cs) avec le quota de chaque compte,
// et de petits menus (Menus.cs) pour ouvrir, fermer et connecter les comptes.
// L'interface ne fait qu'afficher : backend.py lit les quotas et agit sur les applications.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MultiClaude
{
    // ------------------------------------------------------------------ Mouvement
    // Ressort amorti : part en douceur, dépasse sa cible, y revient en oscillant.
    class Spring : IEasingFunction
    {
        readonly double damping, speed;
        // over : dépassement (0,15 = 15 %) ; turns : oscillations pendant la durée.
        public Spring(double over, double turns) { speed = 2 * Math.PI * turns; damping = -2 * turns * Math.Log(over); }
        public double Ease(double t)
        {
            return t >= 1 ? 1 : 1 - Math.Exp(-damping * t) * (Math.Cos(speed * t) + damping / speed * Math.Sin(speed * t));
        }
    }

    // Un seul système pour toute l'application : trois durées, deux courbes, un décalage, et deux ressorts
    // réglables par l'utilisateur.
    static class Motion
    {
        public const int Quick = 120, Base = 220, Slow = 420, Stagger = 30;
        public static readonly IEasingFunction Out = new QuinticEase { EasingMode = EasingMode.EaseOut };
        public static readonly IEasingFunction Soft = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // Réglage Windows « Effets d'animation » : coupé, tout s'affiche dans son état final.
        public static bool Reduced { get { return level == 0 || !SystemParameters.ClientAreaAnimation || Saver.On; } }  // le mode économie coupe aussi les animations

        // --- Réglages : aucune, douces, élastiques, gélatine ; et la vitesse.
        public static readonly string[] Levels = { "Aucune", "Douces", "Élastiques", "Gélatine" }, Speeds = { "Lentes", "Normales", "Rapides" };
        static int level = 2;
        static double pace = 1;
        public static IEasingFunction Bounce = Out, Stretch = Out;  // franc pour la hauteur et les icônes, retenu pour la largeur
        public static int Long = Slow;              // durée d'un ressort
        public static double Wave = 1, Ripple = 4;  // ampleur des ondulations continues, et de la vague d'un clic

        public static void Load()
        {
            level = Math.Max(0, Math.Min(3, Settings.Motion));
            pace = new[] { 1.5, 1, 0.65 }[Math.Max(0, Math.Min(2, Settings.Speed))];
            Bounce = level < 2 ? Out : new Spring(level == 2 ? 0.17 : 0.34, level == 2 ? 1.8 : 2.7);
            Stretch = level < 2 ? Out : new Spring(level == 2 ? 0.06 : 0.13, level == 2 ? 1.5 : 2);
            Long = level < 2 ? 340 : level == 2 ? 780 : 1150;
            Wave = level < 2 ? 0.8 : level == 2 ? 1.1 : 1.5;
            Ripple = level < 2 ? 1.5 : level == 2 ? 4 : 7;
        }

        public static TimeSpan Span(double ms) { return TimeSpan.FromMilliseconds(Reduced ? 0 : ms * pace); }

        // Sans « From », l'animation part de la valeur affichée : elle peut être interrompue ou inversée.
        public static AnimationTimeline To(double value, int ms, IEasingFunction ease = null, int delay = 0)
        {
            var animation = new DoubleAnimation(value, Span(ms));
            animation.EasingFunction = ease ?? Out;
            animation.BeginTime = Span(delay);
            return animation;
        }

        public static void Run(Animatable target, DependencyProperty property, double value, int ms,
                               IEasingFunction ease = null, int delay = 0, EventHandler done = null)
        {
            var animation = To(value, ms, ease, delay);
            if (done != null) animation.Completed += done;
            target.BeginAnimation(property, animation);
        }

        public static void Run(UIElement target, DependencyProperty property, double value, int ms,
                               IEasingFunction ease = null, int delay = 0, EventHandler done = null)
        {
            var animation = To(value, ms, ease, delay);
            if (done != null) animation.Completed += done;
            target.BeginAnimation(property, animation);
        }
    }

    // Mode économie : sur batterie ou en économie d'énergie de Windows (Auto), toujours, ou jamais.
    // Windows prévient des changements de source (PowerModeChanged) ; l'économie d'énergie n'a pas d'événement,
    // une lecture par minute suffit. Le moteur Python reçoit le résultat et espace ses relevés.
    static class Saver
    {
        public static readonly string[] Modes = { "Auto", "Toujours", "Jamais" };
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte Line, Battery, Percent, Saving; public int Left, Full; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus status);

        public static bool On;
        public static string Reason = "";
        public static event Action Changed;
        static Dispatcher dispatcher;

        public static void Start()
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            Update();
            SystemEvents.PowerModeChanged += (s, e) => dispatcher.BeginInvoke(new Action(Update));
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Background, (s, e) => Update(), dispatcher);
            timer.Start();
        }

        public static void Update()
        {
            PowerStatus power;
            bool known = GetSystemPowerStatus(out power);
            string cause = !known ? "" : power.Saving == 1 ? "économie d'énergie de Windows" : power.Line == 0 ? "PC sur batterie" : "";
            int mode = Settings.Saver;
            bool now = mode == 1 || (mode == 0 && cause != "");
            string why = mode == 1 ? "choisi par toi" : cause;
            Reason = now ? why : "";
            if (now == On) return;
            On = now;
            if (Changed != null) Changed();
        }
    }

    // ------------------------------------------------------------------ Outils
    static class Ui
    {
        public static ResourceDictionary Theme;
        public static Brush Brush(string key) { return (Brush)Theme[key]; }
        public static Style Style(string key) { return (Style)Theme[key]; }
        public static FontFamily Font(string key) { return (FontFamily)Theme[key]; }

        // Couleur d'identité d'un compte (hex envoyé par le moteur) ; null si aucune.
        public static Brush Tint(Dictionary<string, object> account)
        {
            var hex = Str(account, "tint");
            if (hex == "") return null;
            var brush = (Brush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }

        // Une petite barre de la couleur du compte, à poser au bord d'une carte.
        public static Border Stripe(Dictionary<string, object> account, double height, Thickness margin)
        {
            var tint = Tint(account);
            return new Border { Width = 3, Height = height, CornerRadius = new CornerRadius(1.5), Background = tint ?? Brushes.Transparent, Margin = margin,
                                VerticalAlignment = VerticalAlignment.Center, Visibility = tint == null ? Visibility.Collapsed : Visibility.Visible };
        }

        public static string Accent(string app) { return app == "codex" ? "Codex" : app == "antigravity" ? "Antigravity" : app == "opencode" ? "OpenCode" : app == "terminal" ? "Terminal" : "Claude"; }

        // Après le nom du compte : seules les applications à plusieurs comptes précisent laquelle.
        public static string Suffix(string app) { return app == "codex" ? " (Codex)" : app == "claude" ? " (Claude)" : ""; }

        // Ce que fait le compte, en deux mots : « travaille », « attend ta réponse », « au repos ».
        public static string Doing(Dictionary<string, object> account)
        {
            if (Int(account, "waiting") > 0) return "attend ta réponse";
            int busy = Int(account, "busy");
            if (busy > 0) return busy == 1 ? "travaille" : "travaille ×" + busy;
            return Int(account, "idle") > 0 ? "au repos" : "";
        }

        public static Brush Level(int left)
        {
            // Vert, puis jaune sous 20 %, orange sous 10 %, rouge sous 5 %, rouge foncé sous 2 %.
            return Brush(left < 2 ? "Dead" : left < 5 ? "Empty" : left < 10 ? "Warn" : left < 20 ? "Low" : "Plenty");
        }

        public static TextBlock Text(string text, double size, string brush = "Ink", bool strong = false)
        {
            var block = new TextBlock
            {
                Text = text, FontSize = size, Foreground = Brush(brush), FontFamily = Font("Text"),
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            return block;
        }

        public static Button Button(string text, string style, RoutedEventHandler click, string name = null)
        {
            var button = new Button { Content = text, Style = Style(style) };
            System.Windows.Automation.AutomationProperties.SetName(button, name ?? text);
            button.Click += click;
            return button;
        }

        // Une limite à 0 % rend les autres inutiles jusqu'à sa remise à zéro : renvoie ce délai, sinon null.
        public static string Exhausted(IEnumerable<Dictionary<string, object>> limits)
        {
            // Plusieurs quotas indépendants (Antigravity) : épuisé seulement si tous le sont.
            string first = null;
            foreach (var family in limits.Where(l => Flag(l, "main")).GroupBy(l => Str(l, "group")))
            {
                var empty = family.LastOrDefault(l => Int(l, "left") <= 0);
                if (empty == null) return null;
                first = first ?? Str(empty, "reset");
            }
            return first;
        }

        // « Gemini 5 h » quand l'application a plusieurs quotas, « 5 h » sinon.
        public static string Title(Dictionary<string, object> limit)
        {
            var family = Str(limit, "group");
            return (family == "" ? "" : family + " ") + Pretty(Str(limit, "label"));
        }

        // « à ce rythme, vide vers 16 h 40 », d'après l'historique ; vide quand l'estimation ne serait pas fiable.
        public static string Pace(Dictionary<string, object> limit)
        {
            object value;
            var pace = limit != null && limit.TryGetValue("pace", out value) ? Map(value) : null;
            if (pace == null) return "";
            if (Flag(pace, "lasts")) return "à ce rythme, tient jusqu'à la remise à zéro";
            double at = Convert.ToDouble(pace["empty_at"]), early = Convert.ToDouble(pace["early"]), late = Convert.ToDouble(pace["late"]);
            var text = "à ce rythme, vide vers " + When(at);
            return late - early >= 20 * 60 ? text + " (entre " + When(early) + " et " + When(late) + ")" : text;
        }

        // Une heure arrondie aux 10 minutes : « 16 h 40 », « demain 9 h 10 », « lun. 9 h 10 ».
        public static string When(double time)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds((long)(Math.Round(time / 600) * 600)).LocalDateTime;
            var days = (at.Date - DateTime.Today).Days;
            var hour = at.ToString("H' h 'mm");
            return days == 0 ? hour : days == 1 ? "demain " + hour : at.ToString("ddd ", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + hour;
        }

        public static string Pretty(string label)
        {
            if (label.Length > 1 && char.IsDigit(label[0]) && (label.EndsWith("h") || label.EndsWith("j")))
                return label.Substring(0, label.Length - 1) + " " + label.Substring(label.Length - 1);
            return label;
        }

        public static Dictionary<string, object> Map(object value) { return value as Dictionary<string, object>; }
        public static string Str(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && value != null ? value.ToString() : "";
        }
        public static bool Flag(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && value is bool && (bool)value;
        }
        public static int Int(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && value != null ? Convert.ToInt32(value) : 0;
        }
        public static IEnumerable<Dictionary<string, object>> List(Dictionary<string, object> map, string key)
        {
            object value;
            if (map == null || !map.TryGetValue(key, out value) || !(value is IEnumerable)) yield break;
            foreach (var item in (IEnumerable)value)
                if (item is Dictionary<string, object>) yield return (Dictionary<string, object>)item;
        }
    }

    // ------------------------------------------------------------------ Moteur Python
    class Engine
    {
        readonly Action<Dictionary<string, object>> receive;
        readonly string script;
        Process process;
        bool stopping;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public Engine(string script, Action<Dictionary<string, object>> receive)
        {
            this.script = script;
            this.receive = receive;
        }

        public void Start()
        {
            var python = FindPython();
            if (python == null)
            {
                var answer = MessageBox.Show("Quotax a besoin de Python 3.9 ou plus récent, introuvable sur ce PC.\n\nOuvrir la page de téléchargement de Python ? Relance ensuite Quotax.",
                    "Quotax", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (answer == MessageBoxResult.Yes) Process.Start("https://www.python.org/downloads/windows/");
                Application.Current.Shutdown();
                return;
            }
            var info = new ProcessStartInfo(python, "-X utf8 \"" + script + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, StandardOutputEncoding = new UTF8Encoding(false),
                WorkingDirectory = Path.GetDirectoryName(script),
            };
            process = Process.Start(info);
            var dispatcher = Dispatcher.CurrentDispatcher;
            var running = process;
            var started = DateTime.UtcNow;
            long seen = started.Ticks;  // dernière ligne reçue ; le moteur en envoie au moins une toutes les 5 s
            bool anything = false, hung = false;
            var watchdog = new System.Threading.Timer(state =>
            {
                var silence = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref seen));
                // Le premier relevé peut prendre du temps : plus de patience tant que rien n'est arrivé.
                if (stopping || silence < TimeSpan.FromSeconds(anything ? 30 : 60)) return;
                hung = true;
                KillTree(running);
            }, null, 5000, 5000);
            new Thread(() =>
            {
                string line;
                while ((line = running.StandardOutput.ReadLine()) != null)
                {
                    Interlocked.Exchange(ref seen, DateTime.UtcNow.Ticks);
                    anything = true;
                    Dictionary<string, object> state;
                    try { state = json.DeserializeObject(line) as Dictionary<string, object>; }
                    catch (ArgumentException) { continue; }
                    if (state != null && !state.ContainsKey("beat")) dispatcher.BeginInvoke(receive, state);
                }
                watchdog.Dispose();
                if (stopping) return;
                // Le moteur s'est arrêté ou a été tué faute de réponse : le relancer, de plus en plus lentement.
                failures = DateTime.UtcNow - started > TimeSpan.FromMinutes(2) ? 1 : failures + 1;
                var wait = Math.Min(60, 4 * (1 << Math.Min(failures - 1, 4)));
                var notice = new Dictionary<string, object>();
                if (failures > MaxRestarts) { gaveUp = true; notice["engine_failed"] = true; }
                else { notice[hung ? "engine_hung" : "engine_down"] = wait; }
                dispatcher.BeginInvoke(new Action(() => receive(notice)));
                if (gaveUp) return;
                Thread.Sleep(wait * 1000);
                if (!stopping) dispatcher.BeginInvoke(new Action(Start));
            }) { IsBackground = true }.Start();
        }

        const int MaxRestarts = 5;
        int failures;
        bool gaveUp;

        public bool Failed { get { return gaveUp; } }

        // Après l'abandon : repartir de zéro à la demande de l'utilisateur.
        public void Restart()
        {
            if (!gaveUp) return;
            gaveUp = false;
            failures = 0;
            Start();
        }

        // Tue aussi les programmes que le moteur a lancés, pour ne laisser aucun processus orphelin.
        static void KillTree(Process target)
        {
            try
            {
                var kill = Process.Start(new ProcessStartInfo("taskkill", "/PID " + target.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true });
                if (kill != null && kill.WaitForExit(5000)) return;
            }
            catch (System.ComponentModel.Win32Exception) { }
            try { target.Kill(); }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is System.ComponentModel.Win32Exception)) throw;
            }
        }

        static string FindPython()
        {
            // Le ZIP de release embarque le sien : il passe avant tout Python installé sur le PC.
            var bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"python\python.exe");
            if (File.Exists(bundled)) return bundled;
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    var candidate = Path.Combine(folder.Trim(), "python.exe");
                    if (File.Exists(candidate) && !candidate.Contains("WindowsApps")) return candidate;
                }
                catch (ArgumentException) { }
            }
            // L'installateur de Python ne l'ajoute pas au PATH par défaut, mais le déclare toujours dans le registre.
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var core = root.OpenSubKey(@"Software\Python\PythonCore"))
                    {
                        if (core == null) continue;
                        foreach (var name in core.GetSubKeyNames().OrderByDescending(Rank).Where(n => Rank(n) >= new Version(3, 9)))
                            using (var install = core.OpenSubKey(name + @"\InstallPath"))
                            {
                                var path = install == null ? null : install.GetValue("") as string;
                                if (string.IsNullOrEmpty(path)) continue;
                                path = Path.Combine(path, "python.exe");
                                if (File.Exists(path)) return path;
                            }
                    }
            return null;
        }

        // « 3.12 » ou « 3.12-32 » ; autre chose passe en dernier.
        static Version Rank(string name)
        {
            Version version;
            return Version.TryParse(name.Split('-')[0], out version) ? version : new Version(0, 0);
        }

        public void Send(params object[] pairs)
        {
            var order = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) order[(string)pairs[i]] = pairs[i + 1];
            try
            {
                process.StandardInput.WriteLine(json.Serialize(order));
                process.StandardInput.Flush();
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is InvalidOperationException)) throw;
            }
        }

        public void Stop()
        {
            stopping = true;
            try { process.StandardInput.Close(); if (!process.WaitForExit(1500)) KillTree(process); }
            catch (Exception error)
            {
                if (!(error is IOException || error is InvalidOperationException || error is System.ComponentModel.Win32Exception)) throw;
            }
        }
    }

    // ------------------------------------------------------------------ Windows
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);

        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA
        {
            public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge;
            public RECT rc; public IntPtr lParam;
        }

        public const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
        public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2, ABE_TOP = 1;

        [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int message, ref APPBARDATA data);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

        public static readonly IntPtr Topmost = new IntPtr(-1), NotTopmost = new IntPtr(-2);
        public const int NoActivate = 0x10, NoMove = 0x2, NoSize = 0x1, NoZOrder = 0x4;

        delegate bool Each(IntPtr hWnd, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr data);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, int relation);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, int which);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int size);

        // Passe au premier plan la fenêtre la plus récente de ces processus ; faux s'il n'y en a pas de visible.
        public static bool BringForward(ICollection<int> pids)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((window, data) =>
            {
                int pid;
                GetWindowThreadProcessId(window, out pid);
                if (!pids.Contains(pid) || !IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero || GetWindowTextLength(window) == 0) return true;
                found = window;
                return false;
            }, IntPtr.Zero);
            if (found == IntPtr.Zero) return false;
            if (IsIconic(found)) ShowWindow(found, 9);
            return SetForegroundWindow(found);
        }

        // Les fenêtres principales (visibles, sans parent, avec un titre) de ces processus : celles qui ont un bouton de barre des tâches.
        public static List<IntPtr> WindowsOf(ICollection<int> pids)
        {
            var found = new List<IntPtr>();
            EnumWindows((window, data) =>
            {
                int pid;
                GetWindowThreadProcessId(window, out pid);
                if (pids.Contains(pid) && IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero && GetWindowTextLength(window) > 0) found.Add(window);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static bool PointerOnTaskbar()
        {
            POINT point;
            GetCursorPos(out point);
            var name = new StringBuilder(64);
            GetClassName(GetAncestor(WindowFromPoint(point), 2), name, name.Capacity);
            return name.ToString() == "Shell_TrayWnd" || name.ToString() == "Shell_SecondaryTrayWnd";
        }
    }

    static class Settings
    {
        const string RealKey = @"Software\Quotax";
        // Un autre dossier du registre pour les essais (--settings-key) et les tests automatiques (QUOTAX_REGKEY) :
        // l'installation réelle n'est pas touchée.
        static readonly string DefaultKey = Environment.GetEnvironmentVariable("QUOTAX_REGKEY") ?? RealKey;
        public static string Key = DefaultKey;
        public static bool Isolated { get { return Key != RealKey; } }
        const string OldKey = @"Software\MultiClaude";  // avant le changement de nom
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // Multi-Claude s'appelle maintenant Quotax : reprendre ses réglages (l'ancienne clé est gardée),
        // son lancement au démarrage et son entrée du menu Démarrer. Ne fait rien la deuxième fois.
        public static void Migrate()
        {
            try
            {
                using (var now = Registry.CurrentUser.OpenSubKey(Key))
                using (var old = Registry.CurrentUser.OpenSubKey(OldKey))
                    if (now == null && old != null)
                        using (var target = Registry.CurrentUser.CreateSubKey(Key)) Copy(old, target);
                using (var run = Registry.CurrentUser.OpenSubKey(Run, true))
                    if (run != null && run.GetValue("MultiClaude") != null)
                    {
                        run.DeleteValue("MultiClaude", false);
                        run.SetValue("Quotax", "\"" + Program.Exe + "\"");
                    }
                var oldLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Multi-Claude.lnk");
                if (File.Exists(oldLink)) File.Delete(oldLink);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException)) throw;
            }
        }

        static void Copy(RegistryKey from, RegistryKey to)
        {
            foreach (var name in from.GetValueNames()) to.SetValue(name, from.GetValue(name), from.GetValueKind(name));
            foreach (var child in from.GetSubKeyNames())
                using (var source = from.OpenSubKey(child))
                using (var target = to.CreateSubKey(child)) Copy(source, target);
        }

        static int Read(string name, int missing)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
            {
                var value = key == null ? null : key.GetValue(name);
                return value is int ? (int)value : missing;
            }
        }

        static void Write(string name, int value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue(name, value);
        }

        public static bool Reserve { get { return Read("Overlay", 1) == 0; } set { Write("Overlay", value ? 0 : 1); } }
        // Quand l'îlot s'agrandit : jamais (par défaut, sauf depuis le menu), au clic, au survol, toujours.
        static readonly string[] grows = { "never", "click", "hover", "always" };
        public static string Grow
        {
            get { int at = Read("Expand", 0); return at >= 0 && at < grows.Length ? grows[at] : grows[0]; }
            set { Write("Expand", Array.IndexOf(grows, value)); }
        }

        public static string Style
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key == null ? "" : key.GetValue("Style") as string ?? ""; }
            set { using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue("Style", value); }
        }

        public static int Glass { get { return Read("Glass", 1); } set { Write("Glass", value); } }  // rang dans Depth.All

        public static int Motion { get { return Read("Motion", 2); } set { Write("Motion", value); } }  // rang dans Motion.Levels
        public static int Saver { get { return Read("Saver", 0); } set { Write("Saver", value); } }  // rang dans Saver.Modes
        public static int Speed { get { return Read("Speed", 1); } set { Write("Speed", value); } }

        public static string Announced  // dernière version annoncée : une seule fois par version
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key == null ? "" : key.GetValue("Announced") as string ?? ""; }
            set { using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue("Announced", value); }
        }

        // Pastille de barre des tâches d'un compte : « off » (par défaut), « dot » (couleur), « initial ».
        public static string Badge(string account)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key + @"\Badge"))
            {
                var value = key == null ? null : key.GetValue(account) as string;
                return value == "dot" || value == "initial" ? value : "off";
            }
        }

        public static void SetBadge(string account, string mode)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key + @"\Badge"))
            {
                if (mode == "off") key.DeleteValue(account, false);
                else key.SetValue(account, mode);
            }
        }

        public static bool Tones { get { return Read("Tones", 1) != 0; } set { Write("Tones", value ? 1 : 0); } }  // couleur d'état des comptes
        public static bool Sessions { get { return Read("Sessions", 1) != 0; } set { Write("Sessions", value ? 1 : 0); } }
        public static bool AutoExpand { get { return Read("AutoExpand", 1) != 0; } set { Write("AutoExpand", value ? 1 : 0); } }  // le détail s'ouvre seul sur un événement important
        // Mode discret : noms de comptes remplacés par « Compte 1 », « Compte 2 »… (les quotas et les icônes restent).
        public static bool Discreet { get { return Read("Discreet", 0) != 0; } set { Write("Discreet", value ? 1 : 0); } }
        public static bool DiscreetAuto { get { return Read("DiscreetAuto", 0) != 0; } set { Write("DiscreetAuto", value ? 1 : 0); } }  // aussi en mode présentation de Windows
        public static bool HideFullscreen { get { return Read("HideFullscreen", 1) != 0; } set { Write("HideFullscreen", value ? 1 : 0); } }

        // L'écran qui porte l'îlot : « main » (principal), « mouse » (celui du pointeur) ou « window » (celui de la fenêtre active).
        public static string Screen
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key == null ? "main" : key.GetValue("Screen") as string ?? "main"; }
            set { using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue("Screen", value); }
        }

        // Les programmes qui masquent l'îlot dès qu'ils sont devant (noms séparés par « ; », sans .exe).
        public static string HideApps
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key == null ? "" : key.GetValue("HideApps") as string ?? ""; }
            set { using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue("HideApps", value); }
        }

        // Milieu de l'îlot, en part de la largeur d'écran.
        static double center = -1;
        public static double Center { get { return center >= 0 ? center : center = Read("Center", 500) / 1000.0; } set { center = value; } }
        public static void Reload() { center = -1; }
        public static void SaveCenter() { Write("Center", (int)Math.Round(Center * 1000)); }

        // Présence d'un compte dans l'îlot : « open » (si sa fenêtre est ouverte, par défaut), « always », « never ».
        public static string BarMode(string account)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key + @"\Bar"))
            {
                var value = key == null ? null : key.GetValue(account) as string;
                return value == "always" || value == "never" ? value : "open";
            }
        }

        public static void SetBarMode(string account, string mode)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key + @"\Bar"))
            {
                if (mode == "open") key.DeleteValue(account, false);
                else key.SetValue(account, mode);
            }
        }

        static string RunName { get { return Isolated ? "QuotaxEssai" : "Quotax"; } }

        // Premier lancement : aucun réglage, ni de Quotax ni de Multi-Claude, et pas de lancement au démarrage.
        // À lire avant Migrate, qui recopie les réglages de l'ancien nom.
        public static bool IsFirstRun()
        {
            try
            {
                using (var now = Registry.CurrentUser.OpenSubKey(Key))
                {
                    if (now != null) return false;
                    if (Isolated) return true;
                }
                using (var old = Registry.CurrentUser.OpenSubKey(OldKey)) if (old != null) return false;
                using (var run = Registry.CurrentUser.OpenSubKey(Run))
                    return run == null || (run.GetValue("Quotax") == null && run.GetValue("MultiClaude") == null);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException)) throw;
                return false;  // en cas de doute, ne pas déranger
            }
        }

        public static bool Welcomed { get { return Read("Welcomed", 0) != 0; } set { Write("Welcomed", value ? 1 : 0); } }

        public static bool AtStartup
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(Run)) return key != null && key.GetValue(RunName) != null; }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Run))
                {
                    if (value) key.SetValue(RunName, "\"" + Program.Exe + "\"");
                    else key.DeleteValue(RunName, false);
                }
            }
        }

        // Une entrée dans le menu Démarrer : l'application se retrouve par la recherche Windows et s'épingle.
        public static void StartMenuEntry()
        {
            try
            {
                var folder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                var path = Path.Combine(folder, "Quotax.lnk");
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link = shell.CreateShortcut(path);
                if (File.Exists(path) && string.Equals((string)link.TargetPath, Program.Exe, StringComparison.OrdinalIgnoreCase)) return;
                link.TargetPath = Program.Exe;
                link.WorkingDirectory = Path.GetDirectoryName(Program.Exe);
                link.Description = "Quotas et sessions Claude et Codex";
                link.Save();
            }
            catch (Exception error)
            {
                if (!(error is COMException || error is IOException || error is UnauthorizedAccessException)) throw;
            }
        }
    }

    // ------------------------------------------------------------------ Mode discret
    // Remplace les noms de comptes par des noms neutres dans une copie de l'état : le moteur et le registre gardent les vrais.
    static class Shield
    {
        static readonly string[] generic = { "", "Claude", "Codex", "Antigravity", "Principal" };

        public static Dictionary<string, object> Mask(Dictionary<string, object> state, bool on)
        {
            if (!on || state == null) return state;
            var swaps = new List<KeyValuePair<string, string>>();
            var copy = new Dictionary<string, object>(state);
            var apps = new List<object>();
            int number = 0;
            foreach (var app in Ui.List(state, "apps"))
            {
                var appCopy = new Dictionary<string, object>(app);
                var accounts = new List<object>();
                foreach (var account in Ui.List(app, "accounts"))
                {
                    var one = new Dictionary<string, object>(account);
                    if (Ui.Str(account, "app") != "antigravity")
                    {
                        var neutral = "Compte " + (++number);
                        foreach (var field in new[] { "label", "short", "original", "name" })
                        {
                            var real = Ui.Str(account, field);
                            if (Array.IndexOf(generic, real) < 0 && !swaps.Any(s => s.Key == real)) swaps.Add(new KeyValuePair<string, string>(real, neutral));
                        }
                        one["label"] = one["short"] = one["original"] = neutral;
                    }
                    accounts.Add(one);
                }
                appCopy["accounts"] = accounts;
                apps.Add(appCopy);
            }
            copy["apps"] = apps;
            swaps = swaps.OrderByDescending(s => s.Key.Length).ToList();
            if (state.ContainsKey("status") && Ui.Map(state["status"]) != null) copy["status"] = Say(Ui.Map(state["status"]), swaps);
            if (state.ContainsKey("question") && Ui.Map(state["question"]) != null) copy["question"] = Say(Ui.Map(state["question"]), swaps);
            var alerts = Ui.Map(state.ContainsKey("alerts") ? state["alerts"] : null);
            if (alerts != null)
            {
                var alertsCopy = new Dictionary<string, object>(alerts);
                alertsCopy["events"] = Ui.List(alerts, "events").Select(e => (object)Say(e, swaps)).ToList();
                copy["alerts"] = alertsCopy;
            }
            return copy;
        }

        static Dictionary<string, object> Say(Dictionary<string, object> line, List<KeyValuePair<string, string>> swaps)
        {
            var one = new Dictionary<string, object>(line);
            var text = Ui.Str(line, "text");
            foreach (var swap in swaps) text = text.Replace(swap.Key, swap.Value);
            one["text"] = text;
            return one;
        }
    }

    // ------------------------------------------------------------------ Application
    class Shell
    {
        public Engine Engine;
        public Island Bar;
        public Menus Menus;
        string asked = "";
        int said = -1;
        Box box, question;
        Toast toast;
        SettingsPage page;
        Notice notice;
        int rung, restoredSeen = -1;
        readonly List<Dictionary<string, object>> held = new List<Dictionary<string, object>>();
        Dictionary<string, object> last, raw;
        bool presenting;

        // Discret : demandé par l'utilisateur, ou automatiquement pendant le mode présentation de Windows.
        public bool Discreet { get { return Settings.Discreet || (Settings.DiscreetAuto && presenting); } }

        public static string KeyOf(Dictionary<string, object> account)
        {
            return Ui.Str(account, "app") + "|" + Ui.Str(account, "name");
        }

        public void Start(string backend)
        {
            Menus = new Menus(this);
            Saver.Changed += Economise;
            Bar = new Island(this);
            Engine = new Engine(backend, Receive);
            Bar.Show();
            Tray.Start(this);
            Engine.Start();
            Keys.Start(this);
        }

        WelcomeWindow welcome;
        public Dictionary<string, object> Discovery
        {
            get
            {
                var map = new Dictionary<string, object>();
                if (last != null && last.ContainsKey("discovery") && last["discovery"] is IEnumerable && !(last["discovery"] is string)) map["items"] = last["discovery"];
                return map;
            }
        }
        public bool Discovered { get { return last != null && last.ContainsKey("discovery") && last["discovery"] != null; } }

        // L'assistant de bienvenue : une seule fenêtre ; la recherche part tout de suite.
        public void Welcome()
        {
            if (welcome != null) { welcome.Activate(); return; }
            Engine.Send("do", "discover");
            welcome = new WelcomeWindow(this);
            welcome.Show();
        }
        public void WelcomeClosed(WelcomeWindow closed) { if (welcome == closed) welcome = null; }

        public bool Fresh;  // première ouverture après une mise à jour
        public Dictionary<string, object> Update { get { return last != null && last.ContainsKey("update") ? Ui.Map(last["update"]) : null; } }
        public Dictionary<string, object> Diagnostic { get { return last != null && last.ContainsKey("diagnostic") ? Ui.Map(last["diagnostic"]) : null; } }
        public bool Diagnosing { get { return Ui.Flag(last, "diagnosing"); } }
        public string HistoryFile { get { return Ui.Str(last, "history"); } }
        public bool OfferRelaunch { get { return last == null || Ui.Flag(last, "offer_relaunch"); } }
        public bool CloseHidden { get { return last == null || Ui.Flag(last, "close_hidden"); } }
        public string Version { get { return Ui.Str(last, "version"); } }
        public bool EngineFailed { get { return Engine != null && Engine.Failed; } }
        public bool Interrupted { get { return Ui.Flag(last, "interrupted"); } }
        public IEnumerable<Dictionary<string, object>> Accounts() { return Ui.List(last, "apps").SelectMany(app => Ui.List(app, "accounts")); }
        public Dictionary<string, object> Find(string key) { return Accounts().FirstOrDefault(a => KeyOf(a) == key); }

        // Moteur arrêté : les derniers quotas connus ne sont plus à jour. On les date (même champ « stale » que le moteur) au lieu de les montrer comme vivants.
        void Date()
        {
            if (last == null) return;
            var when = "Relevé à " + stamp.ToString("HH:mm") + " (moteur arrêté)";
            foreach (var account in Accounts())
                if (Ui.Str(account, "stale") == "" && Ui.List(account, "limits").Any()) account["stale"] = when;
            Bar.Apply(last);
            Tray.Update();
            if (page != null) page.Refresh();
        }
        DateTime stamp = DateTime.Now;  // heure de la dernière réponse du moteur

        void Receive(Dictionary<string, object> state)
        {
            if (state.ContainsKey("engine_down") || state.ContainsKey("engine_hung") || state.ContainsKey("engine_failed")) Date();
            if (state.ContainsKey("engine_down") || state.ContainsKey("engine_hung"))
            {
                rung = 0;
                var hung = state.ContainsKey("engine_hung");
                Say((hung ? "Le moteur des quotas ne répondait plus." : "Le moteur des quotas s'est arrêté.") + " Redémarrage dans " + Ui.Int(state, hung ? "engine_hung" : "engine_down") + " s…", "error");
                return;
            }
            if (state.ContainsKey("engine_failed")) { Say("Le moteur des quotas ne redémarre pas après 5 essais. Menu de l'îlot > Relancer le moteur, ou quitte et relance Quotax.", "error"); return; }
            bool interrupted = Interrupted;
            int restored = Ui.Int(state, "restored");
            bool imported = restoredSeen >= 0 && restored != restoredSeen;  // réglages restaurés : relire le registre
            restoredSeen = restored;
            raw = state;
            last = state = Shield.Mask(state, Discreet);
            stamp = DateTime.Now;
            Mark();
            if (Ui.Flag(state, "saving") != Saver.On) Engine.Send("do", "saver", "value", Saver.On);  // aussi après un redémarrage du moteur
            if (imported) { Settings.Reload(); Restyle(Settings.Style); }
            Bar.Apply(state);
            Tray.Update();
            if (page != null) page.Refresh();
            if (welcome != null) welcome.Refresh();
            if (Interrupted && !interrupted) Say("Une connexion Claude est en cours ou a été interrompue. Pour la restaurer : bouton rond de l'îlot.", "error");

            var status = Ui.Map(state["status"]);
            int id = Ui.Int(status, "id");
            foreach (var alert in Ui.List(Alerts, "events").Where(a => Ui.Int(a, "id") > rung))
            {
                held.Add(alert);
                rung = Ui.Int(alert, "id");
                // L'alerte reste aussi sur la carte du compte jusqu'à ce qu'on la regarde : une notification manquée n'est pas perdue.
                if (!(KeyOf(alert) == Bar.Active && (Ui.Str(alert, "kind") == "waiting" || Ui.Str(alert, "text").EndsWith(" a terminé")))) Bar.Flag(alert);
            }
            News();
            Ring();
            if (id != said) { said = id; Say(Ui.Str(status, "text"), Ui.Str(status, "level")); }

            // Une question du moteur (redémarrer Codex) : elle attend une réponse.
            var wanted = Ui.Map(state["question"]);
            var text = wanted == null ? "" : KeyOf(wanted) + Ui.Str(wanted, "text");
            if (text == asked) return;
            asked = text;
            if (question != null) { question.Withdraw(); question = null; }
            if (wanted == null) return;
            question = new Box(Ui.Str(wanted, "text"), Ui.Str(wanted, "yes"),
                answer => Engine.Send("do", "answer", "ok", true), () => Engine.Send("do", "answer", "ok", false));
            question.Appear(Bar.Bounds());
        }

        // Une nouvelle version : annoncée une fois, puis gardée en haut du menu.
        void News()
        {
            if (Fresh) { Fresh = false; Say("Quotax est à jour : version " + Version, "ok"); }
            var step = Ui.Str(Update, "step");
            if (step == "ready") { Restart(); return; }
            var version = Ui.Str(Update, "version");
            if (version == "" || version == Settings.Announced) return;
            Settings.Announced = version;
            var line = new Dictionary<string, object>();
            line["app"] = "update";
            line["kind"] = "update";
            line["text"] = "Quotax " + version + " est disponible";
            held.Add(line);
        }

        // Rien ne s'installe sans ce clic.
        public void Upgrade()
        {
            var version = Ui.Str(Update, "version");
            if (version == "" || Ui.Str(Update, "step") != "") return;
            if (!Ui.Flag(Update, "auto")) { Browse(Ui.Str(Update, "url")); return; }
            Ask(new Box("Installer Quotax " + version + " ? L'îlot redémarre tout seul. Tes comptes restent ouverts.", "Installer",
                text => { Engine.Send("do", "update"); Say("Installation de la version " + version + "…", "wait"); }, null));
        }

        public void Browse(string link)
        {
            if (!link.StartsWith("https://github.com/Karmadibsa/quotax/")) return;
            try { Process.Start(link); }
            catch (System.ComponentModel.Win32Exception) { Say("Navigateur introuvable. L'adresse est : " + link, "error"); }
        }

        // Les fichiers sont remplacés : la nouvelle version attend que celle-ci soit fermée, puis s'ouvre.
        bool restarting;
        void Restart()
        {
            if (restarting) return;
            restarting = true;
            try { Process.Start(new ProcessStartInfo(Program.Exe, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Program.Exe) }); }
            catch (System.ComponentModel.Win32Exception) { Say("La mise à jour est installée. Relance Quotax pour l'utiliser.", "ok"); return; }
            Quit();
        }

        public IEnumerable<Dictionary<string, object>> Plans { get { return Ui.List(last, "plans"); } }
        public Dictionary<string, object> SessionList { get { return last != null && last.ContainsKey("sessions") ? Ui.Map(last["sessions"]) : null; } }

        public Dictionary<string, object> Alerts { get { return last != null && last.ContainsKey("alerts") ? Ui.Map(last["alerts"]) : null; } }

        // Montre les alertes en attente, regroupées. Pendant un plein écran, elles patientent.
        public void Ring()
        {
            if (held.Count == 0 || Bar.Covered) return;
            // La fenêtre du compte est déjà sous les yeux : inutile de dire qu'elle attend ou a terminé.
            var fresh = held.Where(a => !(KeyOf(a) == Bar.Active && (Ui.Str(a, "kind") == "waiting" || Ui.Str(a, "text").EndsWith(" a terminé")))).ToList();
            held.Clear();
            if (fresh.Count == 0) return;
            if (Ui.Flag(Alerts, "windows")) Tray.Notify(string.Join("\n", fresh.Select(a => Ui.Str(a, "text")).Take(3).ToArray()), () => Show(KeyOf(fresh[0])));
            if (notice != null && notice.Add(fresh)) return;  // déjà affiché : les lignes s'y ajoutent
            if (toast != null) toast.Close();
            var next = notice = new Notice(fresh, Show) { Dismissed = Bar.Dismiss };
            next.Closed += (s, e) => { if (notice == next) notice = null; };
            next.Appear(Bar.Bounds());
        }

        public void Redraw() { if (last != null) Bar.Apply(last); }

        // Le mode discret change : tout est redessiné à partir du dernier état reçu, rien n'est perdu.
        public void Rediscreet()
        {
            if (raw == null) return;
            last = Shield.Mask(raw, Discreet);
            Bar.Apply(last);
            Tray.Update();
            if (page != null) page.Refresh();
        }

        public void ToggleDiscreet()
        {
            Settings.Discreet = !Settings.Discreet;
            Rediscreet();
            Say(Settings.Discreet ? "Mode discret activé : les noms des comptes sont masqués." : "Mode discret désactivé.", "info");
        }

        // Appelé toutes les 250 ms avec l'état du mode présentation de Windows.
        public void Presenting(bool on)
        {
            if (on == presenting) return;
            bool before = Discreet;
            presenting = on;
            if (Discreet != before) Rediscreet();
        }

        // Le mode économie vient de changer : verre et animations suivent, le moteur espace ses relevés.
        public void Economise()
        {
            Bar.Reglass();
            Redraw();
            Engine.Send("do", "saver", "value", Saver.On);
        }

        // Changer de style recrée l'îlot avec les nouvelles couleurs ; agrandi, il le reste.
        public void Restyle(string style)
        {
            bool open = Bar.Unfolded, pinned = Bar.Pinned;
            Settings.Style = style;
            Motion.Load();
            Look.Use(style);
            bool hidden = !Bar.IsVisible;
            Bar.Close();
            Bar = new Island(this, open, pinned);
            if (!hidden) Bar.Show();
            Redraw();
            if (page != null) page.Repaint();
        }

        // Nouveau réglage d'animation : le thème reprend les durées, l'îlot les montre.
        public void Retime()
        {
            Motion.Load();
            Look.Use(Settings.Style);
            Bar.Preview();
        }

        // La page de réglages, une seule à la fois.
        public void Configure(string tab)
        {
            if (page != null) { page.Go(tab); if (page.WindowState == WindowState.Minimized) page.WindowState = WindowState.Normal; page.Activate(); return; }
            page = new SettingsPage(this, tab);
            page.Closed += (s, e) => page = null;
            page.Show();
            page.Activate();
        }

        public void Do(string what, Dictionary<string, object> account, params object[] more)
        {
            var name = Ui.Str(account, "name");
            Engine.Send(new object[] { "do", what, "app", Ui.Str(account, "app"), "name", name == "" ? null : name }.Concat(more).ToArray());
        }

        // Le clic sur un compte : sa fenêtre passe devant ; fermé, il s'ouvre ; déconnecté, il se connecte.
        public void Show(string key)
        {
            if (key.StartsWith("update|")) { Upgrade(); return; }
            var account = Find(key);
            if (account == null) return;
            if (Ui.Str(account, "name") != "" && Ui.Flag(account, "signed_out")) { Do("login", account); return; }
            if (Ui.Flag(account, "running") && Native.BringForward(((IEnumerable)account["pids"]).Cast<object>().Select(Convert.ToInt32).ToList())) return;
            Do("open", account);
        }

        // Raccourci « fenêtre suivante » : passe au compte ouvert qui suit celui au premier plan, dans l'ordre de l'îlot.
        public void NextWindow()
        {
            var open = Accounts().Where(a => Ui.Flag(a, "running") && a.ContainsKey("pids"))
                .Select(a => ((IEnumerable)a["pids"]).Cast<object>().Select(Convert.ToInt32).ToList()).Where(p => p.Count > 0).ToList();
            if (open.Count == 0) { Say("Aucun compte ouvert.", "info"); return; }
            int pid;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            int now = open.FindIndex(p => p.Contains(pid));
            for (int step = 1; step <= open.Count; step++)
                if (Native.BringForward(open[(now + step + open.Count) % open.Count])) return;
        }

        public void Ask(Box next)
        {
            if (box != null) box.Close();
            box = next;
            next.Closed += (s, e) => { if (box == next) box = null; };
            next.Appear(Bar.Bounds());
        }

        public void Say(string text, string level)
        {
            if (text == "") return;
            if (toast != null) toast.Close();
            var next = toast = new Toast(text, level);
            next.Closed += (s, e) => { if (toast == next) toast = null; };
            next.Appear(Bar.Bounds());
        }

        // Les pastilles de barre des tâches : seulement les fenêtres des processus que le moteur attribue à un compte.
        public void Mark()
        {
            var wanted = new Dictionary<IntPtr, Badges.Mark>();
            // Les vrais comptes, pas ceux du mode discret : le réglage de chacun est rangé sous son vrai nom.
            foreach (var account in Ui.List(raw, "apps").SelectMany(app => Ui.List(app, "accounts")))
            {
                var key = KeyOf(account);
                var mode = Settings.Badge(key);
                if (mode == "off" || !Ui.Flag(account, "running")) continue;
                var label = Ui.Str(account, "label");
                var name = Ui.Str(account, "name");
                var initial = (name != "" ? name : label).Trim();
                initial = initial == "" || Settings.Discreet ? "" : initial.Substring(0, 1).ToUpperInvariant();
                if (Settings.Discreet) label = "";
                var pids = ((IEnumerable)account["pids"]).Cast<object>().Select(Convert.ToInt32).ToList();
                foreach (var window in Native.WindowsOf(pids))
                    wanted[window] = new Badges.Mark { Mode = mode, Color = Badges.ColorOf(key), Initial = initial, Tip = label };
            }
            Badges.Sync(wanted);
        }

        public void Quit()
        {
            Badges.Clear();
            Keys.Stop();
            Tray.Hide();
            Engine.Stop();
            Bar.Close();
            Application.Current.Shutdown();
        }
    }

    static class Program
    {
        public static string Exe;

        // Le journal des erreurs de l'interface : remplacé par un nouveau au-delà de 256 Ko, l'ancien gardé en « .old ».
        public const string ErrorLog = "quotax-error.log";
        public static void LogError(string folder, string text)
        {
            try
            {
                var data = Path.Combine(folder, "data");
                Directory.CreateDirectory(data);
                var file = Path.Combine(data, ErrorLog);
                if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024)
                {
                    File.Delete(file + ".old");
                    File.Move(file, file + ".old");
                }
                File.AppendAllText(file, DateTime.Now + " " + text + "\r\n\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [STAThread]
        static int Main(string[] args)
        {
            Exe = Process.GetCurrentProcess().MainModule.FileName;
            // L'ancien nom, gardé pour les raccourcis existants : il passe la main à Quotax.exe.
            var renamed = Path.Combine(Path.GetDirectoryName(Exe), "Quotax.exe");
            if (string.Equals(Path.GetFileName(Exe), "MultiClaude.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(renamed))
            {
                var forwarded = string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "\\\"") + "\"").ToArray());
                Process.Start(new ProcessStartInfo(renamed, forwarded) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) });
                return 0;
            }
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--settings-key" && args[i + 1].StartsWith(@"Software\Quotax")) Settings.Key = args[i + 1];
            bool welcome = Settings.IsFirstRun() || args.Contains("--welcome");
            if (!Settings.Isolated) Settings.Migrate();
            // Après une mise à jour : laisser l'ancienne version se fermer.
            bool fresh = args.Length == 2 && args[0] == "--after";
            int before;
            if (fresh && int.TryParse(args[1], out before))
                try { using (var old = Process.GetProcessById(before)) old.WaitForExit(15000); }
                catch (ArgumentException) { }  // déjà fermée
            bool created;
            using (var mutex = new Mutex(true, "MultiClaude.Single" + (Settings.Isolated ? ".Essai" : ""), out created))
            {
                var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "MultiClaude.Show" + (Settings.Isolated ? ".Essai" : ""));
                if (!created) { signal.Set(); return 0; }  // déjà lancée : ouvrir son menu

                var folder = Path.GetDirectoryName(Exe);
                string backend = Path.Combine(folder, "backend.py");
                bool installed = true;
                for (int i = 0; i + 1 < args.Length; i++) 
                    if (args[i] == "--backend") { backend = Path.GetFullPath(args[i + 1]); installed = false; }  // essais

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Motion.Load();
                Look.Use(Settings.Style);
                Saver.Start();
                var shell = new Shell { Fresh = fresh };
                app.Startup += (s, e) =>
                {
                    shell.Start(backend);
                    if (welcome) shell.Welcome();
                    if (installed) Settings.StartMenuEntry();
                    new Thread(() =>
                    {
                        while (signal.WaitOne()) app.Dispatcher.BeginInvoke(new Action(() => shell.Bar.Summon()));
                    }) { IsBackground = true }.Start();
                };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Program.LogError(folder, e.Exception.ToString());
                };
                return app.Run();
            }
        }
    }
}
