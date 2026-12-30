using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moosek.Library;
using Moosek.Tags;

namespace Moosek.UI
{
    /// <summary>
    /// Carica le copertine in sottofondo, le più recenti per prime: scorrendo veloci contano quelle sotto gli occhi,
    /// non quelle già passate. Tiene in memoria le ultime usate.
    /// </summary>
    internal static class CoverLoader
    {
        internal sealed class Request
        {
            public string Key = "";
            public Track Source = null!;
            public int Pixels;
            public Action<BitmapSource?> Done = null!;
            public volatile bool Cancelled;
        }

        private const int Workers = 3;
        private const long MaxBytes = 40L * 1024 * 1024;
        private static readonly object Gate = new object();
        private static readonly List<Request> Waiting = new List<Request>();
        private static readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource? Image)>> Cache = new Dictionary<string, LinkedListNode<(string, BitmapSource?)>>();
        private static readonly LinkedList<(string Key, BitmapSource? Image)> Recent = new LinkedList<(string, BitmapSource?)>();
        private static long _bytes;
        private static int _running;
        private static CoverStore? _store;

        public static void Attach(CoverStore store) { _store = store; }

        /// <summary>Senza toccare il disco: si chiama a ogni riga che entra nello schermo.</summary>
        public static string KeyOf(Track source, int pixels) =>
            (source.Cover == CoverSource.Embedded ? source.Path : source.CoverFile) + "|" + source.Modified + "|" + pixels;

        public static bool TryGet(string key, out BitmapSource? image)
        {
            image = null;
            if (!Cache.TryGetValue(key, out var node)) return false;
            Recent.Remove(node);
            Recent.AddFirst(node);
            image = node.Value.Image;
            return true;
        }

        public static Request Load(string key, Track source, int pixels, Action<BitmapSource?> done)
        {
            var request = new Request { Key = key, Source = source, Pixels = pixels, Done = done };
            var dispatcher = Dispatcher.CurrentDispatcher;
            lock (Gate)
            {
                Waiting.Add(request);
                if (_running >= Workers) return request;
                _running++;
            }
            Task.Run(() => Work(dispatcher));
            return request;
        }

        private static void Work(Dispatcher dispatcher)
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
                dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    Remember(request.Key, image);
                    if (!request.Cancelled) request.Done(image);
                }));
            }
        }

        private static BitmapSource? Read(Track source, int pixels)
        {
            if (_store == null) return null;
            try
            {
                if (pixels <= CoverStore.StoredSize) return _store.Thumb(source, pixels);
                var original = _store.Original(source);
                return original == null ? null : CoverStore.Decode(original, pixels);
            }
            catch (Exception) { return null; } // un'immagine rovinata o gigantesca non deve togliere la copertina anche alle altre
        }

        private static void Remember(string key, BitmapSource? image)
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

        private static long Size(BitmapSource? image) => image == null ? 64 : (long)image.PixelWidth * image.PixelHeight * 4;
    }

    /// <summary>La copertina di un brano o di un album, o un segnaposto se non c'è.</summary>
    internal sealed class CoverImage : FrameworkElement
    {
        private static readonly List<WeakReference<CoverImage>> Live = new List<WeakReference<CoverImage>>();
        private CoverLoader.Request? _request;
        private string _key = "";
        private BitmapSource? _image;

        /// <summary>Un <see cref="Track"/>, un <see cref="Album"/>, o un'immagine già pronta.</summary>
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(object), typeof(CoverImage),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>Un'immagine già pronta, per esempio una proposta trovata online. Vale più di <see cref="Source"/>.</summary>
        public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(nameof(Image), typeof(BitmapSource), typeof(CoverImage),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty EmptyProperty = DependencyProperty.Register(nameof(Empty), typeof(Brush), typeof(CoverImage),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(nameof(Mark), typeof(Brush), typeof(CoverImage),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public object? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
        public BitmapSource? Image { get => (BitmapSource?)GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
        /// <summary>Il fondo del segnaposto.</summary>
        public Brush? Empty { get => (Brush?)GetValue(EmptyProperty); set => SetValue(EmptyProperty, value); }
        /// <summary>Il marchio sul segnaposto.</summary>
        public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

        public CoverImage()
        {
            SetResourceReference(EmptyProperty, "Field");
            SetResourceReference(MarkProperty, "Line");
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            var self = new WeakReference<CoverImage>(this);
            Loaded += (s, e) => { if (!Live.Contains(self)) Live.Add(self); };
            Unloaded += (s, e) => { Live.Remove(self); _request = Cancel(); };
        }

        /// <summary>Dopo una modifica: chi mostra una copertina che non è più quella la ricarica.</summary>
        public static void RefreshAll()
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var weak in Live) if (weak.TryGetTarget(out var cover)) cover.InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            if (area.Width < 1 || area.Height < 1) return;
            var image = Image ?? Source as BitmapSource ?? Fetch();
            if (image == null)
            {
                dc.DrawRectangle(Empty, null, area);
                if (Mark != null) Antlers.Draw(dc, Mark, new Rect(area.Width * 0.26, area.Height * 0.26, area.Width * 0.48, area.Height * 0.48));
                return;
            }
            // Le copertine rettangolari riempiono il quadrato: si taglia ciò che avanza ai lati.
            double scale = Math.Max(area.Width / image.PixelWidth, area.Height / image.PixelHeight);
            double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
            if (w > area.Width + 0.5 || h > area.Height + 0.5)
            {
                dc.PushClip(new RectangleGeometry(area));
                dc.DrawImage(image, new Rect((area.Width - w) / 2, (area.Height - h) / 2, w, h));
                dc.Pop();
            }
            else dc.DrawImage(image, area);
        }

        private BitmapSource? Fetch()
        {
            var track = Source is Album album ? album.CoverTrack : Source as Track;
            var source = track == null ? null : CoverStore.SourceFor(track);
            if (source == null) { _request = Cancel(); _key = ""; return _image = null; }

            int pixels = (int)Math.Ceiling(ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX);
            string key = CoverLoader.KeyOf(source, pixels);
            if (key == _key) return _image;
            _request = Cancel();
            _key = key;
            if (CoverLoader.TryGet(key, out _image)) return _image;
            _image = null;
            _request = CoverLoader.Load(key, source, pixels, image => { _image = image; _request = null; if (image != null) InvalidateVisual(); });
            return null;
        }

        private CoverLoader.Request? Cancel()
        {
            if (_request != null) { _request.Cancelled = true; _key = ""; }
            return null;
        }
    }
}
