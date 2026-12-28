using System;
using System.Windows;
using System.Windows.Controls;

namespace Moosek.UI
{
    /// <summary>Lo stesso oggetto in tre misure.</summary>
    internal enum SleeveShape
    {
        /// <summary>La metà sinistra della finestra: copertina in alto, comandi sotto, testo in fondo.</summary>
        Tall,
        /// <summary>Il mini-player: copertina a sinistra, comandi a destra.</summary>
        Compact,
        /// <summary>Tutta la finestra: copertina e comandi a sinistra, testo grande a destra.</summary>
        Wide
    }

    /// <summary>Dispone, nell'ordine: copertina, titolo, forma d'onda, comandi, schede, corpo (testo o coda).</summary>
    internal sealed class SleevePanel : Panel
    {
        private const double Side = 24, MinBody = 96;
        private SleeveShape _shape;
        private double _cover, _body;

        public SleeveShape Shape
        {
            get => _shape;
            set { if (_shape == value) return; _shape = value; InvalidateMeasure(); }
        }

        /// <summary>Spazio tra un pezzo e il successivo, sotto la copertina.</summary>
        private double[] Gaps => Shape == SleeveShape.Compact ? new[] { 0.0, 8, 4, 0 } : new[] { 18.0, 14, 8, 6 };

        protected override Size MeasureOverride(Size available)
        {
            double w = available.Width, h = available.Height;
            UIElement cover = InternalChildren[0], body = InternalChildren[5];
            switch (Shape)
            {
                case SleeveShape.Compact:
                    _cover = Math.Min(h, Math.Floor(w * 0.42));
                    double beside = Math.Max(0, w - _cover - 32);
                    for (int i = 1; i < 6; i++) InternalChildren[i].Measure(new Size(i < 4 ? beside : 0, h));
                    break;
                case SleeveShape.Wide:
                    double edge = Edge(w), most = Math.Floor(Math.Min(w * 0.40, 560));
                    double used = Stack(most);
                    _cover = Math.Max(120, Math.Min(most, h - used - 64));
                    if (_cover < most) Stack(_cover = Math.Max(_cover, Math.Min(most, 300))); // sotto i 300 punti i comandi non respirano
                    body.Measure(new Size(Math.Max(0, w - edge - ColumnWidth - edge * 1.4 - edge), Math.Max(0, h - 64 - 24)));
                    break;
                default:
                    double chrome = Stack(w - Side * 2);
                    double keep = h - chrome - 8 - w >= MinBody ? h - chrome - 8 - w : h >= 560 ? MinBody : 0;
                    _cover = Math.Max(0, Math.Min(w, h - chrome - 8 - keep));
                    _body = Math.Max(0, h - _cover - chrome - 8);
                    if (_body < MinBody - 1) _body = 0;
                    body.Measure(new Size(w, _body));
                    break;
            }
            cover.Measure(new Size(CoverSide(h), CoverSide(h)));
            return new Size(double.IsInfinity(w) ? 340 : w, double.IsInfinity(h) ? 760 : h);
        }

        private double ColumnWidth => Shape == SleeveShape.Wide ? Math.Max(_cover, 300) : _cover;
        private double CoverSide(double h) => Shape == SleeveShape.Wide ? Math.Max(120, Math.Min(_cover, h - StackHeight() - 48)) : _cover;
        private static double Edge(double w) => Math.Max(32, Math.Min(72, w * 0.05));

        /// <summary>Misura titolo, forma d'onda, comandi e schede a questa larghezza; restituisce l'altezza totale con gli spazi.</summary>
        private double Stack(double width)
        {
            for (int i = 1; i < 5; i++) InternalChildren[i].Measure(new Size(Math.Max(0, width), double.PositiveInfinity));
            return StackHeight();
        }

        private double StackHeight()
        {
            double total = 0;
            for (int i = 1; i < 5; i++) total += Gaps[i - 1] + InternalChildren[i].DesiredSize.Height;
            return total;
        }

        protected override Size ArrangeOverride(Size size)
        {
            double w = size.Width, h = size.Height;
            UIElement cover = InternalChildren[0], body = InternalChildren[5];
            switch (Shape)
            {
                case SleeveShape.Compact:
                    cover.Arrange(new Rect(0, 0, _cover, h));
                    double total = 0;
                    for (int i = 1; i < 4; i++) total += Gaps[i - 1] + InternalChildren[i].DesiredSize.Height;
                    Column(_cover + 16, Math.Max(0, (h - total) / 2), Math.Max(0, w - _cover - 32), 4);
                    InternalChildren[4].Arrange(default);
                    body.Arrange(default);
                    break;
                case SleeveShape.Wide:
                    double edge = Edge(w), column = ColumnWidth, side = CoverSide(h);
                    double top = Math.Max(24, (h - side - StackHeight()) / 2);
                    cover.Arrange(new Rect(edge, top, side, side));
                    Column(edge, top + side, column, 5);
                    double left = edge + column + edge * 1.4;
                    body.Arrange(new Rect(left, 64, Math.Max(0, w - left - edge), Math.Max(0, h - 64 - 24)));
                    break;
                default:
                    cover.Arrange(new Rect(Math.Round((w - _cover) / 2), 0, _cover, _cover));
                    double bottom = Column(Side, _cover, w - Side * 2, 5);
                    body.Arrange(new Rect(0, bottom + 8, w, _body));
                    break;
            }
            return size;
        }

        private double Column(double x, double y, double width, int until)
        {
            for (int i = 1; i < until; i++)
            {
                y += Gaps[i - 1];
                InternalChildren[i].Arrange(new Rect(x, y, Math.Max(0, width), InternalChildren[i].DesiredSize.Height));
                y += InternalChildren[i].DesiredSize.Height;
            }
            return y;
        }
    }
}
