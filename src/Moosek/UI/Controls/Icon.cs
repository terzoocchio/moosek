using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Moosek.UI
{
    /// <summary>Un'icona disegnata con il colore del testo che ha intorno.</summary>
    internal sealed class Icon : FrameworkElement
    {
        private const double Box = 256;

        public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(Geometry), typeof(Icon),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        public Geometry? Glyph { get => (Geometry?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        /// <summary>Un'icona per nome, da usare nel codice: <c>Icon.Named("Play", 18)</c>.</summary>
        public static Icon Named(string name, double size = 18) => new Icon { Glyph = Find(name), Width = size, Height = size };
        public static Geometry Find(string name) => (Geometry)Application.Current.FindResource("Icon" + name);

        protected override Size MeasureOverride(Size available) => new Size(Math.Min(20, available.Width), Math.Min(20, available.Height));

        protected override void OnRender(DrawingContext dc)
        {
            if (Glyph == null) return;
            double scale = Math.Min(ActualWidth, ActualHeight) / Box;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - Box * scale) / 2, (ActualHeight - Box * scale) / 2));
            dc.DrawGeometry(Foreground, null, Glyph);
            dc.Pop();
        }
    }

    /// <summary>La spiegazione di un comando, per il puntatore e per i lettori di schermo, scritta una volta sola.</summary>
    internal static class Hint
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Hint), new PropertyMetadata(null, (d, e) =>
        {
            string text = (string)e.NewValue ?? "";
            int keys = text.IndexOf(" (", StringComparison.Ordinal); // "Brano successivo (Ctrl+Destra)": la scorciatoia non fa parte del nome
            ToolTipService.SetToolTip(d, text.Length == 0 ? null : text);
            AutomationProperties.SetName(d, keys < 0 ? text : text.Substring(0, keys));
        }));

        public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
        public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);
    }
}
