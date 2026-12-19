// Harnais des tests de l'îlot : compile avec les sources de app/, lance le vrai Shell contre tests/fake_backend.py
// et pilote l'îlot dans le processus. Imprime « PASS nom » ou « FAIL nom : détail ». Aucune capture.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MultiClaude;

static class Harness
{
    static int failures;
    static readonly List<string> errors = new List<string>();
    static Shell shell;

    static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) failures++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok || detail == "" ? "" : " : " + detail));
    }

    static object Get(object target, string field)
    {
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            var info = type.GetField(field, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (info != null) return info.GetValue(target);
        }
        throw new InvalidOperationException("champ introuvable : " + field);
    }

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static bool Until(Func<bool> done, int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { if (done()) return true; Pump(40); }
        return done();
    }

    static Dictionary<string, Chip> Chips { get { return (Dictionary<string, Chip>)Get(shell.Bar, "byKey"); } }
    static Chip Chip(string name) { return Chips[(name == "Bob" ? "codex|" : "claude|") + name]; }
    static int Open() { return Chips.Values.Count(c => c.Detailed); }
    static void Scenario(string name) { shell.Engine.Send("do", "scenario", "name", name); }
    static int Flags(Chip chip) { return ((System.Collections.ICollection)Get(chip, "flags")).Count; }

    static bool HeightsAgree()
    {
        var notch = (Notch)Get(shell.Bar, "notch");
        foreach (var chip in Chips.Values.Where(c => c.Parent != null))
        {
            double want = (chip.Detailed ? Math.Max(notch.Tall, notch.TabTall) : notch.Tall) - 6;
            if (Math.Abs(chip.Stage.Height - want) > 0.5) return false;
        }
        return true;
    }

    [STAThread]
    static int Main(string[] args)
    {
        var watchdog = new Thread(() => { Thread.Sleep(50000); Console.WriteLine("FAIL delai : plus de 50 s"); Environment.Exit(2); }) { IsBackground = true };
        watchdog.Start();
        Program.Exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (s, e) => { errors.Add(e.Exception.ToString()); e.Handled = true; };
        try
        {
            Motion.Load();
            Look.Use(Settings.Style);
            shell = new Shell();
            shell.Menus = new Menus(shell);
            shell.Bar = new Island(shell);
            var receive = (Action<Dictionary<string, object>>)Delegate.CreateDelegate(typeof(Action<Dictionary<string, object>>), shell,
                typeof(Shell).GetMethod("Receive", BindingFlags.NonPublic | BindingFlags.Instance));
            shell.Engine = new Engine(args[0], receive);
            shell.Bar.Show();
            shell.Engine.Start();
            Run();
        }
        catch (Exception error) { Check("exception", false, error.ToString()); }
        finally
        {
            try { if (shell != null && shell.Engine != null) shell.Engine.Stop(); } catch (Exception) { }
        }
        Check("aucune exception non gérée", errors.Count == 0, string.Join(" | ", errors.Take(2).ToArray()));
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Environment.GetEnvironmentVariable("QUOTAX_REGKEY"), false);
        Console.Out.Flush();
        Environment.Exit(failures == 0 ? 0 : 1);
        return 0;
    }

    static void Run()
    {
        bool shown = Until(() => Chips.Count == 3 && shell.Bar.Shows("claude|Alice") && shell.Bar.Shows("claude|Carole") && shell.Bar.Shows("codex|Bob"), 15000);
        Check("etat du faux moteur recu : 3 comptes", shown, "chips=" + Chips.Count);
        if (!shown) return;
        Pump(800);
        var alice = Chip("Alice"); var bob = Chip("Bob"); var carole = Chip("Carole");

        // Ouvrir et fermer une carte.
        Check("aucune carte ouverte au depart", Open() == 0);
        shell.Bar.Open(alice);
        Check("ouvrir : Alice detaillee seule", alice.Detailed && Open() == 1);
        Check("ouvrir : le detail a une hauteur", alice.DetailHeight > 0, alice.DetailHeight.ToString());
        Pump(1500);
        Check("ouvrir : hauteurs des scenes", HeightsAgree());
        shell.Bar.Open(null);
        Check("fermer : plus aucune carte", Open() == 0 && alice.DetailHeight == 0);
        Pump(1500);
        Check("fermer : hauteurs des scenes", HeightsAgree());

        // Passer vite d'une carte à l'autre.
        var cycle = new[] { alice, bob, carole, alice, carole, bob, alice, bob };
        foreach (var chip in cycle) { shell.Bar.Open(chip); Pump(25); }
        Check("passage rapide : une seule carte ouverte", Open() == 1 && bob.Detailed, "ouvertes=" + Open());
        Pump(1500);
        Check("passage rapide : hauteurs des scenes", HeightsAgree());

        // Régression : une carte fermée pendant qu'elle part ne reste pas ouverte.
        shell.Bar.Open(carole);
        carole.Leave();
        Check("carte qui part : l'ilot referme son detail", !carole.Detailed && Open() == 0);
        carole.Stay();
        shell.Bar.Open(carole);
        carole.Leave();
        carole.Open(false);
        shell.Bar.Open(alice);
        Check("carte qui part puis autre carte : une seule ouverte", Open() == 1 && alice.Detailed && !carole.Detailed);
        shell.Bar.Open(null);
        Scenario("gone");
        // Large marge : les machines de la CI sont lentes. Le détail dit où l'on en est si ça échoue.
        Check("compte ferme : sa carte quitte l'ilot", Until(() => !shell.Bar.Shows("claude|Carole"), 15000),
              "etat recu=" + !Ui.Flag(shell.Find("claude|Carole") ?? new Dictionary<string, object>(), "running")
              + " part=" + carole.Leaving + " balayage=" + ((DispatcherTimer)Get(shell.Bar, "sweep")).IsEnabled);
        shell.Bar.Open(bob);
        Scenario("base");
        Check("compte rouvert : sa carte revient", Until(() => shell.Bar.Shows("claude|Carole"), 6000));
        Pump(600);
        Check("apres depart et retour : une carte ouverte au plus", Open() <= 1, "ouvertes=" + Open());
        shell.Bar.Open(null);
        Pump(1200);
        Check("apres depart et retour : hauteurs des scenes", HeightsAgree());

        // Alerte : pastille sur la carte, puis retirée.
        alice = Chip("Alice");
        Scenario("alert");
        Check("alerte : pastille sur la carte", Until(() => Flags(Chip("Alice")) == 1, 5000), "flags=" + Flags(Chip("Alice")));
        var alert = new Dictionary<string, object>();
        alert["id"] = 1; alert["app"] = "claude"; alert["name"] = "Alice";
        shell.Bar.Dismiss(alert);
        Check("alerte : retiree a la fermeture de la notification", Flags(Chip("Alice")) == 0);
        Scenario("base");
        Pump(300);

        // Masquer et montrer.
        Check("visible au depart", !shell.Bar.Hidden);
        shell.Bar.Toggle();
        Pump(900);
        Check("masque : Hidden, transparent, sans clic", shell.Bar.Hidden && shell.Bar.Opacity < 0.05 && !shell.Bar.IsHitTestVisible, "opacite=" + shell.Bar.Opacity);
        shell.Bar.Toggle();
        Pump(900);
        Check("remis : visible, opaque, cliquable", !shell.Bar.Hidden && shell.Bar.Opacity > 0.95 && shell.Bar.IsHitTestVisible, "opacite=" + shell.Bar.Opacity);

        // Changer de style, l'îlot est recréé avec les mêmes comptes.
        foreach (var look in Look.All)
        {
            var before = shell.Bar;
            shell.Restyle(look.Key);
            Pump(300);
            Check("style " + look.Key + " : ilot recree avec ses comptes",
                shell.Bar != before && Look.Now.Key == look.Key && shell.Bar.IsVisible && Chips.Count == 3 && shell.Bar.Shows("claude|Alice"));
        }
        shell.Bar.Open(Chip("Bob"));
        Pump(1200);
        Check("apres restyle : carte ouvrable", Open() == 1 && HeightsAgree());
    }
}
