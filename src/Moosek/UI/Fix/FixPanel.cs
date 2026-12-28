using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moosek.UI
{
    internal enum FixSlot { Tick, Picture, Before, Found, After, State, Action, More, Lines }

    /// <summary>
    /// Dispone una riga di "Da sistemare": com'è adesso a sinistra, come sarebbe a destra, e sotto i particolari. Se lo spazio è
    /// poco, una cosa sotto l'altra.
    /// </summary>
    internal sealed class FixPanel : Panel
    {
        private const double PictureWidth = 60, StateWidth = 104, MoreWidth = 36, Gap = 16, Both = 600, Line = 40;

        public static readonly DependencyProperty SlotProperty = DependencyProperty.RegisterAttached("Slot", typeof(FixSlot), typeof(FixPanel), new PropertyMetadata(FixSlot.Before));
        public static FixSlot GetSlot(DependencyObject d) => (FixSlot)d.GetValue(SlotProperty);
        public static void SetSlot(DependencyObject d, FixSlot value) => d.SetValue(SlotProperty, value);

        public static readonly DependencyProperty ActionWidthProperty = DependencyProperty.Register(nameof(ActionWidth), typeof(double), typeof(FixPanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
        public double ActionWidth { get => (double)GetValue(ActionWidthProperty); set => SetValue(ActionWidthProperty, value); }

        /// <summary>Vale per tutta la lista: se non c'è niente da spuntare, la colonna delle spunte non occupa posto.</summary>
        public static readonly DependencyProperty HasTicksProperty = DependencyProperty.RegisterAttached("HasTicks", typeof(bool), typeof(FixPanel), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
        public static bool GetHasTicks(DependencyObject d) => (bool)d.GetValue(HasTicksProperty);
        public static void SetHasTicks(DependencyObject d, bool value) => d.SetValue(HasTicksProperty, value);

        private readonly Dictionary<FixSlot, UIElement> _parts = new Dictionary<FixSlot, UIElement>();
        private double _head;

        /// <summary>Una cosa sotto l'altra.</summary>
        public bool IsStacked { get; private set; }
        /// <summary>Dove comincia la seconda colonna, contando dall'inizio della prima.</summary>
        public double Second { get; private set; }
        private double _column;

        private double Room(FixSlot slot, double width) => _parts.TryGetValue(slot, out var part) && part.Visibility != Visibility.Collapsed ? width : 0;
        private double TickWidth => GetHasTicks(this) ? 32 : 0;
        private double Left => TickWidth + Room(FixSlot.Picture, PictureWidth);

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement child in InternalChildren) _parts[GetSlot(child)] = child;
            double width = double.IsInfinity(available.Width) ? 760 : available.Width, more = Room(FixSlot.More, MoreWidth);
            IsStacked = width < Both;
            _column = IsStacked
                ? Math.Max(0, width - Left - Math.Max(Room(FixSlot.State, StateWidth), Room(FixSlot.Action, ActionWidth) + more))
                : Math.Max(0, (width - Left - Room(FixSlot.Found, PictureWidth) - Room(FixSlot.State, StateWidth) - Room(FixSlot.Action, ActionWidth) - more) / 2);
            Second = IsStacked ? 0 : _column + Room(FixSlot.Found, PictureWidth);
            _head = (Room(FixSlot.Picture, 64) > 0 ? 64 : 52) + (IsStacked ? Room(FixSlot.After, Line) : 0);
            double height = _head;
            foreach (var part in _parts)
                if (part.Key == FixSlot.Before || part.Key == FixSlot.After) part.Value.Measure(new Size(Math.Max(0, _column - Gap), Line));
                else if (part.Key == FixSlot.Lines)
                {
                    part.Value.Measure(new Size(Math.Max(0, width - Left), double.PositiveInfinity));
                    if (part.Value.DesiredSize.Height > 0) height += part.Value.DesiredSize.Height + 12;
                }
                else part.Value.Measure(new Size(part.Key == FixSlot.State ? StateWidth - 8 : part.Key == FixSlot.Action ? ActionWidth : 48, 64));
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double right = size.Width, more = Room(FixSlot.More, MoreWidth), action = Room(FixSlot.Action, ActionWidth), first = IsStacked ? _head - Room(FixSlot.After, Line) : _head;
            double second = IsStacked ? Line : first, below = IsStacked ? first - (first - Line) / 2 : 0; // impilate, le due coppie di righe si toccano quasi
            foreach (var part in _parts)
                switch (part.Key)
                {
                    case FixSlot.Tick: Put(part.Value, 0, 0, TickWidth, first); break;
                    case FixSlot.Picture: Put(part.Value, TickWidth, 0, PictureWidth, first); break;
                    case FixSlot.Before: Put(part.Value, Left, 0, _column - Gap, first); break;
                    case FixSlot.Found: Put(part.Value, IsStacked ? TickWidth : Left + _column, 0, PictureWidth, first); break; // impilate, prende il posto di quella che manca
                    case FixSlot.After: Put(part.Value, Left + Second, below, _column - Gap, second); break;
                    case FixSlot.State: Put(part.Value, IsStacked ? right - StateWidth : Left + Second + _column, below, StateWidth - 8, second); break;
                    case FixSlot.Action: Put(part.Value, right - more - action, 0, action, first); break;
                    case FixSlot.More: Put(part.Value, right - more, 0, more, first); break;
                    case FixSlot.Lines: Put(part.Value, Left, _head, size.Width - Left, Math.Max(0, size.Height - _head - 12)); break;
                }
            return size;
        }

        private static void Put(UIElement part, double x, double y, double width, double height) => part.Arrange(new Rect(x, y, Math.Max(0, width), Math.Max(0, height)));
    }

    /// <summary>Un particolare: prima e dopo, nelle stesse colonne della riga a cui appartiene.</summary>
    internal sealed class FixLinePanel : Panel
    {
        private const double Gap = 16;

        private (bool Stacked, double Second) Columns()
        {
            for (DependencyObject? up = this; up != null; up = VisualTreeHelper.GetParent(up)) if (up is FixPanel row) return (row.IsStacked, row.Second);
            return (true, 0);
        }

        protected override Size MeasureOverride(Size available)
        {
            var (stacked, second) = Columns();
            UIElement before = InternalChildren[0], after = InternalChildren[1];
            before.Measure(new Size(stacked ? available.Width : Math.Max(0, second - Gap), double.PositiveInfinity));
            after.Measure(new Size(Math.Max(0, available.Width - second), double.PositiveInfinity));
            return new Size(available.Width, 5 + (stacked ? before.DesiredSize.Height + after.DesiredSize.Height : Math.Max(before.DesiredSize.Height, after.DesiredSize.Height)));
        }

        protected override Size ArrangeOverride(Size size)
        {
            var (stacked, second) = Columns();
            UIElement before = InternalChildren[0], after = InternalChildren[1];
            before.Arrange(new Rect(0, 0, stacked ? size.Width : Math.Max(0, second - Gap), before.DesiredSize.Height));
            after.Arrange(new Rect(second, stacked ? before.DesiredSize.Height : 0, Math.Max(0, size.Width - second), after.DesiredSize.Height));
            return size;
        }
    }
}
