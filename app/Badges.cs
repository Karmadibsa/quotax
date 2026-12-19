// Une pastille (couleur ou initiale) sur le bouton de barre des tâches des fenêtres de chaque compte,
// pour reconnaître Claude ou Codex d'un autre profil sans ouvrir l'îlot. Le bouton garde son icône : seule
// la petite pastille Windows (ITaskbarList3::SetOverlayIcon) est ajoutée, et retirée à la fermeture de Quotax.
// Rien n'est écrit dans l'installation ni dans le processus de l'autre application.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MultiClaude
{
    // Interface COM de la barre des tâches : l'ordre des méthodes est celui de la table virtuelle.
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);
        [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        [PreserveSig] int SetProgressState(IntPtr hwnd, int flags);
        [PreserveSig] int RegisterTab(IntPtr tab, IntPtr owner);
        [PreserveSig] int UnregisterTab(IntPtr tab);
        [PreserveSig] int SetTabOrder(IntPtr tab, IntPtr before);
        [PreserveSig] int SetTabActive(IntPtr tab, IntPtr owner, uint reserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
        [PreserveSig] int ThumbBarSetImageList(IntPtr hwnd, IntPtr list);
        [PreserveSig] int SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
        [PreserveSig] int SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
        [PreserveSig] int SetThumbnailClip(IntPtr hwnd, IntPtr clip);
    }

    // Pose et retire les pastilles. Tout ce qui est posé est noté pour pouvoir être retiré proprement.
    static class Badges
    {
        static readonly Guid TaskbarClass = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");
        static ITaskbarList3 list;
        // fenêtre -> (réglage, icône) déjà posés ; l'icône est gardée pour être libérée.
        static readonly Dictionary<IntPtr, KeyValuePair<string, Icon>> placed = new Dictionary<IntPtr, KeyValuePair<string, Icon>>();
        static int round;
        public static int Last;  // dernier code retour de Windows, pour le diagnostic

        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

        static readonly Color[] palette =
        {
            Color.FromArgb(0xC2, 0x41, 0x0C), Color.FromArgb(0x15, 0x80, 0x3D), Color.FromArgb(0x1D, 0x4E, 0xD8), Color.FromArgb(0x7E, 0x22, 0xCE),
            Color.FromArgb(0xBE, 0x18, 0x5D), Color.FromArgb(0x0F, 0x76, 0x6E), Color.FromArgb(0xA1, 0x62, 0x07), Color.FromArgb(0x47, 0x55, 0x69),
        };

        public static readonly string[] Modes = { "off", "dot", "initial" };

        // Couleur stable d'un compte : la même après relance, sans rien enregistrer.
        public static Color ColorOf(string key)
        {
            int hash = 17;
            foreach (var c in key) hash = hash * 31 + c;
            return palette[(hash & 0x7fffffff) % palette.Length];
        }

        public static Icon Draw(string mode, Color color, string initial)
        {
            using (var bitmap = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (var ring = new SolidBrush(Color.White)) g.FillEllipse(ring, 0, 0, 31, 31);
                    using (var fill = new SolidBrush(color)) g.FillEllipse(fill, 3, 3, 25, 25);
                    if (mode == "initial" && initial != "")
                        using (var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(initial, font, Brushes.White, new RectangleF(0, 1, 32, 32), format);
                }
                var handle = bitmap.GetHicon();
                try { return (Icon)Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        static bool Ready()
        {
            if (list != null) return true;
            try
            {
                var made = (ITaskbarList3)Activator.CreateInstance(Type.GetTypeFromCLSID(TaskbarClass));
                Last = made.HrInit();
                if (Last != 0) return false;
                list = made;
                return true;
            }
            catch (COMException e) { Last = e.ErrorCode; return false; }
            catch (InvalidCastException) { Last = -2; return false; }
        }

        // Pose la pastille sur une fenêtre (réglage « dot » ou « initial »). Faux si Windows la refuse.
        public static bool Put(IntPtr window, string mode, Color color, string initial, string tip)
        {
            if (!Ready()) return false;
            KeyValuePair<string, Icon> had;
            string wanted = mode + "|" + color.ToArgb() + "|" + initial;
            if (placed.TryGetValue(window, out had) && had.Key == wanted && round % 12 != 0) return true;
            var icon = Draw(mode, color, initial);
            int result;
            try { result = list.SetOverlayIcon(window, icon.Handle, tip); }
            catch (COMException) { result = -1; }
            Last = result;
            if (result != 0) { icon.Dispose(); return false; }
            if (had.Value != null) had.Value.Dispose();
            placed[window] = new KeyValuePair<string, Icon>(wanted, icon);
            return true;
        }

        public static void Remove(IntPtr window)
        {
            KeyValuePair<string, Icon> had;
            if (!placed.TryGetValue(window, out had)) return;
            placed.Remove(window);
            if (list != null && IsWindow(window))
                try { list.SetOverlayIcon(window, IntPtr.Zero, ""); } catch (COMException) { }
            had.Value.Dispose();
        }

        // Une passe : `wanted` donne, pour chaque fenêtre à marquer, sa pastille. Les autres sont nettoyées.
        public static void Sync(IDictionary<IntPtr, Mark> wanted)
        {
            round++;
            foreach (var window in placed.Keys.ToList())
                if (!wanted.ContainsKey(window) || !IsWindow(window)) Remove(window);
            foreach (var pair in wanted) Put(pair.Key, pair.Value.Mode, pair.Value.Color, pair.Value.Initial, pair.Value.Tip);
        }

        public static void Clear()
        {
            foreach (var window in placed.Keys.ToList()) Remove(window);
        }

        public static int Count { get { return placed.Count; } }

        public class Mark
        {
            public string Mode, Initial, Tip;
            public Color Color;
        }
    }
}
