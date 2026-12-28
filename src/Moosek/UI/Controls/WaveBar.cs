using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Moosek.Audio;
using Moosek.Library;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>
    /// La forma del brano, che è anche il suo cursore. Valore e massimo sono in secondi. Mentre il brano viene misurato le
    /// barre crescono dai punti; passandoci sopra si legge il momento, trascinando si salta.
    /// </summary>
    internal sealed class WaveBar : RangeBase
    {
        private const double BarWidth = 3, Pitch = 5, LowestBar = 3;
        private byte[]? _peaks;
        private float[] _from = new float[0], _to = new float[0];
        private Geometry? _bars;
        private double _pointer = -1;
        private bool _dragging;

        private static readonly DependencyProperty GrowthProperty = DependencyProperty.Register("Growth", typeof(double), typeof(WaveBar),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((WaveBar)d)._bars = null));
        public static readonly DependencyProperty RestProperty = DependencyProperty.Register(nameof(Rest), typeof(Brush), typeof(WaveBar),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Il colore di ciò che manca da ascoltare.</summary>
        public Brush Rest { get => (Brush)GetValue(RestProperty); set => SetValue(RestProperty, value); }
        /// <summary>L'utente vuole andare a questo secondo.</summary>
        public event Action<double>? Sought;

        static WaveBar()
        {
            foreach (var property in new[] { ValueProperty, MaximumProperty })
                property.OverrideMetadata(typeof(WaveBar), new FrameworkPropertyMetadata(property == MaximumProperty ? 1.0 : 0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public WaveBar()
        {
            Cursor = Cursors.Hand;
            Focusable = true;
            SmallChange = 5;
        }

        /// <summary>Il tempo che scorre non è una notizia: a chi legge lo schermo si annunciano solo i salti.</summary>
        protected override void OnValueChanged(double before, double now)
        {
            if (Math.Abs(now - before) > 1) base.OnValueChanged(before, now);
        }

        /// <summary>Le altezze da mostrare; null se non si conoscono ancora.</summary>
        public void Show(byte[]? peaks, bool animate)
        {
            _from = Heights(Growing);
            _peaks = peaks;
            _to = Target(_from.Length);
            animate &= SystemParameters.ClientAreaAnimation;
            BeginAnimation(GrowthProperty, animate ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new QuadraticEase() } : null);
            _bars = null;
            InvalidateVisual();
        }

        private double Growing => (double)GetValue(GrowthProperty);
        private float[] Target(int bars) => _peaks == null ? new float[bars] : Analysis.Resample(_peaks, bars);

        private float[] Heights(double growth)
        {
            var now = new float[_to.Length];
            for (int i = 0; i < now.Length; i++) now[i] = (float)((i < _from.Length ? _from[i] : 0) * (1 - growth) + _to[i] * growth);
            return now;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            int count = Math.Max(0, (int)((ActualWidth + Pitch - BarWidth) / Pitch));
            if (count != _to.Length) _from = _to = Target(count);
            _bars = null;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // il puntatore vale anche tra una barra e l'altra
            if (_to.Length == 0 || ActualHeight < LowestBar) return;
            double pitch = (ActualWidth - BarWidth) / Math.Max(1, _to.Length - 1);
            if (_bars == null)
            {
                var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
                using (var pen = shape.Open())
                {
                    var heights = Heights(Growing);
                    for (int i = 0; i < heights.Length; i++)
                    {
                        double height = Math.Max(LowestBar, heights[i] * ActualHeight), x = i * pitch, r = BarWidth / 2, top = ActualHeight - height + r, bottom = ActualHeight - r;
                        pen.BeginFigure(new Point(x, top), true, true);
                        pen.ArcTo(new Point(x + BarWidth, top), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                        pen.LineTo(new Point(x + BarWidth, bottom), false, false);
                        pen.ArcTo(new Point(x, bottom), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                    }
                }
                shape.Freeze();
                _bars = shape;
            }
            double ratio = _dragging ? _pointer / ActualWidth : Maximum > 0 ? Value / Maximum : 0;
            double played = Math.Max(0, Math.Min(1, ratio)) * ActualWidth;
            dc.DrawGeometry(Rest, null, _bars);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, played, ActualHeight)));
            dc.DrawGeometry(Foreground, null, _bars);
            dc.Pop();
            if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(Foreground, 2), new Rect(-4, -4, ActualWidth + 8, ActualHeight + 8), 6, 6);
            if (_pointer < 0 || Maximum <= 1) return;

            var text = new FormattedText(Text.Duration(TimeSpan.FromSeconds(_pointer / ActualWidth * Maximum)), Text.Italian, FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyle, FontWeights.SemiBold, FontStretch), 12, Background, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double wide = text.Width + 12, at = Math.Max(0, Math.Min(ActualWidth - wide, _pointer - wide / 2));
            dc.DrawRectangle(Foreground, null, new Rect(Math.Max(0, Math.Min(ActualWidth - 2, _pointer - 1)), 0, 2, ActualHeight));
            dc.DrawRoundedRectangle(Foreground, null, new Rect(at, -10, wide, 19), 4, 4);
            dc.DrawText(text, new Point(at + 6, -10 + (19 - text.Height) / 2));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _pointer = Math.Max(0, Math.Min(ActualWidth, e.GetPosition(this).X));
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (_dragging) return;
            _pointer = -1;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _dragging = CaptureMouse();
            OnMouseMove(e);
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            double at = _pointer / Math.Max(1, ActualWidth) * Maximum;
            _dragging = false;
            ReleaseMouseCapture();
            if (!IsMouseOver) _pointer = -1;
            Sought?.Invoke(at);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            _dragging = false; // Alt+Tab o altro durante il trascinamento: si lascia perdere
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double step = e.Key == Key.Right || e.Key == Key.Up ? SmallChange : e.Key == Key.Left || e.Key == Key.Down ? -SmallChange : 0;
            if (step == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
            Sought?.Invoke(Math.Max(0, Math.Min(Maximum, Value + step)));
            e.Handled = true;
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer : RangeBaseAutomationPeer
        {
            public Peer(WaveBar owner) : base(owner) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetNameCore() => "Posizione nel brano";
        }
    }
}
