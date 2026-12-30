using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Moosek.Library;
using Moosek.Online;
using Moosek.Tags;
using Track = Moosek.Library.Track;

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
            public bool Mixed, Touched;
            public string Now => Box.Text ?? "";
            public bool Changed => Touched && (Mixed || Now.Trim() != Before);
        }

        private const string Different = "(valori diversi)";
        private readonly Shell _shell;
        private readonly IReadOnlyList<Track> _tracks;
        private readonly bool _single, _searchNow;
        private readonly DockPanel _view = new DockPanel();
        private readonly Dictionary<string, Field> _fields = new Dictionary<string, Field>();
        private readonly CoverImage _cover = new CoverImage(148);
        private readonly StackPanel _found = new StackPanel(), _body = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        private readonly TextBlock _foundText = Kit.Text("", 14, "Dim", wrap: true).At(0, 0, 0, 8);
        private readonly Button _save, _removeCover, _online;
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
            _save = Kit.Button("PillButton", null, "Salva", "Salva (⌘S)", () => _ = Save());
            var discard = Kit.Button("QuietButton", null, "Annulla", "", () => { Discard(); shell.Stage.CloseSheet(); }).At(8);
            SheetFrame.Build(_view, shell, _single ? "Modifica dettagli" : "Modifica " + Text.Count(tracks.Count, "brano", "brani"), _body, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 14, 24, 18) }.Fill(_save, discard)).Focusable = false;
            _view.AddHandler(InputElement.KeyDownEvent, (s, e) => { if (e.KeyModifiers == KeyModifiers.Meta && (e.Key == Key.S || e.Key == Key.Enter)) { _ = Save(); e.Handled = true; } }, RoutingStrategies.Tunnel);

            // Copertina
            _removeCover = Kit.Button("QuietButton", null, "Togli", "", RemoveCover);
            _online = Kit.Button("QuietButton", "Cloud", "Cerca online", "", () => _ = Search());
            var beside = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom }.Fill(Kit.Button("QuietButton", "Image", "Cambia", "", () => _ = PickCover()), _removeCover, _online);
            foreach (var button in beside.Children) { button.HorizontalAlignment = HorizontalAlignment.Left; button.Margin = new Thickness(0, 8, 0, 0); }
            _foundText.IsVisible = false;
            _body.Fill(new DockPanel { Margin = new Thickness(0, 0, 0, 20) }.Fill(_cover.Dock(Dock.Left), beside), _foundText, _found);

            // Campi
            if (_single) Add("titolo", "Titolo", t => t.Title, _tracks[0].Guess.Title);
            Add("artista", "Artista", t => t.Artist, _single ? _tracks[0].Guess.Artist : null);
            Add("album", "Album", t => t.Album);
            Add("artistaAlbum", "Artista dell'album", t => t.AlbumArtist);
            var small = new List<Control> { Make("anno", "Anno", t => Number(t.Year)) };
            if (_single) small.Add(Make("traccia", "Traccia", t => Number(t.Number)));
            small.Add(Make("disco", "Disco", t => Number(t.Disc)));
            var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",12,", small.Select(s => "*"))) };
            for (int i = 0; i < small.Count; i++) numbers.Children.Add(small[i].Cell(0, i * 2));
            _body.Children.Add(numbers);
            Add("genere", "Genere", t => t.Genre);
            if (_single) { AddLyrics(); AddFile(); }
            ShowCover();
            Check();
        }

        public Control View => _view;

        public void TakeFocus()
        {
            if (_searchNow && _found.Children.Count == 0 && !_foundText.IsVisible) { _ = Search(); _online.Focus(); return; }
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

        private Control Make(string key, string label, Func<Track, string> read, string? guess = null)
        {
            var values = _tracks.Select(read).Distinct().Take(2).ToList();
            var field = new Field { Mixed = values.Count > 1, Before = values.Count > 1 ? "" : values[0] };
            field.Box = new TextBox { Theme = Kit.Look("TextField"), Text = field.Before, Watermark = field.Mixed ? Different : guess ?? "" };
            AutomationProperties.SetName(field.Box, label);
            field.Box.PropertyChanged += (s, e) =>
            {
                if (e.Property != TextBox.TextProperty) return;
                field.Touched = true;
                if (field.Mixed) field.Box.Watermark = field.Now.Length == 0 ? "Vuoto per tutti" : Different;
                Check();
            };
            _fields[key] = field;
            return new StackPanel { Margin = new Thickness(0, 0, 0, 14) }.Fill(Kit.Text(label, 13, "Dim").At(0, 0, 0, 5), field.Box);
        }

        private static string Number(int n) => n > 0 ? n.ToString() : "";

        /// <summary>Il testo può essere lungo e va letto dal file: si carica solo se serve.</summary>
        private void AddLyrics()
        {
            Button? link = null;
            link = Kit.Link("Modifica il testo della canzone", 14, () => _ = Load()).At(0, 2, 0, 14);
            _body.Children.Add(link);

            async Task Load()
            {
                link!.IsEnabled = false;
                var finder = _shell.Core.Lyrics;
                string shown = await Task.Run(() => finder.Shown(_tracks[0]));
                var field = new Field { Before = shown.Replace("\r\n", "\n").Trim() };
                field.Box = new TextBox { Theme = Kit.Look("TextField"), Text = field.Before, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, VerticalContentAlignment = VerticalAlignment.Stretch, Padding = new Thickness(10, 8), Watermark = "Incolla qui il testo", Margin = new Thickness(0, 0, 0, 14) };
                ScrollViewer.SetVerticalScrollBarVisibility(field.Box, ScrollBarVisibility.Auto);
                AutomationProperties.SetName(field.Box, "Testo della canzone");
                field.Box.PropertyChanged += (s, e) => { if (e.Property == TextBox.TextProperty) { field.Touched = true; Check(); } };
                _fields["testo"] = field;
                _body.Children[_body.Children.IndexOf(link)] = field.Box;
                field.Box.Focus();
            }
        }

        private void AddFile()
        {
            var track = _tracks[0];
            _body.Fill(Kit.Text($"{track.Extension}, {track.DurationText}, {(track.Size / 1048576.0).ToString("0.0", Text.Italian)} MB", 13, "Dim", wrap: true),
                Kit.Text(track.Path, 13, "Dim", wrap: true).At(0, 2, 0, 6), Kit.Link("Mostra nel Finder", 13, () => _shell.ShowInFolder(track)));
            if (!TagWriter.CanWrite(track.Path)) _body.Children.Add(Kit.Text("In questo formato non si possono scrivere i dati: li ricorda Moosek, il file non cambia.", 13, "Dim", wrap: true).At(0, 8));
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

        private async Task PickCover()
        {
            if (TopLevel.GetTopLevel(_view)?.StorageProvider is not IStorageProvider storage) return;
            var chosen = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Scegli la copertina", FileTypeFilter = new[] { FilePickerFileTypes.ImageAll }, SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(_tracks[0].Folder) });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is string path) UseFile(path);
        }

        internal void UseFile(string path)
        {
            byte[]? image = null;
            try { image = CoverStore.Prepare(File.ReadAllBytes(path)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            if (image != null) UseCover(image);
            else _shell.Stage.Notify(new Notice { Text = "Moosek non sa leggere questa immagine", IsError = true });
        }

        // ---- Proposte online

        private async Task Search()
        {
            _online.IsEnabled = false;
            _found.Children.Clear();
            _foundText.IsVisible = true;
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
                    if (album.Length == 0) { _foundText.Text = "Questi brani hanno album diversi. Cercali uno alla volta."; return; }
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

        private string? Typed(string key) => _fields.TryGetValue(key, out var field) && field.Now.Trim().Length > 0 ? field.Now.Trim() : null;

        private Control Proposal(Candidate candidate)
        {
            var cover = new CoverImage(48).At(0, 0, 12);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Fill(Kit.Text(_single ? candidate.Title : candidate.Album, 14.5, strong: true),
                Kit.Text(string.Join(", ", new[] { candidate.Artist, _single ? candidate.Album : "", candidate.DurationText }.Where(p => p.Length > 0)), 13, "Dim"));
            var button = new Button { Theme = Kit.Look("ChoiceButton"), Content = new DockPanel { Margin = new Thickness(8, 6) }.Fill(cover.Dock(Dock.Left), texts) };
            AutomationProperties.SetName(button, candidate.Title + ", " + candidate.Artist + ", " + candidate.Album);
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
                    foreach (var (key, value) in new[] { ("titolo", all.Title), ("artista", all.Artist), ("album", all.Album), ("artistaAlbum", all.AlbumArtist), ("genere", all.Genre), ("anno", all.Year?.ToString()), ("traccia", all.Number?.ToString()), ("disco", all.Disc?.ToString()) })
                        if (value != null && _fields.TryGetValue(key, out var field)) field.Box.Text = value;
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

        // ---- Salvataggio

        internal async Task Save()
        {
            if (!_save.IsEnabled) return;
            string? Value(string key) => _fields.TryGetValue(key, out var field) && field.Changed ? field.Now.Trim() : null;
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
                Title = Value("titolo"), Artist = Value("artista"), Album = Value("album"), AlbumArtist = Value("artistaAlbum"), Genre = Value("genere"), Lyrics = Value("testo")?.Replace("\r\n", "\n").Replace("\n", "\r\n"),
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
