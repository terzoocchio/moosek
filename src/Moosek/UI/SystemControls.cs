using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;
using Moosek.Library;
using Moosek.Tags;
using Windows.Media;
using Windows.Storage.Streams;

namespace Moosek.UI
{
    /// <summary>
    /// I comandi di Moosek fuori da Moosek: tasti multimediali di tastiera e cuffie, riquadro del volume di Windows,
    /// pulsanti sull'anteprima nella barra delle applicazioni.
    /// </summary>
    internal sealed class SystemControls
    {
        private readonly Core _core;
        private readonly Window _window;
        private readonly SystemMediaTransportControls? _media;
        private readonly ThumbButtonInfo _previous, _play, _next;
        private readonly ImageSource _playImage, _pauseImage;
        private Track? _shown;

        public SystemControls(Window window, IntPtr handle, Core core)
        {
            _core = core;
            _window = window;
            var player = core.Player;

            _playImage = Picture("Play");
            _pauseImage = Picture("Pause");
            _previous = Button(Picture("Previous"), "Brano precedente", player.Previous);
            _play = Button(_playImage, "Riproduci", player.Toggle);
            _next = Button(Picture("Next"), "Brano successivo", player.Next);
            if (FindWindow("Shell_TrayWnd", null) != IntPtr.Zero) // senza barra delle applicazioni WPF si rifiuta, con un errore
                try { window.TaskbarItemInfo = new TaskbarItemInfo { ThumbButtonInfos = new ThumbButtonInfoCollection { _previous, _play, _next } }; }
                catch (Exception e) when (e is NotImplementedException || e is COMException || e is InvalidCastException) { window.TaskbarItemInfo = null; }

            try
            {
                var factory = (IInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(SystemMediaTransportControls));
                var id = new Guid("99FA3FF4-1742-42A6-902E-087D41F965EC"); // ISystemMediaTransportControls
                _media = factory.GetForWindow(handle, ref id);
                _media.IsPlayEnabled = _media.IsPauseEnabled = _media.IsNextEnabled = _media.IsPreviousEnabled = _media.IsStopEnabled = true;
                _media.ButtonPressed += OnButton;
                _media.PlaybackPositionChangeRequested += (s, e) => { var to = e.RequestedPlaybackPosition; Post(() => player.Seek(to)); };
            }
            catch (Exception e) when (e is COMException || e is TypeLoadException || e is InvalidCastException || e is FileNotFoundException) { _media = null; } // un Windows senza questi comandi: Moosek funziona lo stesso

            player.TrackChanged += ShowTrack;
            player.StateChanged += ShowState;
            player.Sought += ShowPosition;
            ShowTrack();
        }

        private void Post(Action action) => _window.Dispatcher.BeginInvoke(action);

        private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs e)
        {
            var button = e.Button;
            Post(() =>
            {
                var player = _core.Player;
                switch (button)
                {
                    case SystemMediaTransportControlsButton.Play: if (!player.IsPlaying) player.Play(); break;
                    case SystemMediaTransportControlsButton.Pause: case SystemMediaTransportControlsButton.Stop: player.Pause(); break;
                    case SystemMediaTransportControlsButton.Next: player.Next(); break;
                    case SystemMediaTransportControlsButton.Previous: player.Previous(); break;
                }
            });
        }

        private void ShowTrack()
        {
            var track = _core.Player.Current;
            ShowState();
            if (_media == null || track == _shown) return;
            _shown = track;
            var display = _media.DisplayUpdater;
            display.ClearAll();
            if (track == null) { display.Update(); return; }
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = track.DisplayTitle;
            display.MusicProperties.Artist = track.KnownArtist;
            display.MusicProperties.AlbumTitle = track.Album;
            display.Update();
            _ = ShowCover(track);
        }

        private async Task ShowCover(Track track)
        {
            var source = CoverStore.SourceFor(track);
            if (source == null) return;
            try
            {
                var bytes = await Task.Run(() =>
                {
                    if (!(_core.Covers.Thumb(source, CoverStore.StoredSize) is BitmapSource image)) return null;
                    var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
                    encoder.Frames.Add(BitmapFrame.Create(image));
                    using var memory = new MemoryStream();
                    encoder.Save(memory);
                    return memory.ToArray();
                });
                if (bytes == null) return;
                var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(bytes.AsBuffer());
                if (_shown != track) return;
                _media!.DisplayUpdater.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
                _media.DisplayUpdater.Update();
            }
            catch (Exception e) when (e is COMException || e is IOException) { } // resta il titolo
        }

        private void ShowState()
        {
            var player = _core.Player;
            bool any = player.Current != null;
            _previous.IsEnabled = _play.IsEnabled = _next.IsEnabled = any;
            _play.ImageSource = player.IsPlaying ? _pauseImage : _playImage;
            _play.Description = player.IsPlaying ? "Pausa" : "Riproduci";
            if (_media == null) return;
            _media.PlaybackStatus = player.IsPlaying ? MediaPlaybackStatus.Playing : any ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Stopped;
            ShowPosition();
        }

        private void ShowPosition()
        {
            if (_media == null) return;
            var duration = _core.Player.Duration;
            _media.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties { StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, Position = _core.Player.Position, MaxSeekTime = duration, EndTime = duration });
        }

        private static ThumbButtonInfo Button(ImageSource image, string description, Action run)
        {
            var button = new ThumbButtonInfo { ImageSource = image, Description = description, DismissWhenClicked = false };
            button.Click += (s, e) => run();
            return button;
        }

        /// <summary>La barra delle applicazioni può essere scura anche se le finestre sono chiare.</summary>
        private static ImageSource Picture(string icon)
        {
            bool light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is int value && value != 0;
            var image = new DrawingImage(new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 256, 256))),
                    new GeometryDrawing(light ? Brushes.Black : Brushes.White, null, Icon.Find(icon))
                }
            });
            image.Freeze();
            return image;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string kind, string? title);

        [ComImport, Guid("DDB0472D-C911-4A1F-86D9-DC3D71A95F5A"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        private interface IInterop
        {
            SystemMediaTransportControls GetForWindow(IntPtr window, [In] ref Guid id);
        }
    }
}
