using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Tags;
using Track = Moosek.Library.Track;

namespace Moosek.UI
{
    /// <summary>Il marchio: la testa dell'alce con i palchi fatti di barre. Con <see cref="Level"/> i palchi crescono.</summary>
    internal sealed class Antlers : Control
    {
        // Le stesse misure di strumenti/marchio.py.
        private static readonly (double X, double Top, double Bottom)[] Bars = { (11.8, 40, 55), (20.4, 25, 55.5), (29, 18, 53), (37.6, 25, 49.5), (44.8, 33.5, 44.5) };
        private const double BarWidth = 6.4, HeadWidth = 14.5, HeadTop = 47, HeadBottom = 83, Left = 2, Top = 18, Wide = 96, High = 65;
        public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Antlers>();
        private double _level = 1;
        private Motion? _growth;

        static Antlers() => AffectsRender<Antlers>(ForegroundProperty);

        /// <summary>Da 0, solo punti, a 1, palchi interi.</summary>
        public double Level { get; private set; } = 1;
        public void Grow(double level)
        {
            if (Level == level) return;
            double from = _level;
            Level = level;
            _growth?.Stop();
            _growth = Motion.Run(500, t => { _level = from + (level - from) * t; InvalidateVisual(); });
        }

        public override void Render(DrawingContext dc) { if (GetValue(ForegroundProperty) is IBrush brush) Draw(dc, brush, new Rect(Bounds.Size), _level); }

        public static void Draw(DrawingContext dc, IBrush brush, Rect area, double level = 1)
        {
            double scale = Math.Min(area.Width / Wide, area.Height / High);
            if (scale <= 0) return;
            double x = area.X + (area.Width - Wide * scale) / 2 - Left * scale, y = area.Y + (area.Height - High * scale) / 2 - Top * scale;
            void Bar(double center, double top, double bottom, double width) => dc.DrawRectangle(brush, null, new Rect(x + (center - width / 2) * scale, y + top * scale, width * scale, (bottom - top) * scale), width * scale / 2, width * scale / 2);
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
    internal sealed class PlayingBars : Control
    {
        private static readonly List<PlayingBars> Shown = new List<PlayingBars>();
        private static readonly double[] Rest = { 0.45, 0.85, 0.6, 0.3 }, Speed = { 2, 3, 2, 4 }, Shift = { 0.1, 0.55, 0.8, 0.3 };
        private static readonly DispatcherTimer Clock = Ticking(); // dieci passi al secondo bastano a dire "sta suonando" e quasi non costano
        private static bool _playing;
        private static double _phase = -1;
        public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<PlayingBars>();

        static PlayingBars() => AffectsRender<PlayingBars>(ForegroundProperty);
        public PlayingBars() { Width = 18; Height = 16; }

        private static DispatcherTimer Ticking()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (s, e) => { _phase = (Math.Max(0, _phase) + 0.1 / 2.4) % 1; foreach (var bars in Shown) if (bars.IsEffectivelyVisible) bars.InvalidateVisual(); };
            return timer;
        }

        public static void SetPlaying(bool playing) { _playing = playing; Update(); }

        private static void Update()
        {
            bool move = _playing && Shown.Count > 0 && !Motion.Reduced.Value;
            if (move == Clock.IsEnabled) return;
            Clock.IsEnabled = move;
            if (!move) { _phase = -1; foreach (var bars in Shown) bars.InvalidateVisual(); }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Shown.Add(this); Update(); }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Shown.Remove(this); Update(); }

        public override void Render(DrawingContext dc)
        {
            double width = Bounds.Width / 5.5, step = width * 1.5;
            for (int i = 0; i < 4; i++)
            {
                double level = _phase < 0 ? Rest[i] : 0.3 + 0.7 * Math.Abs(Math.Sin(Math.PI * (_phase * Speed[i] + Shift[i])));
                double height = Math.Max(width, Bounds.Height * level);
                dc.DrawRectangle(GetValue(ForegroundProperty), null, new Rect(i * step, Bounds.Height - height, width, height), width / 2, width / 2);
            }
        }
    }

