using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Un movimento breve, guidato dal tempo. Chi ha chiesto a macOS di ridurli non ne vede.</summary>
    internal sealed class Motion
    {
        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        private bool _done;
        public static readonly Lazy<bool> Reduced = new Lazy<bool>(() => { try { return Mac.ObjC.ReduceMotion(); } catch (Exception) { return false; } });

        /// <param name="milliseconds">Quanto dura.</param>
        /// <param name="step">Da 0 a 1, già addolcito.</param>
        /// <param name="done">Alla fine; mai se lo si ferma prima.</param>
        public static Motion Run(int milliseconds, Action<double> step, Action? done = null)
        {
            var motion = new Motion();
            if (Reduced.Value) { step(1); done?.Invoke(); motion._done = true; return motion; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            motion._timer.Tick += (s, e) =>
            {
                double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / milliseconds);
                step(1 - (1 - t) * (1 - t) * (1 - t));
                if (t < 1) return;
                motion.Stop();
                done?.Invoke();
            };
            step(0);
            motion._timer.Start();
            return motion;
        }

        public bool IsRunning => !_done;
        public void Stop() { _done = true; _timer.Stop(); }
    }

    /// <summary>
    /// I colori vivi dell'interfaccia. Scaffale e Copertina usano gli stessi nomi (Ground, Ink, Dim...) con valori diversi:
    /// ogni metà ha il proprio dizionario. Quando il disco cambia si muove il colore dei pennelli; nessun elemento si ricrea.
    /// </summary>
    internal static class Tints
    {
        private static readonly Dictionary<string, SolidColorBrush> Crate = new Dictionary<string, SolidColorBrush>(), Sleeve = new Dictionary<string, SolidColorBrush>();
        private static readonly List<(SolidColorBrush Brush, Color From, Color To)> Changes = new List<(SolidColorBrush, Color, Color)>();
        // I nomi con cui il tema di base chiama i colori, per ciò che non è stato ridisegnato.
        private static readonly (string Theirs, string Ours)[] Aliases =
        {
            ("ThemeBackgroundBrush", "Ground"), ("ThemeForegroundBrush", "Ink"), ("ThemeForegroundLowBrush", "Faint"), ("ThemeAccentBrush", "Accent"), ("ThemeAccentBrush2", "Accent"),
            ("ThemeAccentBrush3", "Selected"), ("ThemeAccentBrush4", "Selected"), ("ThemeBorderLowBrush", "Line"), ("ThemeBorderMidBrush", "Line"), ("ThemeBorderHighBrush", "Faint"),
            ("ThemeControlLowBrush", "Field"), ("ThemeControlMidBrush", "Field"), ("ThemeControlHighBrush", "Press"), ("ThemeControlHighlightLowBrush", "Hover"), ("ThemeControlHighlightMidBrush", "Hover"),
            ("ThemeControlHighlightHighBrush", "Press"), ("HighlightBrush", "Accent"), ("HighlightForegroundBrush", "Ground")
        };
        private static string _mode = "auto";
        private static SleeveColors _colors = SleeveColors.Idle;
        private static Window? _window;
        private static Motion? _blend;

        public static bool IsDark { get; private set; }
        public static SleeveColors Colors => _colors;
        public static event Action? Changed;

        public static void Attach(Window window, Control sleeve)
        {
            _window = window;
            Update(animate: false);
            window.Resources.MergedDictionaries.Add(Pack(Crate));
            sleeve.Resources.MergedDictionaries.Add(Pack(Sleeve));
            if (Application.Current?.PlatformSettings is IPlatformSettings system)
                system.ColorValuesChanged += (s, e) => Dispatcher.UIThread.Post(() => Update(animate: true));
        }

        private static ResourceDictionary Pack(Dictionary<string, SolidColorBrush> half)
        {
            var pack = new ResourceDictionary();
            foreach (var pair in half) pack[pair.Key] = pair.Value;
            foreach (var (theirs, ours) in Aliases) pack[theirs] = half[ours];
            return pack;
        }

        /// <param name="mode">auto, chiaro o scuro.</param>
        public static void SetMode(string mode) { _mode = mode; if (Crate.Count > 0) Update(animate: true); }
        public static void SetSleeve(SleeveColors colors) { _colors = colors; if (Crate.Count > 0) Update(animate: true); }

        private static void Update(bool animate)
        {
            IsDark = _mode == "scuro" || _mode == "auto" && Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
            if (_window != null) _window.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            _blend?.Stop();
            Changes.Clear();
            Color ground = Rgb(IsDark ? 0x181818 : 0xFFFFFF), accent = IsDark ? _colors.AccentOnDark : _colors.AccentOnLight;
            Set(Crate, "Ground", ground);
            Set(Crate, "Raised", Rgb(IsDark ? 0x262626 : 0xFFFFFF));
            Set(Crate, "Field", Rgb(IsDark ? 0x242424 : 0xF2F2F2));
            Set(Crate, "Hover", Rgb(IsDark ? 0x232323 : 0xF4F4F4));
            Set(Crate, "Press", Rgb(IsDark ? 0x2E2E2E : 0xE9E9E9));
            Set(Crate, "Line", Rgb(IsDark ? 0x2E2E2E : 0xE6E6E6));
            Set(Crate, "Ink", Rgb(IsDark ? 0xF2F2F2 : 0x1A1A1A));
            Set(Crate, "Dim", Rgb(IsDark ? 0xA8A8A8 : 0x5F5F5F));
            Set(Crate, "Faint", Rgb(IsDark ? 0x7E7E7E : 0x858585));
            Set(Crate, "Accent", accent);
            Set(Crate, "Selected", Over(accent, ground, IsDark ? 0.20 : 0.12));
            bool lost = Palette.Contrast(_colors.Ground, ground) < 1.25; // un disco bianco su Scaffale bianco darebbe un pulsante invisibile
            Set(Crate, "Button", lost ? _colors.Ink : _colors.Ground);
            Set(Crate, "ButtonInk", lost ? _colors.Ground : _colors.Ink);
            Set(Crate, "Error", Rgb(IsDark ? 0xFF7A74 : 0xC4161C));

            Color sleeve = _colors.Ground, ink = _colors.Ink;
            Set(Sleeve, "Ground", sleeve);
            Set(Sleeve, "Raised", Over(ink, sleeve, 0.07));
            Set(Sleeve, "Field", Over(ink, sleeve, 0.10));
            Set(Sleeve, "Hover", Over(ink, sleeve, 0.10));
            Set(Sleeve, "Press", Over(ink, sleeve, 0.18));
            Set(Sleeve, "Line", Over(ink, sleeve, 0.18));
            Set(Sleeve, "Ink", ink);
            Set(Sleeve, "Dim", _colors.Dim);
            Set(Sleeve, "Faint", Over(ink, sleeve, 0.34));
            Set(Sleeve, "Accent", ink);
            Set(Sleeve, "Selected", Over(ink, sleeve, 0.14));
            Set(Sleeve, "Button", ink);
            Set(Sleeve, "ButtonInk", sleeve);
            Set(Sleeve, "Error", ink);

            var now = Changes.ToArray();
            void Step(double t) { foreach (var (brush, from, to) in now) brush.Color = Over(to, from, t); }
            if (animate && now.Length > 0) _blend = Motion.Run(420, Step);
            else Step(1);
            Changed?.Invoke();
        }

        private static void Set(Dictionary<string, SolidColorBrush> half, string name, Color color)
        {
            if (!half.TryGetValue(name, out var brush)) half[name] = new SolidColorBrush(color);
            else if (brush.Color != color) Changes.Add((brush, brush.Color, color));
        }

        private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        internal static Color Over(Color ink, Color ground, double amount) => Color.FromRgb(
            (byte)Math.Round(ground.R + (ink.R - ground.R) * amount), (byte)Math.Round(ground.G + (ink.G - ground.G) * amount), (byte)Math.Round(ground.B + (ink.B - ground.B) * amount));
    }

    /// <summary>Un'icona disegnata con il colore del testo che ha intorno.</summary>
    internal sealed class Glyph : Control
    {
        private static readonly Dictionary<string, Geometry> Shapes = Load();
        public static readonly StyledProperty<IBrush?> ForegroundProperty = Avalonia.Controls.Documents.TextElement.ForegroundProperty.AddOwner<Glyph>();
        private string _name = "";

        static Glyph() => AffectsRender<Glyph>(ForegroundProperty);
        public Glyph(string name, double size = 18) { _name = name; Width = Height = size; }

        public string Icon { get => _name; set { if (_name == value) return; _name = value; InvalidateVisual(); } }
        public static IEnumerable<string> Names => Shapes.Keys;

        private static Dictionary<string, Geometry> Load()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Moosek.Icone.xaml")!;
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            return XDocument.Load(stream).Root!.Elements().Where(e => e.Name.LocalName == "Geometry").ToDictionary(e => ((string)e.Attribute(x + "Key")!).Substring(4), e => (Geometry)StreamGeometry.Parse(e.Value.Trim()));
        }

        public override void Render(DrawingContext dc)
        {
            if (Foreground is not IBrush brush || !Shapes.TryGetValue(_name, out var shape)) return;
            double scale = Math.Min(Bounds.Width, Bounds.Height) / 256;
            using (dc.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation((Bounds.Width - 256 * scale) / 2, (Bounds.Height - 256 * scale) / 2)))
                dc.DrawGeometry(brush, null, shape);
        }

        public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    }

    /// <summary>I pezzi che si ripetono in tutta l'interfaccia.</summary>
    internal static class Kit
    {
        public static ControlTheme Look(string name) => (ControlTheme)Application.Current!.FindResource(name)!;

        /// <summary>Un colore che segue la metà della finestra in cui ci si trova.</summary>
        public static T Tint<T>(this T control, AvaloniaProperty property, string brush) where T : Control
        {
            control.Bind(property, control.GetResourceObservable(brush));
            return control;
        }

        public static TextBlock Text(string text, double size, string brush = "Ink", bool strong = false, bool wrap = false) =>
            new TextBlock { Text = text, FontSize = size, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap }.Tint(TextBlock.ForegroundProperty, brush);

        public static T With<T>(this T control, Action<T> dress) where T : Control { dress(control); return control; }
        public static T At<T>(this T control, double left, double top = 0, double right = 0, double bottom = 0) where T : Control { control.Margin = new Thickness(left, top, right, bottom); return control; }

        /// <summary>La spiegazione di un comando, per il puntatore e per chi si fa leggere lo schermo.</summary>
        public static void Hint(Control control, string text)
        {
            int keys = text.IndexOf(" (", StringComparison.Ordinal);
            ToolTip.SetTip(control, text.Length == 0 ? null : text);
            AutomationProperties.SetName(control, keys < 0 ? text : text.Substring(0, keys));
        }

        public static Button Button(string look, string? icon, string? text, string hint, Action run)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) content.Children.Add(new Glyph(icon, look == "IconButton" ? 18 : 16));
            if (text != null) content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.At(icon == null ? 0 : 8));
            var button = new Button { Theme = Look(look), Content = content };
            if (text == null && look != "IconButton") { button.Width = 36; button.Padding = default; }
            if (hint.Length > 0) Hint(button, hint); else AutomationProperties.SetName(button, text ?? "");
            button.Click += (s, e) => run();
            return button;
        }

        public static Button Link(string text, double size, Action run)
        {
            var button = new Button { Theme = Look("LinkButton"), FontSize = size, Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis } };
            AutomationProperties.SetName(button, text);
            button.Click += (s, e) => run();
            return button;
        }
        public static void Say(Button link, string text) { ((TextBlock)link.Content!).Text = text; AutomationProperties.SetName(link, text); }

        public static CheckBox Switch(string text, Action<bool> set)
        {
            var box = new CheckBox { Theme = Look("Switch"), Content = text };
            box.Click += (s, e) => set(box.IsChecked == true);
            return box;
        }

        /// <summary>Una scelta tra poche, scritta per esteso.</summary>
        public static StackPanel Choice(IEnumerable<(string Key, string Label)> options, string selected, double size, Action<string> chosen)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            string group = Guid.NewGuid().ToString("N");
            foreach (var (key, label) in options)
            {
                var tab = new RadioButton { Theme = Look("TextTab"), GroupName = group, Content = label, FontSize = size, IsChecked = key == selected }.At(0, 0, 14);
                tab.Click += (s, e) => chosen(key);
                row.Children.Add(tab);
            }
            return row;
        }

        public static string Summary(IReadOnlyCollection<Track> tracks) =>
            Library.Text.Count(tracks.Count, "brano", "brani") + ", " + Library.Text.LongDuration(TimeSpan.FromMilliseconds(tracks.Sum(t => (long)t.DurationMs)));

        /// <summary>I tre modi di ascoltare un gruppo di brani, più eventuali altri pulsanti.</summary>
        public static WrapPanel Actions(Shell shell, Func<(IReadOnlyList<Track> Tracks, string Name)> what, params Button[] more)
        {
            var row = new WrapPanel();
            row.Children.Add(Button("PillButton", "Play", "Riproduci", "", () => { var (t, n) = what(); shell.PlayInOrder(t, n); }));
            row.Children.Add(Button("QuietButton", "Shuffle", "A caso", "", () => { var (t, n) = what(); shell.PlayShuffled(t, n); }));
            row.Children.Add(Button("QuietButton", "Queue", null, "Aggiungi alla coda", () => shell.Enqueue(what().Tracks)));
            foreach (var button in more) row.Children.Add(button);
            foreach (var child in row.Children) child.Margin = new Thickness(0, 0, 8, 8);
            return row;
        }

        public static T Dock<T>(this T control, Dock side) where T : Control { DockPanel.SetDock(control, side); return control; }
        public static T Cell<T>(this T control, int row, int column) where T : Control { Grid.SetRow(control, row); Grid.SetColumn(control, column); return control; }
        public static T Fill<T>(this T panel, params Control[] children) where T : Panel { panel.Children.AddRange(children); return panel; }
    }
}
