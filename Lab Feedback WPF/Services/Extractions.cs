using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.ViewModels;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Lab_Feedback_WPF.Services
{
    public enum CardStatus { Waiting, Running, Done, Cancelled, Failed }

    /// <summary>One attempt's extraction, as the dialog shows it.</summary>
    public sealed class ExtractionCard : ViewModelBase
    {
        private int _current;
        private string _currentFile = "Waiting";
        private CardStatus _status;

        public ExtractionCard(string title, int totalFiles)
        {
            Title = title;
            TotalFiles = totalFiles;
        }

        public string Title { get; }
        public int TotalFiles { get; }
        public int Percent => TotalFiles == 0 ? 0 : _current * 100 / TotalFiles;

        public int Current
        {
            get => _current;
            internal set
            {
                if (SetField(ref _current, value)) OnPropertyChanged(nameof(Percent));
            }
        }

        public string CurrentFile
        {
            get => _currentFile;
            internal set => SetField(ref _currentFile, value);
        }

        public CardStatus Status
        {
            get => _status;
            internal set
            {
                if (SetField(ref _status, value)) OnPropertyChanged(nameof(HasEnded));
            }
        }

        public bool HasEnded => Status is CardStatus.Done or CardStatus.Cancelled or CardStatus.Failed;

        internal CancellationTokenSource Cts { get; } = new();
    }

    /// <summary>
    /// Runs every extraction, for every student, and keeps a card for each attempt. One per main window.
    /// The dialog is a view of <see cref="Cards"/> and shows and hides on <see cref="BusyChanged"/>.
    /// Not thread-safe: every call must come from the UI thread, which is where
    /// <see cref="Submissions.PrepareAsync"/> resumes.
    /// </summary>
    public sealed class Extractions : ViewModelBase
    {
        public delegate Task<List<Assignment>> Prepare(string studentFolder, Func<IExtractionProgress> createProgress);

        private readonly Prepare _prepare;
        private readonly Dictionary<string, Task<List<Assignment>>> _running = new(StringComparer.OrdinalIgnoreCase);

        public Extractions(Prepare? prepare = null) => _prepare = prepare ?? Submissions.PrepareAsync;

        /// <summary>Every card since the owner was last idle. Cleared when the last one ends.</summary>
        public ObservableCollection<ExtractionCard> Cards { get; } = new();

        public int Running => Cards.Count(c => !c.HasEnded);

        /// <summary>True when the first card is added, false once every card has ended.</summary>
        public event Action<bool>? BusyChanged;

        /// <summary>Unzips and prepares a student, or returns the run already going for that folder.</summary>
        public Task<List<Assignment>> PrepareAsync(string studentFolder, string studentName)
        {
            if (_running.TryGetValue(studentFolder, out var running)) return running;

            var task = RunAsync(studentFolder, studentName);
            if (!task.IsCompleted) _running[studentFolder] = task;
            return task;
        }

        private async Task<List<Assignment>> RunAsync(string studentFolder, string studentName)
        {
            var progress = new StudentProgress(this, studentName);
            try
            {
                return await _prepare(studentFolder, () => progress);
            }
            finally
            {
                _running.Remove(studentFolder);
                // A run that threw can leave cards nothing will end, which would keep the dialog open.
                foreach (var card in progress.Cards) End(card, CardStatus.Failed);
            }
        }

        public void Cancel(ExtractionCard card)
        {
            if (card.HasEnded) return;
            card.CurrentFile = "Cancelled";
            // End before cancelling: the run can finish inside Cancel() and would mark the card failed.
            End(card, CardStatus.Cancelled);
            card.Cts.Cancel();
        }

        /// <summary>Cancels every card there is now. Students prepared later get fresh tokens.</summary>
        public void CancelAll()
        {
            foreach (var card in Cards.ToList()) Cancel(card);
        }

        private void Add(ExtractionCard card)
        {
            Cards.Add(card);
            OnPropertyChanged(nameof(Running));
            if (Cards.Count == 1) BusyChanged?.Invoke(true);
        }

        private void End(ExtractionCard card, CardStatus status)
        {
            if (card.HasEnded) return;
            card.Status = status;
            OnPropertyChanged(nameof(Running));
            if (Running > 0) return;

            Cards.Clear();
            BusyChanged?.Invoke(false);
        }

        /// <summary>"Smith, Jane · Oct 1, 10:00 AM" for an attempt folder, the name alone otherwise.</summary>
        private static string CardTitle(string student, string folderName)
        {
            var uploaded = Submissions.AttemptDate(folderName);
            return uploaded == DateTime.MinValue
                ? student
                : $"{student} · {uploaded.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture)}";
        }

        /// <summary>What one student's <see cref="Submissions.PrepareAsync"/> reports into.</summary>
        private sealed class StudentProgress(Extractions owner, string student) : IExtractionProgress
        {
            private readonly Dictionary<string, ExtractionCard> _cards = new();

            public IEnumerable<ExtractionCard> Cards => _cards.Values;

            public ExtractionOperationToken AddOperation(string id, string title, int totalFiles)
            {
                var card = new ExtractionCard(CardTitle(student, title), totalFiles);
                _cards[id] = card;
                owner.Add(card);
                return new ExtractionOperationToken(card.Cts.Token);
            }

            public void UpdateOperation(string id, int current, string fileName)
            {
                var card = _cards[id];
                if (card.HasEnded) return;
                card.Status = CardStatus.Running;
                card.Current = current;
                card.CurrentFile = fileName;
            }

            public void CompleteOperation(string id) => owner.End(_cards[id], CardStatus.Done);

            public void FailOperation(string id, string message)
            {
                var card = _cards[id];
                if (!card.HasEnded) card.CurrentFile = $"Error: {message}";
                owner.End(card, CardStatus.Failed);
            }
        }
    }
}
