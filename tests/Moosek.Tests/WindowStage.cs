using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Moosek.Audio;
using Moosek.Library;
using Moosek.Playback;
using Moosek.Tags;
using Moosek.UI;
using Xunit;
using static Moosek.Tests.Hands;
using Track = Moosek.Library.Track;

namespace Moosek.Tests
{
    /// <summary>Il thread dell'interfaccia. WPF ammette una sola Application per processo, quindi tutte le prove usano questo.</summary>
    public sealed class UiThread : IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private string? _stuck;
        private Exception? _unhandled;
        /// <summary>Gli errori che WPF scrive nella traccia invece di segnalare: collegamenti ai dati sbagliati, risorse mancanti.</summary>
        internal readonly List<string> Traces = new List<string>();

        public UiThread()
        {
            Dispatcher? dispatcher = null;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                HideFromUser();
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                PresentationTraceSources.Refresh();
                foreach (var source in new[] { PresentationTraceSources.DataBindingSource, PresentationTraceSources.ResourceDictionarySource })
                {
                    source.Listeners.Add(new Listener(Traces));
                    source.Switch.Level = SourceLevels.Warning;
                }
                var app = Program.CreateApplication();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.DispatcherUnhandledException += (s, e) => { _unhandled ??= e.Exception; e.Handled = true; };
                dispatcher = app.Dispatcher;
                ready.Set();
                app.Run();
            }) { IsBackground = true };
            _thread.Start();
            ready.Wait();
            _dispatcher = dispatcher!;
        }

        /// <summary>
        /// Le finestre delle prove si aprono su un desktop a parte: chi sta usando il PC non le vede e non perde ciò che scrive.
        /// Il thread diventa STA solo dopo, perché da quel momento ha già una finestra e il desktop non si può più cambiare.
        /// </summary>
        private static void HideFromUser()
        {
            var desktop = CreateDesktop("Moosek-prove", IntPtr.Zero, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new System.ComponentModel.Win32Exception();
            Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
            Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        /// <summary>Esegue una prova nel thread dell'interfaccia. Un errore non gestito in un comando la fa fallire.</summary>
        internal void Run(Func<Task> test, int seconds = 90)
        {
            if (_stuck != null) throw new InvalidOperationException("Una prova di prima ha bloccato l'interfaccia: " + _stuck);
            var task = _dispatcher.InvokeAsync(test).Task.Unwrap();
            if (!((IAsyncResult)task).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(seconds)))
            {
                string where = WhereItIs();
                if (!_dispatcher.InvokeAsync(() => { }, DispatcherPriority.Send).Task.Wait(2000)) _stuck = test.Method.Name;
                throw new TimeoutException("La prova non è finita in tempo. " + (_stuck == null ? "L'interfaccia risponde ancora." : "L'interfaccia è ferma qui:" + Environment.NewLine + where));
            }
            var unhandled = Interlocked.Exchange(ref _unhandled, null);
            if (unhandled != null) ExceptionDispatchInfo.Capture(unhandled).Throw();
            task.GetAwaiter().GetResult();
        }

        /// <summary>A che punto è il thread dell'interfaccia: serve a capire una prova che non finisce.</summary>
        private string WhereItIs()
        {
#pragma warning disable CS0618 // fermare un thread per guardarlo è sconsigliato, ma qui la prova è già fallita
            _thread.Suspend();
            try { return new StackTrace(_thread, true).ToString(); }
            catch (Exception e) { return e.Message; }
            finally { _thread.Resume(); }
#pragma warning restore CS0618
        }

        public void Dispose() => _dispatcher.InvokeShutdown();

        private sealed class Listener : TraceListener
        {
            private readonly List<string> _lines;
            public Listener(List<string> lines) => _lines = lines;
            public override void Write(string message) { }
            public override void WriteLine(string message) { lock (_lines) _lines.Add(message); }
        }
    }

    [CollectionDefinition("finestra")]
    public sealed class WindowCollection : ICollectionFixture<UiThread> { }

    /// <summary>La finestra vera, con file veri in una cartella temporanea, senza scheda sonora e senza internet.</summary>
    public abstract class WindowCase : IDisposable
    {
        private readonly UiThread _ui;
        private Core? _core;
        private MainWindow? _window;
        private FakeBin? _bin;
        private int _catalogSeen;

        protected WindowCase(UiThread ui)
        {
            _ui = ui;
            Music = Directory.CreateDirectory(Temp.File("Musica")).FullName;
            AppPaths.UseFolder(Temp.File("profilo"));
        }

        public virtual void Dispose()
        {
            _ui.Run(async () => { Close(); await Settle(); }); // ciò che resta in sospeso si vede adesso, non nella prova dopo
            Temp.Dispose();
        }

        private protected TempFolder Temp { get; } = new TempFolder();
        private protected FakeWeb Net { get; } = new FakeWeb();
        /// <summary>Un Cestino finto: quello vero dell'utente non si tocca.</summary>
        private protected FakeBin Bin => _bin ??= new FakeBin(Temp.File("cestino"));
        protected string Music { get; }
        private protected List<string> Traces => _ui.Traces;
        private protected Core Core => _core!;
        private protected MainWindow Window => _window!;
        private protected CrateView Crate => _window!.Crate;
        private protected SleeveView Sleeve => _window!.Sleeve;
        private protected Shell Shell => Field<Shell>(Window, "_shell");
        private protected Player Player => _core!.Player;
        private protected LibraryService Library => _core!.Library;
        private protected FixPart Fix => ((FixPage)Crate.Page).Part;
        private protected TrackList List => Field<TrackList>(Crate.Page, "_list");
        private protected Toast Toast => Crate.IsVisible ? Crate.Notifications : Sleeve.Notifications;
        protected string Notice => TextOf(Field<TextBlock>(Toast, "_text"));

        protected void Run(Func<Task> test) => _ui.Run(test);

        protected string Song(string relative, string title = "", string artist = "", string album = "", string sample = "tono.mp3")
        {
            string path = Path.Combine(Music, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Signal.Sample(sample), path);
            if (title.Length + artist.Length + album.Length > 0) TagWriter.Write(path, new TagEdit { Title = title, Artist = artist, Album = album, Genre = "Rock", Year = 2001 }); // completi: chi vuole un buco se lo fa
            return path;
        }

        /// <summary>Apre Moosek, o lo riapre com'era stato lasciato.</summary>
        private protected async Task Open(int songs, double width = 1180, double height = 760, Action<MainWindow>? before = null)
        {
            Show(core =>
            {
                core.Settings.Folders = new List<string> { Music };
                (core.Settings.WindowWidth, core.Settings.WindowHeight, core.Settings.Theme) = (width, height, "chiaro");
            }, before);
            await Until(() => Library.IsLoaded && Library.ScansCompleted > 0 && Library.Tracks.Count == songs && Library.Catalog.Albums.Sum(a => a.Tracks.Count) == Library.Tracks.Count(t => t.Album.Length > 0), songs + " brani in libreria");
            await Settle();
        }

        /// <param name="first">Che cosa preparare quando il profilo è nuovo.</param>
        /// <param name="before">Che cosa fare alla finestra prima che si veda.</param>
        private protected void Show(Action<Core> first, Action<MainWindow>? before = null)
        {
            bool isNew = !File.Exists(AppPaths.Settings);
            _core = new Core(a => Application.Current.Dispatcher.BeginInvoke(a), new AudioEngine(rate => new SilentOutput(rate)), Net, Bin);
            _catalogSeen = 0;
            LibraryService library = _core.Library; // può avvisare ancora una volta dopo che Moosek è stato chiuso
            library.Changed += () => _catalogSeen = Field<int>(library, "_catalogVersion");
            if (isNew) first(_core);
            _core.Start();
            _window = new MainWindow(_core) { ShowInTaskbar = false };
            before?.Invoke(_window);
            _window.Show();
        }

        /// <summary>Aspetta che una cosa sia vera, e che la finestra l'abbia disegnata.</summary>
        private protected static async Task Until(Func<bool> condition, string what, double seconds = 30)
        {
            await Hands.Until(condition, what, seconds);
            await Hands.Settle();
        }

        /// <summary>Lascia finire tutto: prima il catalogo, che si rifà fuori dall'interfaccia, poi la finestra.</summary>
        private protected async Task Settle()
        {
            if (_core != null) await Until(() => _core == null || _catalogSeen == Field<int>(Library, "_catalogVersion"), "catalogo pronto");
            else await Hands.Settle();
        }

        private protected void Close()
        {
            _window?.Close();
            _core?.Dispose();
            _window = null;
            _core = null;
        }

        private protected Track Find(string title) => Library.Tracks.Single(t => t.DisplayTitle == title);
        private protected static string[] Titles(TrackList list) => list.Rows.OfType<TrackRow>().Select(r => r.Track.DisplayTitle).ToArray();
        protected static string TitleInFile(string path) { var track = new Track(path); TagReader.Fill(track); return track.Title; }
    }

    /// <summary>Un'uscita muta che consuma i campioni in tempo reale, come una scheda sonora.</summary>
    internal sealed class SilentOutput : IAudioOutput
    {
        private readonly Stopwatch _clock = new Stopwatch();
        private long _written, _base;
        public SilentOutput(int rate) { SampleRate = rate; BufferFrames = rate; }
        public int SampleRate { get; }
        public int BufferFrames { get; }
        public string DeviceId => "";
        private long Played => Math.Min(_written, _base + (long)(_clock.Elapsed.TotalSeconds * SampleRate));
        public int QueuedFrames => (int)(_written - Played);
        public void Write(float[] stereo, int frames)
        {
            if (QueuedFrames == 0) { _base = _written; if (_clock.IsRunning) _clock.Restart(); }
            _written += frames;
        }
        public void Start() => _clock.Start();
        public void Stop() { _base = Played; _clock.Reset(); }
        public void Clear() => _base = _written;
        public void SetGain(float gain) { }
        public void Dispose() { }
    }

    /// <summary>Un dito sullo schermo. Per WPF non fa differenza da dove arrivano i tocchi.</summary>
    internal sealed class Finger : TouchDevice
    {
        private readonly UIElement _root;
        private Point _at;
        private TouchAction _action;

        public Finger(UIElement root) : base(4711)
        {
            _root = root;
            SetActiveSource(PresentationSource.FromVisual(root));
        }

        /// <summary>Appoggia, trascina e solleva.</summary>
        public async Task Swipe(Point from, Vector by)
        {
            (_at, _action) = (from, TouchAction.Down);
            Activate();
            ReportDown();
            _action = TouchAction.Move;
            for (int step = 1; step <= 12; step++)
            {
                await Task.Delay(16);
                _at = from + by * step / 12;
                ReportMove();
            }
            await Task.Delay(120); // si ferma prima di sollevarsi: niente slancio
            ReportMove();
            _action = TouchAction.Up;
            ReportUp();
            Deactivate();
        }

        public override TouchPoint GetTouchPoint(IInputElement? relativeTo)
        {
            var at = relativeTo is UIElement element ? _root.TranslatePoint(_at, element) : _at;
            return new TouchPoint(this, at, new Rect(at, new Size(8, 8)), _action);
        }

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement? relativeTo) => new TouchPointCollection { GetTouchPoint(relativeTo) };
    }

    /// <summary>Cercare, premere e aspettare, come farebbe chi usa Moosek.</summary>
    internal static class Hands
    {
        public static async Task Until(Func<bool> condition, string what, double seconds = 30)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Mai successo: " + what);
                await Task.Delay(15);
            }
        }

        /// <summary>Lascia finire disposizione, collegamenti e disegno.</summary>
        public static async Task Settle() => await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        public static T Field<T>(object owner, string name)
        {
            for (var type = owner.GetType(); type != null; type = type.BaseType)
                if (type.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance) is FieldInfo field) return (T)field.GetValue(owner);
            throw new MissingFieldException(owner.GetType().Name, name);
        }

        public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found) yield return found;
                foreach (var inner in All<T>(child)) yield return inner;
            }
        }

        public static string TextOf(DependencyObject element) => element is TextBlock block ? block.Text : element is ContentControl control && control.Content is string text ? text : string.Join(" ", All<TextBlock>(element).Select(t => t.Text)).Trim();

        /// <summary>Preme il pulsante con questa scritta.</summary>
        public static void Click(DependencyObject inside, string text)
        {
            var button = All<ButtonBase>(inside).FirstOrDefault(b => b.IsVisible && TextOf(b) == text) ?? throw new Xunit.Sdk.XunitException("Non c'è nessun pulsante «" + text + "»");
            Assert.True(button.IsEnabled, "«" + text + "» è spento");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        }

        public static TextBox Box(DependencyObject inside, string name) =>
            All<TextBox>(inside).FirstOrDefault(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == name) ?? throw new Xunit.Sdk.XunitException("Non c'è nessun campo «" + name + "»");

        /// <summary>Preme un tasto tenendo giù Ctrl o Maiusc. Lo stato della tastiera cambia solo per questo thread.</summary>
        public static void Press(ModifierKeys with, Key key, UIElement? on = null)
        {
            var before = new byte[256];
            GetKeyboardState(before);
            var held = (byte[])before.Clone();
            if ((with & ModifierKeys.Control) != 0) held[0x11] = held[0xA2] = 0x80; // VK_CONTROL, VK_LCONTROL
            if ((with & ModifierKeys.Shift) != 0) held[0x10] = held[0xA0] = 0x80;   // VK_SHIFT, VK_LSHIFT
            SetKeyboardState(held);
            try
            {
                Assert.Equal(with, Keyboard.Modifiers);
                Press(key, on);
            }
            finally { SetKeyboardState(before); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] keys);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);

        public static void Press(Key key, UIElement? on = null)
        {
            var target = on ?? Keyboard.FocusedElement as UIElement ?? throw new Xunit.Sdk.XunitException("Nessuno ha il fuoco della tastiera");
            var source = PresentationSource.FromVisual(target);
            foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = routed };
                target.RaiseEvent(e);
                if (e.Handled) return;
            }
        }

        public static void Type(string text, IInputElement? on = null) => TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, on ?? Keyboard.FocusedElement, text));
    }
}
