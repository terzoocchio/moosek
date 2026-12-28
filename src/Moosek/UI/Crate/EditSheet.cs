using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Moosek.Library;
using Moosek.Online;
using Moosek.Tags;

namespace Moosek.UI
{
    /// <summary>
    /// I dati di uno o più brani. Con più brani si scrive solo nei campi toccati. Le proposte online riempiono i campi e
    /// si possono correggere prima di salvare.
    /// </summary>
    internal sealed class EditSheet : ISheet
    {
        private sealed class Field
        {
            public TextBox Box = null!;
            public string Before = "";
            public bool Mixed;
            public bool Touched;
            public bool Changed => Touched && (Mixed || Box.Text.Trim() != Before);
        }

        private const string Different = "(valori diversi)";
        private readonly Shell _shell;
        private readonly IReadOnlyList<Track> _tracks;
        private readonly bool _single;
        private readonly DockPanel _view = new DockPanel();
        private readonly Dictionary<string, Field> _fields = new Dictionary<string, Field>();
        private readonly CoverImage _cover = new CoverImage { Width = 148, Height = 148 };
        private readonly StackPanel _found = new StackPanel(), _body = new StackPanel { Margin = new Thickness(24, 0, 24, 24) };
        private readonly TextBlock _foundText = Parts.Text("", 14, "Dim");
        private readonly Button _save, _removeCover, _online;
        private readonly bool _searchNow;
        private CancellationTokenSource _closed = new CancellationTokenSource();
        private int _choice; // l'ultima proposta scelta: le risposte per quelle di prima non contano più
        private byte[]? _newCover;
        private bool _dropCover, _saved, _filling;

        public EditSheet(Shell shell, IReadOnlyList<Track> tracks, bool search)
        {
            _shell = shell;
            _tracks = tracks;
            _single = tracks.Count == 1;
            _searchNow = search;

            var close = Parts.Button("IconButton", "Close", null, "Chiudi (Esc)", () => shell.Stage.CloseSheet());
            var top = new DockPanel { Margin = new Thickness(24, 14, 12, 14) };
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            top.Children.Add(Parts.Text(_single ? "Modifica dettagli" : "Modifica " + Text.Count(tracks.Count, "brano", "brani"), 22, strong: true));

            _save = Parts.Button("PillButton", null, "Salva", "", () => _ = Save());
            Hint.SetText(_save, "Salva (Ctrl+S)");
            var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 14, 24, 18) };
            bottom.Children.Add(_save);
            var discard = Parts.Button("QuietButton", null, "Annulla", "", () => { Discard(); shell.Stage.CloseSheet(); });
            discard.Margin = new Thickness(8, 0, 0, 0);
            bottom.Children.Add(discard);

            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            _view.Children.Add(top);
            _view.Children.Add(bottom);
            _view.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            _view.PreviewKeyDown += (s, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { _ = Save(); e.Handled = true; } };

