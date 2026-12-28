using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Moosek.UI
{
    /// <summary>
    /// Gli schermi e il posto della finestra, in pixel veri. Le unità di WPF valgono di più o di meno secondo la densità
    /// dello schermo: annotate oggi su uno, domani potrebbero indicare un punto dell'altro.
    /// </summary>
    internal static class Screens
    {
        /// <summary>Un punto dello schermo principale, che per Windows comincia sempre da zero.</summary>
        public static readonly Rect Main = new Rect(0, 0, 1, 1);

        public static Rect BoundsOf(IntPtr window)
        {
            GetWindowRect(window, out var bounds);
            return bounds.ToRect();
        }

        /// <summary>Posto e misura in un colpo solo: una alla volta si vedrebbero quattro finestre diverse.</summary>
        public static void Move(IntPtr window, Rect to)
        {
            void Place() => SetWindowPos(window, IntPtr.Zero, (int)Math.Round(to.Left), (int)Math.Round(to.Top), (int)Math.Round(to.Width), (int)Math.Round(to.Height), 0x0004 | 0x0010); // NOZORDER | NOACTIVATE
            uint before = GetDpiForWindow(window);
            Place();
            if (GetDpiForWindow(window) != before) Place(); // arrivando su uno schermo di densità diversa, WPF l'ha ridimensionata
        }

        /// <summary>Quanti pixel fa un'unità di WPF nello schermo in cui cade questo posto: 1,5 se è impostato al 150%.</summary>
        public static double Scale(Rect place) => GetDpiForMonitor(MonitorAt(place), 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

        /// <summary>Lo stesso, per una finestra che c'è già.</summary>
        public static double Scale(IntPtr window) => GetDpiForWindow(window) / 96.0;

        /// <summary>La densità con cui WPF interpreta le misure di una finestra non ancora creata.</summary>
        public static double SystemScale => GetDpiForSystem() / 96.0;

        /// <summary>Lo schermo in cui cade questo posto, o il più vicino, meno la barra delle applicazioni.</summary>
        public static Rect WorkArea(Rect place)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            return GetMonitorInfo(MonitorAt(place), ref info) ? info.Work.ToRect() : new Rect(0, 0, 1280, 720);
        }

        /// <summary>Se nel frattempo si è staccato uno schermo, la finestra torna dove la si può prendere.</summary>
        public static Rect Fit(Rect wanted)
        {
            var area = WorkArea(wanted);
            var seen = Rect.Intersect(area, wanted);
            bool reachable = !seen.IsEmpty && seen.Width >= Math.Min(wanted.Width, 160) && seen.Height >= Math.Min(wanted.Height, 100) && wanted.Top >= area.Top - 1;
            return reachable ? wanted : Center(area, wanted.Size);
        }

        /// <summary>Spostata quanto basta per vedersi intera.</summary>
        public static Rect Inside(Rect wanted)
        {
            var area = WorkArea(wanted);
            double width = Math.Min(wanted.Width, area.Width), height = Math.Min(wanted.Height, area.Height);
            return new Rect(Math.Max(area.Left, Math.Min(wanted.Left, area.Right - width)), Math.Max(area.Top, Math.Min(wanted.Top, area.Bottom - height)), width, height);
        }

        public static Rect Center(Rect area, Size size)
        {
            double width = Math.Min(size.Width, area.Width), height = Math.Min(size.Height, area.Height);
            return new Rect(Math.Round(area.Left + (area.Width - width) / 2), Math.Round(area.Top + (area.Height - height) / 2), width, height);
        }

        private static IntPtr MonitorAt(Rect place)
        {
            var bounds = new Bounds { Left = (int)place.Left, Top = (int)place.Top, Right = (int)place.Right, Bottom = (int)place.Bottom };
            return MonitorFromRect(ref bounds, 2); // il più vicino
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds
        {
            public int Left, Top, Right, Bottom;
            public Rect ToRect() => new Rect(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Bounds Monitor, Work; public int Flags; }

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Bounds bounds, uint otherwise);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    }
}