    /// <summary>
    /// La forma del brano, che è anche il suo cursore: passandoci sopra si legge il momento, trascinando si salta. Valore e
    /// massimo sono in secondi.
    /// </summary>
    internal sealed class WaveBar : Control
    {
        private const double BarWidth = 3, Pitch = 5, LowestBar = 3;
        private byte[]? _peaks;
        private float[] _from = Array.Empty<float>(), _to = Array.Empty<float>();
        private double _growth = 1, _pointer = -1, _value, _maximum = 1;
        private bool _dragging;
        private Motion? _motion;
        private readonly SolidColorBrush _none = new SolidColorBrush(Colors.Transparent);
        public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<WaveBar, IBrush?>("Ink"), RestProperty = AvaloniaProperty.Register<WaveBar, IBrush?>("Rest"), GroundProperty = AvaloniaProperty.Register<WaveBar, IBrush?>("Ground");

        /// <summary>L'utente vuole andare a questo secondo.</summary>
        public event Action<double>? Sought;

        static WaveBar() => AffectsRender<WaveBar>(InkProperty, RestProperty, GroundProperty);
        public WaveBar()
        {
            Cursor = new Cursor(StandardCursorType.Hand);
            Focusable = true;
            FocusAdorner = null;
            AutomationProperties.SetName(this, "Posizione nel brano");
            this.Tint(InkProperty, "Ink").Tint(RestProperty, "Faint").Tint(GroundProperty, "Ground");
        }

        public void Set(double value, double maximum)
        {
            if (_value == value && _maximum == maximum) return;
            (_value, _maximum) = (value, maximum);
            InvalidateVisual();
        }

        /// <summary>Le altezze da mostrare; null se non si conoscono ancora.</summary>
        public void Show(byte[]? peaks)
        {
            _from = Heights();
            _peaks = peaks;
            _to = Target(_from.Length);
            _motion?.Stop();
            _motion = Motion.Run(320, t => { _growth = t; InvalidateVisual(); });
        }

        private float[] Target(int bars) => _peaks == null ? new float[bars] : Analysis.Resample(_peaks, bars);
        private float[] Heights()
        {
            var now = new float[_to.Length];
            for (int i = 0; i < now.Length; i++) now[i] = (float)((i < _from.Length ? _from[i] : 0) * (1 - _growth) + _to[i] * _growth);
            return now;
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            int count = Math.Max(0, (int)((Bounds.Width + Pitch - BarWidth) / Pitch));
            if (count != _to.Length) _from = _to = Target(count);
        }

        public override void Render(DrawingContext dc)
        {
            double width = Bounds.Width, height = Bounds.Height;
            dc.FillRectangle(_none, new Rect(Bounds.Size)); // il puntatore vale anche tra una barra e l'altra
            if (_to.Length == 0 || height < LowestBar) return;
            IBrush? ink = GetValue(InkProperty), rest = GetValue(RestProperty);
            double pitch = (width - BarWidth) / Math.Max(1, _to.Length - 1), played = Math.Max(0, Math.Min(1, _dragging ? _pointer / width : _maximum > 0 ? _value / _maximum : 0)) * width;
            var heights = Heights();
            void Bars(IBrush? brush) { for (int i = 0; i < heights.Length; i++) { double h = Math.Max(LowestBar, heights[i] * height); dc.DrawRectangle(brush, null, new Rect(i * pitch, height - h, BarWidth, h), BarWidth / 2, BarWidth / 2); } }
            Bars(rest);
            using (dc.PushClip(new Rect(0, 0, played, height))) Bars(ink);
            if (IsFocused && _keyboard) dc.DrawRectangle(null, new Pen(ink, 2), new Rect(-4, -4, width + 8, height + 8), 6, 6);
            if (_pointer < 0 || _maximum <= 1) return;
            var text = new FormattedText(Text.Duration(TimeSpan.FromSeconds(_pointer / width * _maximum)), Text.Italian, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, FontWeight.SemiBold), 12, GetValue(GroundProperty));
            double wide = text.Width + 12, at = Math.Max(0, Math.Min(width - wide, _pointer - wide / 2));
            dc.DrawRectangle(ink, null, new Rect(Math.Max(0, Math.Min(width - 2, _pointer - 1)), 0, 2, height));
            dc.DrawRectangle(ink, null, new Rect(at, -10, wide, 19), 4, 4);
            dc.DrawText(text, new Point(at + 6, -10 + (19 - text.Height) / 2));
        }