            // Copertina
            _removeCover = Parts.Button("QuietButton", null, "Togli", "", RemoveCover);
            _online = Parts.Button("QuietButton", "Cloud", "Cerca online", "", () => _ = Search());
            var beside = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var button in new[] { Parts.Button("QuietButton", "Image", "Cambia", "", PickCover), _removeCover, _online })
            {
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.Margin = new Thickness(0, 8, 0, 0);
                beside.Children.Add(button);
            }
            var art = new DockPanel { Margin = new Thickness(0, 0, 0, 20), AllowDrop = true, Background = System.Windows.Media.Brushes.Transparent };
            art.Children.Add(_cover);
            art.Children.Add(beside);
            art.DragOver += (s, e) => { e.Effects = Picture(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            art.Drop += (s, e) => { if (Picture(e) is string file) UseFile(file); e.Handled = true; };
            _body.Children.Add(art);
            _foundText.TextWrapping = TextWrapping.Wrap;
            _foundText.Margin = new Thickness(0, 0, 0, 8);
            _foundText.Visibility = Visibility.Collapsed;
            _body.Children.Add(_foundText);
            _body.Children.Add(_found);

            // Campi
            if (_single) Add("titolo", "Titolo", t => t.Title, _tracks[0].Guess.Title);
            Add("artista", "Artista", t => t.Artist, _single ? _tracks[0].Guess.Artist : null);
            Add("album", "Album", t => t.Album);
            Add("artistaAlbum", "Artista dell'album", t => t.AlbumArtist);
            var numbers = new Grid();
            var small = new List<UIElement> { Make("anno", "Anno", t => Number(t.Year)) };
            if (_single) small.Add(Make("traccia", "Traccia", t => Number(t.Number)));
            small.Add(Make("disco", "Disco", t => Number(t.Disc)));
            for (int i = 0; i < small.Count; i++)
            {
                numbers.ColumnDefinitions.Add(new ColumnDefinition());
                if (i < small.Count - 1) numbers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                Grid.SetColumn(small[i], i * 2);
                numbers.Children.Add(small[i]);
            }
            _body.Children.Add(numbers);
            Add("genere", "Genere", t => t.Genre);
            if (_single) { AddLyrics(); AddFile(); }
            ShowCover();
            Check();
        }

        public FrameworkElement View => _view;

        public void TakeFocus()
        {
            if (_searchNow && _found.Children.Count == 0 && _foundText.Visibility != Visibility.Visible) { _ = Search(); _online.Focus(); return; }
            var first = _fields.Values.First().Box;
            first.Focus();
            first.SelectAll();
        }

        private bool IsDirty => _fields.Values.Any(f => f.Changed) || _newCover != null || _dropCover;

        /// <summary>Chiudere non chiede conferma: se qualcosa era cambiato, si può riaprire com'era.</summary>
        public void OnClosing()
        {
            if (_saved || !IsDirty) { _closed.Cancel(); return; }
            _shell.Stage.Notify(new Notice { Text = "Modifiche non salvate", Action = "Riapri", Run = () => _shell.Stage.OpenSheet(this) });
        }

        private void Discard()
        {
            _newCover = null;
            _dropCover = false;
            foreach (var field in _fields.Values) field.Touched = false;
        }

        // ---- Campi

        private void Add(string key, string label, Func<Track, string> read, string? guess = null) => _body.Children.Add(Make(key, label, read, guess));

        private FrameworkElement Make(string key, string label, Func<Track, string> read, string? guess = null)
        {
            var values = _tracks.Select(read).Distinct().Take(2).ToList();
            var field = new Field { Mixed = values.Count > 1, Before = values.Count > 1 ? "" : values[0] };
            field.Box = new TextBox { Style = Parts.Style("TextField"), Text = field.Before, Tag = field.Mixed ? Different : guess ?? "" };
            System.Windows.Automation.AutomationProperties.SetName(field.Box, label);
            field.Box.TextChanged += (s, e) =>
            {
                field.Touched = true;
                if (field.Mixed) field.Box.Tag = field.Box.Text.Length == 0 ? "Vuoto per tutti" : Different;
                Check();
            };
            _fields[key] = field;
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var name = Parts.Text(label, 13, "Dim");
            name.Margin = new Thickness(0, 0, 0, 5);
            stack.Children.Add(name);
            stack.Children.Add(field.Box);
            return stack;
        }

        private static string Number(int n) => n > 0 ? n.ToString() : "";

        /// <summary>Il testo può essere lungo e va letto dal file: si carica solo se serve.</summary>
        private void AddLyrics()
        {
            var link = new Button { Style = Parts.Style("LinkButton"), Content = "Modifica il testo della canzone", FontSize = 14, Margin = new Thickness(0, 2, 0, 14) };
            _body.Children.Add(link);
            link.Click += async (s, e) =>
            {
                link.IsEnabled = false;
                var finder = _shell.Core.Lyrics;
                string shown = await Task.Run(() => finder.Shown(_tracks[0]));
                var field = new Field { Before = shown.Replace("\r\n", "\n").Replace("\n", "\r\n").Trim() };
                field.Box = new TextBox { Style = Parts.Style("TextField"), Text = field.Before, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 8, 10, 8), Tag = "Incolla qui il testo", VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                System.Windows.Automation.AutomationProperties.SetName(field.Box, "Testo della canzone");
                field.Box.TextChanged += (a, b) => { field.Touched = true; Check(); };
                _fields["testo"] = field;
                int at = _body.Children.IndexOf(link);
                _body.Children.RemoveAt(at);
                field.Box.Margin = new Thickness(0, 0, 0, 14);
                _body.Children.Insert(at, field.Box);
                field.Box.Focus();
            };
        }

        private void AddFile()
        {
            var track = _tracks[0];
            var info = Parts.Text($"{track.Extension}, {track.DurationText}, {(track.Size / 1048576.0).ToString("0.0", Text.Italian)} MB", 13, "Dim");
            var path = Parts.Text(track.Path, 13, "Dim");
            path.TextWrapping = info.TextWrapping = TextWrapping.Wrap;
            path.Margin = new Thickness(0, 2, 0, 6);
            var show = new Button { Style = Parts.Style("LinkButton"), Content = "Mostra nella cartella", FontSize = 13 };
            show.Click += (s, e) => _shell.ShowInFolder(track);
            _body.Children.Add(info);
            _body.Children.Add(path);
            _body.Children.Add(show);
            if (TagWriter.CanWrite(track.Path)) return;
            var note = Parts.Text("In questo formato non si possono scrivere i dati: li ricorda Moosek, il file non cambia.", 13, "Dim");
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 8, 0, 0);
            _body.Children.Add(note);
        }

        private void Check() => _save.IsEnabled = !_filling && IsDirty;

        // ---- Copertina

        private void ShowCover()
        {
            bool has = _tracks.Any(t => CoverStore.SourceFor(t) != null);
            _cover.Source = _dropCover ? null : _tracks.FirstOrDefault(t => t.Cover != CoverSource.None) ?? _tracks[0];
            _cover.Image = _newCover == null ? null : CoverStore.Decode(_newCover, 296);
            // Un'immagine che sta nella cartella non è dentro i file: non c'è niente da togliere.
            _removeCover.IsEnabled = _newCover != null || !_dropCover && has && _tracks.Any(t => t.Cover == CoverSource.Embedded || t.Cover == CoverSource.Own);
        }

        private void UseCover(byte[]? image)
        {
            _newCover = image;
            _dropCover = false;
            ShowCover();
            Check();
        }

        private void RemoveCover()
        {
            if (_newCover != null) { UseCover(null); return; }
            _dropCover = true;
            ShowCover();
            Check();
        }

        private void PickCover()
        {
            var dialog = new OpenFileDialog { Title = "Scegli la copertina", Filter = "Immagini|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic", InitialDirectory = _tracks[0].Folder };
            if (dialog.ShowDialog(Window.GetWindow(_view)) == true) UseFile(dialog.FileName);
        }

        private void UseFile(string path)
        {
            byte[]? image = null;
            try { image = CoverStore.Prepare(File.ReadAllBytes(path)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            if (image != null) UseCover(image);
            else _shell.Stage.Notify(new Notice { Text = "Windows non sa leggere questa immagine", IsError = true });
        }

        private static string? Picture(DragEventArgs e) => TrackDrag.Current == null && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1 && !Audio.AudioFormats.IsAudio(files[0]) && File.Exists(files[0]) ? files[0] : null;

        // ---- Proposte online

        private async Task Search()
        {
            _online.IsEnabled = false;
            _found.Children.Clear();
            _foundText.Visibility = Visibility.Visible;
            _foundText.Text = "Cerco online";
            try
            {
                var finder = _shell.Core.Finder;
                List<Candidate> list;
                if (_single)
                {
                    // Si cerca ciò che c'è scritto adesso nei campi: se la prima ricerca non basta, si corregge e si riprova.
                    var wanted = Wanted.From(_tracks[0]);
                    if (Typed("titolo") is string title) wanted.Title = title;
                    if (Typed("artista") is string artist) wanted.Artist = artist;
                    if (Typed("album") is string album) wanted.Album = album;
                    list = await finder.Search(wanted, _closed.Token);
                }
                else
                {
                    string album = Typed("album") ?? _fields["album"].Before, artist = Typed("artistaAlbum") ?? Typed("artista") ?? _tracks[0].AlbumGroup?.Artist ?? _tracks[0].KnownArtist;
                    if (album.Length == 0) { _foundText.Text = "Questi brani hanno album diversi. Per cercarli uno per uno usa «Da sistemare»."; return; }
                    list = await finder.Covers(artist, album, _closed.Token);
                }
                _foundText.Text = list.Count == 0 ? "Nessuna proposta. Prova a correggere titolo e artista, poi cerca di nuovo." : _single ? "Scegli una proposta per riempire i campi" : "Scegli una copertina";
                foreach (var candidate in list.Take(8)) _found.Children.Add(Proposal(candidate));
                if (list.Count > 0) _found.Margin = new Thickness(-8, 0, -8, 20);
            }
            catch (OnlineException e) { _foundText.Text = e.Message; }
            catch (OperationCanceledException) { }
            finally { _online.IsEnabled = true; }
        }

        private string? Typed(string key) => _fields.TryGetValue(key, out var field) && field.Box.Text.Trim().Length > 0 ? field.Box.Text.Trim() : null;

        private UIElement Proposal(Candidate candidate)
        {
            var cover = new CoverImage { Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Parts.Text(_single ? candidate.Title : candidate.Album, 14.5, strong: true));
            texts.Children.Add(Parts.Text(string.Join(", ", new[] { candidate.Artist, _single ? candidate.Album : "", candidate.YearText, candidate.DurationText }.Where(p => p.Length > 0)), 13, "Dim"));
            var row = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
            row.Children.Add(cover);
            row.Children.Add(texts);
            var button = new Button { Style = Parts.Style("ChoiceButton"), Content = row };
            System.Windows.Automation.AutomationProperties.SetName(button, candidate.Title + ", " + candidate.Artist + ", " + candidate.Album);
            button.Click += (s, e) => _ = Use(candidate);
            _ = LoadThumb(cover, candidate);
            return button;
        }

        private async Task LoadThumb(CoverImage cover, Candidate candidate)
        {
            try
            {
                var bytes = await _shell.Core.Finder.DownloadImage(candidate.ThumbUrl.Length > 0 ? candidate.ThumbUrl : candidate.CoverUrl, _closed.Token);
                if (bytes != null) cover.Image = await Task.Run(() => CoverStore.Decode(bytes, 96));
            }
            catch (Exception e) when (e is OnlineException || e is OperationCanceledException) { }
        }

        private async Task Use(Candidate candidate)
        {
            int choice = ++_choice;
            _filling = true;
            Check();
            try
            {
                var finder = _shell.Core.Finder;
                if (_single)
                {
                    try { await finder.Complete(candidate, _closed.Token); }
                    catch (OnlineException) { } // mancheranno anno e traccia, il resto c'è
                    if (choice != _choice) return;
                    var all = candidate.Everything();
                    Put("titolo", all.Title);
                    Put("artista", all.Artist);
                    Put("album", all.Album);
                    Put("artistaAlbum", all.AlbumArtist);
                    Put("genere", all.Genre);
                    Put("anno", all.Year?.ToString());
                    Put("traccia", all.Number?.ToString());
                    Put("disco", all.Disc?.ToString());
                }
                if (candidate.CoverUrl.Length > 0 && (!_single || _dropCover || CoverStore.SourceFor(_tracks[0]) == null || _newCover != null))
                    if (await finder.DownloadImage(candidate.CoverUrl, _closed.Token) is byte[] image && choice == _choice) UseCover(image);
            }
            catch (OnlineException e) { if (choice == _choice) _shell.Stage.Notify(new Notice { Text = e.Message, IsError = true }); }
            catch (OperationCanceledException) { return; } // il foglio è stato chiuso
            if (choice != _choice) return;
            _filling = false;
            Check();
            _save.Focus();
        }

        private void Put(string key, string? value)
        {
            if (value != null && _fields.TryGetValue(key, out var field)) field.Box.Text = value;
        }

        // ---- Salvataggio

        private async Task Save()
        {
            if (!_save.IsEnabled) return;
            string? Value(string key) => _fields.TryGetValue(key, out var field) && field.Changed ? field.Box.Text.Trim() : null;
            foreach (string key in new[] { "anno", "traccia", "disco" })
                if (Value(key) is string text && text.Length > 0 && ParseNumber(text) == null)
                {
                    _fields[key].Box.Focus();
                    _fields[key].Box.SelectAll();
                    _shell.Stage.Notify(new Notice { Text = $"«{text}» non è un numero", IsError = true });
                    return;
                }
            int? Whole(string key) => Value(key) is string text ? ParseNumber(text) ?? 0 : (int?)null;
            var edits = _tracks.Select(track => (track, new TagEdit
            {
                Title = Value("titolo"), Artist = Value("artista"), Album = Value("album"), AlbumArtist = Value("artistaAlbum"), Genre = Value("genere"), Lyrics = Value("testo"),
                Year = Whole("anno"), Number = Whole("traccia"), Disc = Whole("disco"), Cover = _newCover, RemoveCover = _dropCover
            })).ToList();
            _saved = true;
            _shell.Stage.CloseSheet();
            await _shell.Save(edits, Reopen);
        }

        /// <summary>Il file non si è potuto scrivere: ciò che c'è nei campi non deve andare perso.</summary>
        private void Reopen()
        {
            _saved = false;
            _closed = new CancellationTokenSource();
            _shell.Stage.OpenSheet(this);
        }

        /// <summary>"3/12" vuol dire traccia 3; "1997-05-12" vuol dire 1997.</summary>
        internal static int? ParseNumber(string text)
        {
            string digits = new string(text.Trim().TakeWhile(char.IsDigit).ToArray());
            return digits.Length > 0 && digits.Length <= 4 && int.TryParse(digits, out int n) && (digits.Length == text.Trim().Length || !char.IsLetter(text.Trim()[digits.Length])) ? n : (int?)null;
        }
    }
}
