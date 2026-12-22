using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;

namespace Lab_Feedback_WPF_Tests.Services;

/// <summary>
/// Stands in for Submissions.PrepareAsync. Each student has one attempt, which waits until the test calls
/// <see cref="Finish"/> or <see cref="Fail"/>, or its card is cancelled. The wait resumes inline, so by
/// the time those calls return, the owner has already seen the result. An attempt cancelled or failed
/// stays zipped, so the next run waits on it again.
/// </summary>
internal sealed class FakeUnzip
{
    public const string Oct1 = "submission_2026-10-01_10-00-00";
    public const string Oct5 = "submission_2026-10-05_10-00-00";

    private readonly Dictionary<string, string> _attempts = new();
    private readonly Dictionary<string, TaskCompletionSource<bool>> _gates = new();

    public List<string> Calls { get; } = new();
    public List<CancellationToken> Tokens { get; } = new();

    public FakeUnzip Student(string folder, string attempt)
    {
        _attempts[folder] = attempt;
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
        var attempt = _attempts[folder];
        var progress = createProgress();
        var token = progress.AddOperation(attempt, attempt, 1).CancellationToken;
        Tokens.Add(token);
        var left = new PreparedStudent(new List<Assignment>(), true);
        if (token.IsCancellationRequested) return left;

        progress.UpdateOperation(attempt, 0, "Extracting: a.zip");
        var gate = Gate(folder, attempt);
        token.Register(() => gate.TrySetResult(false));

        var unzippedOk = await gate.Task;
        if (!unzippedOk) _gates.Remove(Key(folder, attempt));
        if (token.IsCancellationRequested) return left;
        if (!unzippedOk)
        {
            progress.FailOperation(attempt, "Bad zip.");
            return left with { Problem = "Bad zip." };
        }

        progress.UpdateOperation(attempt, 1, "Done: a.zip");
        progress.CompleteOperation(attempt);
        return new PreparedStudent(new List<Assignment> { new(attempt, folder) }, false);
    }
}