        private bool _keyboard;
        protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); _keyboard = e.NavigationMethod != NavigationMethod.Pointer && e.NavigationMethod != NavigationMethod.Unspecified; InvalidateVisual(); }
        protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); _pointer = Math.Max(0, Math.Min(Bounds.Width, e.GetPosition(this).X)); InvalidateVisual(); }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (_dragging) return; _pointer = -1; InvalidateVisual(); }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            e.Pointer.Capture(this);
            _dragging = true;
            OnPointerMoved(e);
            e.Handled = true;
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!_dragging) return;
            double at = _pointer / Math.Max(1, Bounds.Width) * _maximum;
            _dragging = false;
            e.Pointer.Capture(null);
            if (!new Rect(Bounds.Size).Contains(e.GetPosition(this))) _pointer = -1;
            Sought?.Invoke(at);
            InvalidateVisual();
            e.Handled = true;
        }
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _dragging = false; InvalidateVisual(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            double step = e.Key == Key.Right || e.Key == Key.Up ? 5 : e.Key == Key.Left || e.Key == Key.Down ? -5 : 0;
            if (step == 0 || e.KeyModifiers != KeyModifiers.None) return;
            Sought?.Invoke(Math.Max(0, Math.Min(_maximum, _value + step)));
            e.Handled = true;
        }
    }

    /// <summary>Un cursore fatto di una linea: il volume, e in verticale le bande dell'equalizzatore.</summary>
    internal sealed class LineSlider : Control
    {
        private readonly bool _vertical;
        private readonly double _least, _most, _step;
        private double _value;
        private bool _dragging, _keyboard;
        private static readonly IBrush None = new SolidColorBrush(Colors.Transparent);
        public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<LineSlider, IBrush?>("Ink"), RestProperty = AvaloniaProperty.Register<LineSlider, IBrush?>("Rest");

        /// <summary>Lo ha spostato l'utente.</summary>
        public event Action<double>? Moved;

        static LineSlider() => AffectsRender<LineSlider>(InkProperty, RestProperty);
        public LineSlider(double least, double most, double step, bool vertical, string name)
        {
            (_least, _most, _step, _vertical) = (least, most, step, vertical);
            Focusable = true;
            FocusAdorner = null;
            Cursor = new Cursor(StandardCursorType.Hand);
            if (vertical) Width = 30; else Height = 28;
            AutomationProperties.SetName(this, name);
            this.Tint(InkProperty, vertical ? "Accent" : "Ink").Tint(RestProperty, vertical ? "Line" : "Faint");
        }

        public double Value { get => _value; set { value = Math.Max(_least, Math.Min(_most, value)); if (_value == value) return; _value = value; InvalidateVisual(); } }

        private void Move(double value)
        {
            if (_vertical) value = Math.Round(value / _step) * _step;
            double before = _value;
            Value = value;
            if (_value != before) Moved?.Invoke(_value);
        }

        public override void Render(DrawingContext dc)
        {
            const double knob = 6, line = 3;
            double length = (_vertical ? Bounds.Height : Bounds.Width) - knob * 2, across = (_vertical ? Bounds.Width : Bounds.Height) / 2;
            dc.FillRectangle(None, new Rect(Bounds.Size));
            IBrush? ink = GetValue(InkProperty), rest = GetValue(RestProperty);
            double Place(double value) => knob + (_vertical ? _most - value : value - _least) / (_most - _least) * length;
            double at = Place(_value), from = Place(_vertical ? 0 : _least);
            Rect Along(double a, double b) => _vertical ? new Rect(across - line / 2, Math.Min(a, b), line, Math.Abs(b - a)) : new Rect(Math.Min(a, b), across - line / 2, Math.Abs(b - a), line);
            dc.DrawRectangle(rest, null, Along(knob, knob + length), line / 2, line / 2);
            dc.DrawRectangle(ink, null, Along(from, at), line / 2, line / 2);
            var center = _vertical ? new Point(across, at) : new Point(at, across);
            dc.DrawEllipse(ink, null, center, knob, knob);
            if (IsFocused && _keyboard) dc.DrawEllipse(null, new Pen(ink, 2), center, knob + 4, knob + 4);
        }

        private void Follow(PointerEventArgs e)
        {
            var point = e.GetPosition(this);
            double length = Math.Max(1, (_vertical ? Bounds.Height : Bounds.Width) - 12), t = Math.Max(0, Math.Min(1, ((_vertical ? point.Y : point.X) - 6) / length));
            Move(_vertical ? _most - t * (_most - _least) : _least + t * (_most - _least));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            Focus();
            if (_vertical && e.ClickCount == 2) { Move(0); return; }
            _dragging = true;
            e.Pointer.Capture(this);
            Follow(e);
        }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_dragging) Follow(e); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); _dragging = false; e.Pointer.Capture(null); }
        protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); _keyboard = e.NavigationMethod == NavigationMethod.Tab || e.NavigationMethod == NavigationMethod.Directional; InvalidateVisual(); }
        protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyModifiers != KeyModifiers.None) return;
            double step = e.Key == Key.Up || !_vertical && e.Key == Key.Right ? _step : e.Key == Key.Down || !_vertical && e.Key == Key.Left ? -_step : 0;
            if (step == 0) return;
            _keyboard = true;
            Move(_value + step);
            e.Handled = true;
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer : ControlAutomationPeer, Avalonia.Automation.Provider.IRangeValueProvider
        {
            private readonly LineSlider _slider;
            public Peer(LineSlider owner) : base(owner) => _slider = owner;
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            public bool IsReadOnly => false;
            public double Minimum => _slider._least;
            public double Maximum => _slider._most;
            public double Value => _slider._value;
            public double SmallChange => _slider._step;
            public double LargeChange => _slider._step * 2;
            public void SetValue(double value) => _slider.Move(value);
        }
    }

    /// <summary>Carica le copertine in sottofondo, le più recenti per prime, e tiene in memoria le ultime usate.</summary>
    internal static class CoverLoader
    {
        internal sealed class Request
        {
            public string Key = "";
            public Track Source = null!;
            public int Pixels;
            public Action<Bitmap?> Done = null!;
            public volatile bool Cancelled;
        }

        private const int Workers = 3;
        private const long MaxBytes = 40L * 1024 * 1024;
        private static readonly object Gate = new object();
        private static readonly List<Request> Waiting = new List<Request>();
        private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap? Image)>> Cache = new Dictionary<string, LinkedListNode<(string, Bitmap?)>>();
        private static readonly LinkedList<(string Key, Bitmap? Image)> Recent = new LinkedList<(string, Bitmap?)>();
        private static long _bytes;
        private static int _running;
        private static CoverStore? _store;

        public static void Attach(CoverStore store) => _store = store;
        public static string KeyOf(Track source, int pixels) => (source.Cover == CoverSource.Embedded ? source.Path : source.CoverFile) + "|" + source.Modified + "|" + pixels;

        public static bool TryGet(string key, out Bitmap? image)
        {
            image = null;
            if (!Cache.TryGetValue(key, out var node)) return false;
            Recent.Remove(node);
            Recent.AddFirst(node);
            image = node.Value.Image;
            return true;
        }

        public static Request Load(string key, Track source, int pixels, Action<Bitmap?> done)
        {
            var request = new Request { Key = key, Source = source, Pixels = pixels, Done = done };
            lock (Gate)
            {
                Waiting.Add(request);
                if (_running >= Workers) return request;
                _running++;
            }
            Task.Run(Work);
            return request;
        }

        private static void Work()
        {
            while (true)
            {
                Request request;
                lock (Gate)
                {
                    Waiting.RemoveAll(r => r.Cancelled);
                    if (Waiting.Count == 0) { _running--; return; }
                    request = Waiting[Waiting.Count - 1];
                    Waiting.RemoveAt(Waiting.Count - 1);
                }
                var image = Read(request.Source, request.Pixels);
                Dispatcher.UIThread.Post(() => { Remember(request.Key, image); if (!request.Cancelled) request.Done(image); }, DispatcherPriority.Loaded);
            }
        }

        private static Bitmap? Read(Track source, int pixels)
        {
            if (_store == null) return null;
            try
            {
                if (pixels <= CoverStore.StoredSize) return _store.Thumb(source, pixels);
                var original = _store.Original(source);
                return original == null ? null : CoverStore.Decode(original, pixels);
            }
            catch (Exception) { return null; } // un'immagine rovinata non deve togliere la copertina anche alle altre
        }

        private static void Remember(string key, Bitmap? image)
        {
            if (Cache.ContainsKey(key)) return;
            Cache[key] = Recent.AddFirst((key, image));
            _bytes += Size(image);
            while (_bytes > MaxBytes && Recent.Last != null)
            {
                _bytes -= Size(Recent.Last.Value.Image);
                Cache.Remove(Recent.Last.Value.Key);
                Recent.RemoveLast();
            }
        }

        private static long Size(Bitmap? image) => image == null ? 64 : (long)image.PixelSize.Width * image.PixelSize.Height * 4;
    }

    /// <summary>La copertina di un brano o di un album, o un segnaposto se non c'è.</summary>
    internal sealed class CoverImage : Control
    {
        private static readonly HashSet<CoverImage> Live = new HashSet<CoverImage>();
        public static readonly StyledProperty<IBrush?> EmptyProperty = AvaloniaProperty.Register<CoverImage, IBrush?>("Empty"), MarkProperty = AvaloniaProperty.Register<CoverImage, IBrush?>("Mark");
        private CoverLoader.Request? _request;
        private string _key = "";
        private object? _source;
        private Bitmap? _image, _given;

        static CoverImage() => AffectsRender<CoverImage>(EmptyProperty, MarkProperty);
        public CoverImage(double side = double.NaN)
        {
            Width = Height = side;
            this.Tint(EmptyProperty, "Field").Tint(MarkProperty, "Line");
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        }

        /// <summary>Un <see cref="Track"/> o un <see cref="Album"/>.</summary>
        public object? Source { get => _source; set { if (_source == value) return; _source = value; Look(); } }
        /// <summary>Un'immagine già pronta, per esempio una proposta trovata online. Vale più di <see cref="Source"/>.</summary>
        public Bitmap? Image { get => _given; set { _given = value; InvalidateVisual(); } }

        /// <summary>Dopo una modifica: chi mostra una copertina che non è più quella la ricarica.</summary>
        public static void RefreshAll() { foreach (var cover in new List<CoverImage>(Live)) cover.Look(); }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Live.Add(this); Look(); }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Live.Remove(this); Cancel(); }
        protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); Look(); }

        public override void Render(DrawingContext dc)
        {
            var area = new Rect(Bounds.Size);
            if (area.Width < 1 || area.Height < 1) return;
            var image = _given ?? _image;
            if (image == null)
            {
                if (GetValue(EmptyProperty) is IBrush empty) dc.FillRectangle(empty, area);
                if (GetValue(MarkProperty) is IBrush mark) Antlers.Draw(dc, mark, new Rect(area.Width * 0.26, area.Height * 0.26, area.Width * 0.48, area.Height * 0.48));
                return;
            }
            // Le copertine rettangolari riempiono il quadrato: si taglia ciò che avanza ai lati.
            double w = image.Size.Width, h = image.Size.Height, side = Math.Min(w / area.Width, h / area.Height), cw = area.Width * side, ch = area.Height * side;
            dc.DrawImage(image, new Rect((w - cw) / 2, (h - ch) / 2, cw, ch), area);
        }

        private void Look()
        {
            if (this.GetVisualRoot() == null || Bounds.Width < 1) return; // si carica solo ciò che si vede
            var track = _source is Album album ? album.CoverTrack : _source as Track;
            var source = track == null ? null : CoverStore.SourceFor(track);
            if (source == null) { Cancel(); _key = ""; Put(null); return; }
            int pixels = (int)Math.Ceiling(Bounds.Width * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
            string key = CoverLoader.KeyOf(source, pixels);
            if (key == _key) return;
            Cancel();
            _key = key;
            if (CoverLoader.TryGet(key, out var ready)) { Put(ready); return; }
            Put(null);
            _request = CoverLoader.Load(key, source, pixels, image => { _request = null; Put(image); });
        }

        private void Put(Bitmap? image) { if (_image == image) return; _image = image; InvalidateVisual(); }

        private void Cancel()
        {
            if (_request == null) return;
            _request.Cancelled = true;
            _request = null;
            _key = "";
        }
    }
}
