using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;

namespace Lab_Feedback_WPF_Tests.Services;

/// <summary>
/// Stands in for Submissions.PrepareAsync. Like the real one, it registers every attempt before unzipping
/// any, then unzips them in order. Each attempt waits until the test calls <see cref="Finish"/> or
/// <see cref="Fail"/>, or its card is cancelled. The wait resumes inline, so by the time
/// those calls return, the owner has already seen the result. An attempt cancelled or failed stays zipped,
/// so the next run waits on it again.
/// </summary>
internal sealed class FakeUnzip
{
    public const string Oct1 = "submission_2026-10-01_10-00-00";
    public const string Oct5 = "submission_2026-10-05_10-00-00";

    private readonly Dictionary<string, string[]> _attempts = new();
    private readonly Dictionary<string, TaskCompletionSource<bool>> _gates = new();

    public List<string> Calls { get; } = new();
    public List<CancellationToken> Tokens { get; } = new();

    public FakeUnzip Student(string folder, params string[] attempts)
    {
        _attempts[folder] = attempts;
        return this;
    }

    public void Finish(string folder, string attempt) => Gate(folder, attempt).TrySetResult(true);
    public void Fail(string folder, string attempt) => Gate(folder, attempt).TrySetResult(false);

    private static string Key(string folder, string attempt) => folder + "/" + attempt;

    private TaskCompletionSource<bool> Gate(string folder, string attempt)
    {
        var key = Key(folder, attempt);
        return _gates.TryGetValue(key, out var gate) ? gate : _gates[key] = new TaskCompletionSource<bool>();
    }

    public async Task<PreparedStudent> Prepare(string folder, Func<IExtractionProgress> createProgress)
    {
        Calls.Add(folder);
        var progress = createProgress();
        var jobs = _attempts[folder]
            .Select(attempt => (Attempt: attempt, Token: progress.AddOperation(attempt, attempt, 1).CancellationToken))
            .ToList();
        Tokens.AddRange(jobs.Select(job => job.Token));
        var unzipped = new List<Assignment>();

        foreach (var (attempt, token) in jobs)
        {
            if (token.IsCancellationRequested) continue;
            progress.UpdateOperation(attempt, 0, "Extracting: a.zip");
            var gate = Gate(folder, attempt);
            token.Register(() => gate.TrySetResult(false));

            var unzippedOk = await gate.Task;
            if (!unzippedOk) _gates.Remove(Key(folder, attempt));
            if (token.IsCancellationRequested) continue;
            if (!unzippedOk)
            {
                progress.FailOperation(attempt, "bad zip");
                continue;
            }

            progress.UpdateOperation(attempt, 1, "Done: a.zip");
            progress.CompleteOperation(attempt);
            unzipped.Add(new Assignment(attempt, folder));
        }

        return new PreparedStudent(unzipped, jobs.Count - unzipped.Count);
    }
}
