using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Moosek.UI
{
    /// <summary>Il marchio: la testa dell'alce con i palchi fatti di barre. Con <see cref="Level"/> i palchi crescono.</summary>
    internal sealed class Antlers : FrameworkElement
    {
        // Riquadro 100x100: distanza dal centro, cima e base di ogni barra. Le stesse misure di strumenti/marchio.py.
        private static readonly (double X, double Top, double Bottom)[] Bars = { (11.8, 40, 55), (20.4, 25, 55.5), (29, 18, 53), (37.6, 25, 49.5), (44.8, 33.5, 44.5) };
        private const double BarWidth = 6.4, HeadWidth = 14.5, HeadTop = 47, HeadBottom = 83, Left = 2, Top = 18, Wide = 96, High = 65;

        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(nameof(Level), typeof(double), typeof(Antlers),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Antlers),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Da 0, solo punti, a 1, palchi interi.</summary>
        public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        public void Grow(double level)
        {
            if (SystemParameters.ClientAreaAnimation) BeginAnimation(LevelProperty, new DoubleAnimation(level, TimeSpan.FromMilliseconds(500)) { EasingFunction = new QuadraticEase() });
            else Level = level;
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 96 : available.Width;
            return new Size(width, Math.Min(available.Height, width * High / Wide));
        }

        protected override void OnRender(DrawingContext dc) => Draw(dc, Foreground, new Rect(RenderSize), Level);

        public static void Draw(DrawingContext dc, Brush brush, Rect area, double level = 1)
        {
            double scale = Math.Min(area.Width / Wide, area.Height / High);
            if (scale <= 0) return;
            double x = area.X + (area.Width - Wide * scale) / 2 - Left * scale, y = area.Y + (area.Height - High * scale) / 2 - Top * scale;
            void Bar(double center, double top, double bottom, double width) => dc.DrawRoundedRectangle(brush, null,
                new Rect(x + (center - width / 2) * scale, y + top * scale, width * scale, (bottom - top) * scale), width * scale / 2, width * scale / 2);
            Bar(50, HeadTop, HeadBottom, HeadWidth);
            for (int i = 0; i < Bars.Length; i++)
            {
                double grown = Math.Max(0, Math.Min(1, level * 1.6 - i * 0.15)); // prima le barre vicine alla testa
                double height = BarWidth + (Bars[i].Bottom - Bars[i].Top - BarWidth) * grown;
                Bar(50 - Bars[i].X, Bars[i].Bottom - height, Bars[i].Bottom, BarWidth);
                Bar(50 + Bars[i].X, Bars[i].Bottom - height, Bars[i].Bottom, BarWidth);
            }
        }
    }

    /// <summary>Le barre che si muovono accanto al brano in ascolto. In pausa stanno ferme.</summary>
    internal sealed class PlayingBars : FrameworkElement
    {
        private static readonly List<PlayingBars> Shown = new List<PlayingBars>();
        private static bool _playing;
        private static readonly double[] Rest = { 0.45, 0.85, 0.6, 0.3 }, Speed = { 2, 3, 2, 4 }, Shift = { 0.1, 0.55, 0.8, 0.3 };

        private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(PlayingBars),
            new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(PlayingBars),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        public PlayingBars() => IsVisibleChanged += (s, e) =>
        {
            if (IsVisible) { if (!Shown.Contains(this)) Shown.Add(this); }
            else Shown.Remove(this);
            Update();
        };

        public static void SetPlaying(bool playing)
        {
            if (_playing == playing) return;
            _playing = playing;
            foreach (var bars in Shown) bars.Update();
        }

        private void Update()
        {
            if (_playing && IsVisible && SystemParameters.ClientAreaAnimation)
            {
                var move = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(2.4)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(move, 10); // dieci passi al secondo bastano a dire "sta suonando" e quasi non costano
                BeginAnimation(PhaseProperty, move);
            }
            else BeginAnimation(PhaseProperty, null);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double phase = (double)GetValue(PhaseProperty), width = ActualWidth / 5.5, step = width * 1.5;
            for (int i = 0; i < 4; i++)
            {
                double level = phase < 0 ? Rest[i] : 0.3 + 0.7 * Math.Abs(Math.Sin(Math.PI * (phase * Speed[i] + Shift[i])));
                double height = Math.Max(width, ActualHeight * level);
                dc.DrawRoundedRectangle(Foreground, null, new Rect(i * step, ActualHeight - height, width, height), width / 2, width / 2);
            }
        }
    }
}
