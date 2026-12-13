using Lab_Feedback_WPF.Models;
using System.Collections.ObjectModel;

// PROTOTYPE for "Where does the state of every running extraction live?" (wayfinder ticket #29).
// Throwaway: lives only on the prototype/extraction-owner branch and is never merged.
namespace Lab_Feedback_WPF.Services
{
    public enum CardStatus { Waiting, Running, Done, Cancelled, Failed }

    /// <summary>One attempt's extraction, as the dialog shows it.</summary>
    public sealed class ExtractionCard
    {
        public ExtractionCard(string student, string attempt, int totalFiles)
        {
            Student = student;
            Attempt = attempt;
            TotalFiles = totalFiles;
        }

        public string Student { get; }
        public string Attempt { get; }
        public int TotalFiles { get; }
        public int Current { get; internal set; }
        public string CurrentFile { get; internal set; } = "";
        public CardStatus Status { get; internal set; }
        public bool HasEnded => Status is CardStatus.Done or CardStatus.Cancelled or CardStatus.Failed;

        internal CancellationTokenSource Cts { get; } = new();
    }

    /// <summary>
    /// The app's one owner of every extraction, across students. The dialog is a view of
    /// <see cref="Cards"/> and opens and closes on <see cref="BusyChanged"/>; it owns no tokens.
    /// </summary>
    public sealed class Extractions
    {
        public delegate Task<List<Assignment>> Prepare(string studentFolder, Func<IExtractionProgress> createProgress);

        private readonly Prepare _prepare;
        private readonly Dictionary<string, Task<List<Assignment>>> _running = new(StringComparer.OrdinalIgnoreCase);

        public Extractions(Prepare? prepare = null) => _prepare = prepare ?? Submissions.PrepareAsync;

        public ObservableCollection<ExtractionCard> Cards { get; } = new();
        public bool IsBusy { get; private set; }
        public event Action<bool>? BusyChanged;

        /// <summary>Unzips and prepares a student, or hands back the run already going for that folder.</summary>
        public Task<List<Assignment>> PrepareAsync(string studentFolder, string studentName)
        {
            if (_running.TryGetValue(studentFolder, out var running)) return running;

            var task = RunAsync(studentFolder, studentName);
            if (!task.IsCompleted) _running[studentFolder] = task;
            return task;
        }

        private async Task<List<Assignment>> RunAsync(string studentFolder, string studentName)
        {
            try
            {
                return await _prepare(studentFolder, () => new StudentProgress(this, studentName));
            }
            finally
            {
                _running.Remove(studentFolder);
            }
        }

        public void Cancel(ExtractionCard card)
        {
            if (card.HasEnded) return;
            card.Cts.Cancel();
            card.Status = CardStatus.Cancelled;
            EndIfIdle();
        }

        /// <summary>Cancels every card there is now. Students prepared later get fresh tokens.</summary>
        public void CancelAll()
        {
            foreach (var card in Cards.ToList()) Cancel(card);
        }

        private void Add(ExtractionCard card)
        {
            Cards.Add(card);
            if (IsBusy) return;
            IsBusy = true;
            BusyChanged?.Invoke(true);
        }

        private void End(ExtractionCard card, CardStatus status)
        {
            if (card.HasEnded) return;
            card.Status = status;
            EndIfIdle();
        }

        private void EndIfIdle()
        {
            if (!IsBusy || Cards.Any(c => !c.HasEnded)) return;
            Cards.Clear();
            IsBusy = false;
            BusyChanged?.Invoke(false);
        }

        /// <summary>What one student's PrepareAsync reports into; maps its operation ids to cards.</summary>
        private sealed class StudentProgress : IExtractionProgress
        {
            private readonly Extractions _owner;
            private readonly string _student;
            private readonly Dictionary<string, ExtractionCard> _cards = new();

            public StudentProgress(Extractions owner, string student)
            {
                _owner = owner;
                _student = student;
            }

            public ExtractionOperationToken AddOperation(string id, string title, int totalFiles)
            {
                var card = new ExtractionCard(_student, title, totalFiles);
                _cards[id] = card;
                _owner.Add(card);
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

            public void CompleteOperation(string id) => _owner.End(_cards[id], CardStatus.Done);
            public void FailOperation(string id, string message) => _owner.End(_cards[id], CardStatus.Failed);

            // The owner decides when the dialog shows; PrepareAsync's own Close is a no-op now.
            public bool IsVisible => false;
            public void Close() { }
        }
    }
}
