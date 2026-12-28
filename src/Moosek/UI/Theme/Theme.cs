using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Moosek.UI
{
    /// <summary>
    /// I colori vivi dell'interfaccia. Scaffale e Copertina usano gli stessi nomi (Ground, Ink, Dim...) con valori diversi:
    /// ogni metà ha il proprio dizionario, quindi un pulsante si veste da solo secondo dove si trova.
    /// Quando il disco cambia si anima il colore dei pennelli; nessun elemento viene ricreato.
    /// </summary>
    internal static class Theme
    {
        /// <summary>
        /// Un colore vivo. I modelli di WPF congelano i pennelli che usano, e un pennello congelato non cambia più: quello
        /// che si distribuisce è legato a <see cref="Source"/>, quindi non si può congelare, e si anima l'altro.
        /// </summary>
        private sealed class Tint
        {
            public readonly SolidColorBrush Source, Shared = new SolidColorBrush();

            public Tint(Color color)
            {
                Source = new SolidColorBrush(color);
                BindingOperations.SetBinding(Shared, SolidColorBrush.ColorProperty, new Binding { Source = Source, Path = new PropertyPath(SolidColorBrush.ColorProperty) });
            }
        }

        private static readonly Duration Blend = new Duration(TimeSpan.FromMilliseconds(420));
        private static readonly Dictionary<string, Tint> Crate = new Dictionary<string, Tint>();
        private static readonly Dictionary<string, Tint> Sleeve = new Dictionary<string, Tint>();
        private static FrameworkElement? _sleeve;
        private static string _mode = "auto";
        private static SleeveColors _colors = SleeveColors.Idle;

        public static bool IsDark { get; private set; }
        public static SleeveColors Colors => _colors;
        public static event Action? Changed;

        public static Color ErrorColor => IsDark ? Color.FromRgb(0xFF, 0x7A, 0x74) : Color.FromRgb(0xC4, 0x16, 0x1C);

        /// <param name="crate">La finestra: ciò che non sta nella Copertina è vestito come lo Scaffale.</param>
        /// <param name="sleeve">La Copertina.</param>
        public static void Attach(FrameworkElement crate, FrameworkElement sleeve)
        {
            Update(animate: false);
            Dress(crate, Crate);
            Dress(sleeve, Sleeve);
            _sleeve = sleeve;
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.VisualStyle)
                    crate.Dispatcher.BeginInvoke(new Action(() => Update(animate: true)));
            };
        }

        /// <summary>Dà a un menu, che vive in una finestra sua, i colori della metà da cui è stato aperto.</summary>
        public static void Dress(FrameworkElement popup, FrameworkElement owner)
        {
            bool inSleeve = _sleeve != null && (_sleeve == owner || _sleeve.IsAncestorOf(owner));
            Dress(popup, inSleeve ? Sleeve : Crate);
        }

        /// <summary>Tutti i colori insieme: uno alla volta, WPF ripercorrerebbe ogni volta l'intero albero.</summary>
        private static void Dress(FrameworkElement root, Dictionary<string, Tint> half)
        {
            var colors = new ResourceDictionary();
            foreach (var pair in half) colors[pair.Key] = pair.Value.Shared;
            root.Resources.MergedDictionaries.Add(colors);
        }

        /// <param name="mode">auto, chiaro o scuro.</param>
        public static void SetMode(string mode)
        {
            _mode = mode;
            if (Crate.Count > 0) Update(animate: true);
        }

        public static void SetSleeve(SleeveColors colors)
        {
            _colors = colors;
            if (Crate.Count > 0) Update(animate: true);
        }

        private static bool WindowsPrefersDark()
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light == 0; }
            catch (Exception e) when (e is System.Security.SecurityException || e is System.IO.IOException) { return false; }
        }

        private static void Update(bool animate)
        {
            IsDark = _mode == "scuro" || _mode == "auto" && WindowsPrefersDark();
            if (!SystemParameters.ClientAreaAnimation) animate = false;
            if (SystemParameters.HighContrast) { HighContrast(); Changed?.Invoke(); return; }

            Color ground = IsDark ? Rgb(0x181818) : Rgb(0xFFFFFF), accent = IsDark ? _colors.AccentOnDark : _colors.AccentOnLight;
            Set(Crate, "Ground", ground, animate);
            Set(Crate, "Raised", IsDark ? Rgb(0x262626) : Rgb(0xFFFFFF), animate);
            Set(Crate, "Field", IsDark ? Rgb(0x242424) : Rgb(0xF2F2F2), animate);
            Set(Crate, "Hover", IsDark ? Rgb(0x232323) : Rgb(0xF4F4F4), animate);
            Set(Crate, "Press", IsDark ? Rgb(0x2E2E2E) : Rgb(0xE9E9E9), animate);
            Set(Crate, "Line", IsDark ? Rgb(0x2E2E2E) : Rgb(0xE6E6E6), animate);
            Set(Crate, "Ink", IsDark ? Rgb(0xF2F2F2) : Rgb(0x1A1A1A), animate);
            Set(Crate, "Dim", IsDark ? Rgb(0xA8A8A8) : Rgb(0x5F5F5F), animate);
            Set(Crate, "Faint", IsDark ? Rgb(0x7E7E7E) : Rgb(0x858585), animate);
            Set(Crate, "Accent", accent, animate);
            Set(Crate, "Selected", Over(accent, ground, IsDark ? 0.20 : 0.12), animate);
            // Un disco bianco su Scaffale bianco darebbe un pulsante invisibile: lì si scambiano fondo e inchiostro.
            bool lost = Palette.Contrast(_colors.Ground, ground) < 1.25;
            Set(Crate, "Button", lost ? _colors.Ink : _colors.Ground, animate);
            Set(Crate, "ButtonInk", lost ? _colors.Ground : _colors.Ink, animate);
            Set(Crate, "Error", ErrorColor, animate);

            Color sleeve = _colors.Ground, ink = _colors.Ink;
            Set(Sleeve, "Ground", sleeve, animate);
            Set(Sleeve, "Raised", Over(ink, sleeve, 0.07), animate);
            Set(Sleeve, "Field", Over(ink, sleeve, 0.10), animate);
            Set(Sleeve, "Hover", Over(ink, sleeve, 0.10), animate);
            Set(Sleeve, "Press", Over(ink, sleeve, 0.18), animate);
            Set(Sleeve, "Line", Over(ink, sleeve, 0.18), animate);
            Set(Sleeve, "Ink", ink, animate);
            Set(Sleeve, "Dim", _colors.Dim, animate);
            Set(Sleeve, "Faint", Over(ink, sleeve, 0.34), animate);
            Set(Sleeve, "Accent", ink, animate);
            Set(Sleeve, "Selected", Over(ink, sleeve, 0.14), animate);
            Set(Sleeve, "Button", ink, animate);
            Set(Sleeve, "ButtonInk", sleeve, animate);
            Set(Sleeve, "Error", ink, animate);
            foreach (var half in new[] { Crate, Sleeve }) Set(half, "Edge", System.Windows.Media.Colors.Transparent, false);
            Changed?.Invoke();
        }

        /// <summary>Con il contrasto elevato di Windows valgono i colori scelti dall'utente, ovunque.</summary>
        private static void HighContrast()
        {
            foreach (var half in new[] { Crate, Sleeve })
            {
                foreach (string name in new[] { "Ground", "Raised", "Field" }) Set(half, name, SystemColors.WindowColor, false);
                foreach (string name in new[] { "Ink", "Dim", "Line", "Error" }) Set(half, name, SystemColors.WindowTextColor, false);
                Set(half, "Faint", SystemColors.GrayTextColor, false); // la parte di brano ancora da sentire deve distinguersi dall'altra
                foreach (string name in new[] { "Accent", "Button", "Edge" }) Set(half, name, SystemColors.HighlightColor, false); // qui le sfumature si perdono: ciò che è scelto ha un contorno
                foreach (string name in new[] { "Hover", "Press", "Selected" }) Set(half, name, SystemColors.ControlColor, false);
                Set(half, "ButtonInk", SystemColors.HighlightTextColor, false);
            }
        }

        private static void Set(Dictionary<string, Tint> half, string name, Color color, bool animate)
        {
            if (!half.TryGetValue(name, out var tint)) { half[name] = new Tint(color); return; }
            var brush = tint.Source;
            if (animate) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, Blend) { EasingFunction = new QuadraticEase() });
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = color; }
        }

        private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

        /// <summary>Il colore pieno che si ottiene stendendo l'inchiostro sul fondo con questa copertura.</summary>
        internal static Color Over(Color ink, Color ground, double amount) => Color.FromRgb(
            (byte)Math.Round(ground.R + (ink.R - ground.R) * amount), (byte)Math.Round(ground.G + (ink.G - ground.G) * amount), (byte)Math.Round(ground.B + (ink.B - ground.B) * amount));
    }
}
