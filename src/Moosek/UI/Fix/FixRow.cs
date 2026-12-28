using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Media.Imaging;
using Moosek.Library;

namespace Moosek.UI
{
    /// <summary>Un particolare di una riga aperta: com'è adesso, e come sarebbe.</summary>
    internal sealed class FixLine
    {
        public FixLine(string before, string after) { Before = before; After = after; }
        public string Before { get; }
        public string After { get; }
    }

    /// <summary>Una riga di "Da sistemare": com'è adesso, come sarebbe, e se l'utente è d'accordo.</summary>
    internal abstract class FixRow : INotifyPropertyChanged
    {
        private const int MostLines = 200;
        private bool _chosen, _touched, _open, _alone;
        private List<FixLine>? _lines;

        public abstract IReadOnlyList<Track> Tracks { get; }
        /// <summary>Come ricordarsi, anche la prossima volta, che va bene così com'è. Vuoto: non si può.</summary>
        public virtual string Memo => "";

        public abstract string Title { get; }
        public abstract string Detail { get; }
        public virtual string NewTitle => "";
        public virtual string NewDetail => "";

        // Che pezzi ha una riga: gli stessi per tutte quelle di un elenco, così le colonne restano allineate.
        public virtual bool HasPicture => false;
        public virtual bool MayBringCover => false;
        public virtual bool HasState => false;
        public virtual bool MayOpen => false;
        /// <summary>Il pulsante della riga, e lo spazio che gli serve.</summary>
        public virtual string ActionText => "";
        public virtual double ActionWidth => 0;

        public virtual object? Picture => null;
        public virtual BitmapSource? NewPicture => null;
        public virtual bool BringsCover => false;
        public virtual string StateText => "";
        /// <summary>Lo stato è una buona notizia.</summary>
        public virtual bool IsSure => false;
        public virtual bool HasLines => false;
        protected virtual IEnumerable<FixLine> Describe() => Enumerable.Empty<FixLine>();
        /// <summary>C'è qualcosa da approvare.</summary>
        protected virtual bool IsReady => true;

        /// <summary>L'utente ha detto di lasciarla com'è.</summary>
        public bool IsLeftAlone
        {
            get => _alone;
            set { if (_alone == value) return; _alone = value; Raise(nameof(CanChoose)); Raise(nameof(IsChosen)); }
        }

        public bool CanChoose => IsReady && !_alone;

        /// <summary>L'utente è d'accordo.</summary>
        public bool IsChosen
        {
            get => _chosen && CanChoose;
            set
            {
                if (!CanChoose || _chosen == value) return;
                _touched = true;
                _chosen = value;
                Raise(nameof(IsChosen));
                ChosenChanged?.Invoke();
            }
        }
        public Action? ChosenChanged;

        /// <summary>La spunta che mette Moosek. Se l'utente ha già deciso vale la sua, a meno che la proposta sia nuova.</summary>
        protected void Suggest(bool chosen, bool afresh = false)
        {
            if (_touched && !afresh) return;
            _touched = false;
            _chosen = chosen;
        }

        /// <summary>Si vedono i particolari.</summary>
        public bool IsOpen
        {
            get => _open;
            set
            {
                value &= HasLines;
                if (_open == value) return;
                _open = value;
                Raise(nameof(Lines));
                Raise(nameof(IsOpen));
            }
        }

        /// <summary>I particolari, preparati solo quando servono.</summary>
        public IReadOnlyList<FixLine>? Lines
        {
            get
            {
                if (!_open) return null;
                if (_lines != null) return _lines;
                _lines = Describe().ToList();
                if (_lines.Count > MostLines)
                {
                    int more = _lines.Count - MostLines;
                    _lines.RemoveRange(MostLines, more);
                    _lines.Add(new FixLine(more == 1 ? "E un altro" : "E altri " + more.ToString("N0", Text.Italian), ""));
                }
                return _lines;
            }
        }

        /// <summary>È cambiato qualcosa: si rilegge tutto.</summary>
        protected void Renew()
        {
            _lines = null;
            _open &= HasLines;
            Raise(null);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Raise(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

        /// <summary>Lo leggono i lettori di schermo.</summary>
        public override string ToString() => string.Join(". ", new[] { Title, Detail, NewTitle, NewDetail, StateText }.Where(t => t.Length > 0));
    }
}
