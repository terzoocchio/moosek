using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Moosek.Playback;

namespace Moosek.Mac
{
    /// <summary>I tasti multimediali, le cuffie e il riquadro «In riproduzione» del Centro di Controllo.</summary>
    internal sealed unsafe class MediaKeys
    {
        private static Player? _player;
        private readonly IntPtr _library, _center;
        private string _shown = "";

        public MediaKeys(Player player)
        {
            _player = player;
            _library = NativeLibrary.Load("/System/Library/Frameworks/MediaPlayer.framework/MediaPlayer");
            IntPtr type = ObjC.NewClass(ObjC.Class("NSObject"), "MoosekKeys", 0);
            void Method(string name, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, nint> code) => ObjC.AddMethod(type, ObjC.Selector(name), (IntPtr)code, "q@:@");
            Method("play:", &Play);
            Method("pause:", &Pause);
            Method("toggle:", &Toggle);
            Method("next:", &Next);
            Method("previous:", &Previous);
            Method("seek:", &Seek);
            ObjC.Register(type);
            IntPtr target = ObjC.Send(ObjC.Send(type, "alloc"), "init"), commands = ObjC.Send(ObjC.Class("MPRemoteCommandCenter"), "sharedCommandCenter");
            foreach (var (command, method) in new[] { ("playCommand", "play:"), ("pauseCommand", "pause:"), ("togglePlayPauseCommand", "toggle:"), ("nextTrackCommand", "next:"), ("previousTrackCommand", "previous:"), ("changePlaybackPositionCommand", "seek:") })
                ObjC.Send(ObjC.Send(commands, command), "addTarget:action:", target, ObjC.Selector(method));
            _center = ObjC.Send(ObjC.Class("MPNowPlayingInfoCenter"), "defaultCenter");
            player.TrackChanged += Show;
            player.StateChanged += Show;
            player.Sought += () => { _shown = ""; Show(); };
            Show();
        }

        private static nint Do(Action<Player> action)
        {
            if (_player == null) return 200; // comando fallito
            Dispatcher.UIThread.Post(() => action(_player));
            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static nint Play(IntPtr self, IntPtr selector, IntPtr e) => Do(p => p.Play());
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static nint Pause(IntPtr self, IntPtr selector, IntPtr e) => Do(p => p.Pause());
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static nint Toggle(IntPtr self, IntPtr selector, IntPtr e) => Do(p => p.Toggle());
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static nint Next(IntPtr self, IntPtr selector, IntPtr e) => Do(p => p.Next());
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static nint Previous(IntPtr self, IntPtr selector, IntPtr e) => Do(p => p.Previous());
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static nint Seek(IntPtr self, IntPtr selector, IntPtr e)
        {
            double to = ObjC.Number(e, "positionTime");
            return Do(p => p.Seek(TimeSpan.FromSeconds(to)));
        }

        /// <summary>Che cosa suona. Il tempo lo fa scorrere macOS: basta dirgli da dove, quando cambia qualcosa.</summary>
        private void Show()
        {
            var player = _player!;
            var track = player.Current;
            string now = track == null ? "" : track.Path + "|" + track.Label + "|" + player.IsPlaying + "|" + player.Duration;
            if (now == _shown && now.Length > 0) return;
            _shown = now;
            ObjC.Pool(() =>
            {
                if (track == null) { ObjC.Send(_center, "setNowPlayingInfo:", IntPtr.Zero); ObjC.Send(_center, "setPlaybackState:", (IntPtr)3); return 0; }
                IntPtr info = ObjC.Send(ObjC.Class("NSMutableDictionary"), "dictionary");
                Put(info, "MPMediaItemPropertyTitle", track.DisplayTitle);
                Put(info, "MPMediaItemPropertyArtist", track.KnownArtist);
                Put(info, "MPMediaItemPropertyAlbumTitle", track.Album);
                Put(info, "MPMediaItemPropertyPlaybackDuration", ObjC.Number(player.Duration.TotalSeconds));
                Put(info, "MPNowPlayingInfoPropertyElapsedPlaybackTime", ObjC.Number(player.Position.TotalSeconds));
                Put(info, "MPNowPlayingInfoPropertyPlaybackRate", ObjC.Number(player.IsPlaying ? 1 : 0));
                ObjC.Send(_center, "setNowPlayingInfo:", info);
                ObjC.Send(_center, "setPlaybackState:", (IntPtr)(player.IsPlaying ? 1 : 2));
                return 0;
            });
        }

        private void Put(IntPtr info, string key, string text)
        {
            if (text.Length == 0) return;
            IntPtr value = ObjC.Text(text);
            Put(info, key, value);
            ObjC.CFRelease(value);
        }

        private void Put(IntPtr info, string key, IntPtr value) => ObjC.Send(info, "setObject:forKey:", value, Marshal.ReadIntPtr(NativeLibrary.GetExport(_library, key)));
    }
}
