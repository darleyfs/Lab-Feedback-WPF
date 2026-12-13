using System.IO.Compression;
using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

// PROTOTYPE tests for wayfinder ticket #29. Throwaway, never merged.
namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class ExtractionsPrototypeTests
{
    /// <summary>
    /// Stands in for Submissions.PrepareAsync. It registers every attempt up front and unzips them in order,
    /// like the real one, but each attempt waits until the test calls <see cref="Finish"/>.
    /// </summary>
    private sealed class FakeUnzip
    {
        private readonly Dictionary<string, string[]> _attempts = new();
        private readonly Dictionary<string, TaskCompletionSource> _gates = new();
        public List<string> Calls { get; } = new();

        public FakeUnzip Student(string folder, params string[] attempts)
        {
            _attempts[folder] = attempts;
            return this;
        }

        public void Finish(string attempt) => Gate(attempt).TrySetResult();

        private TaskCompletionSource Gate(string attempt) =>
            _gates.TryGetValue(attempt, out var gate) ? gate : _gates[attempt] = new TaskCompletionSource();

        public async Task<List<Assignment>> Prepare(string folder, Func<IExtractionProgress> createProgress)
        {
            Calls.Add(folder);
            var progress = createProgress();
            var jobs = _attempts[folder].Select(a => (Attempt: a, Id: a, Token: progress.AddOperation(a, a, 1))).ToList();
            var unzipped = new List<Assignment>();

            foreach (var job in jobs)
            {
                if (job.Token.CancellationToken.IsCancellationRequested) continue;
                progress.UpdateOperation(job.Id, 1, "Extracting");
                await Task.WhenAny(Gate(job.Attempt).Task, Task.Delay(Timeout.Infinite, job.Token.CancellationToken));
                if (job.Token.CancellationToken.IsCancellationRequested) continue;
                progress.CompleteOperation(job.Id);
                unzipped.Add(new Assignment(job.Attempt, job.Attempt));
            }

            return unzipped;
        }
    }

    private static (Extractions Owner, FakeUnzip Unzip, List<bool> Busy) Create()
    {
        var unzip = new FakeUnzip();
        var owner = new Extractions(unzip.Prepare);
        var busy = new List<bool>();
        owner.BusyChanged += busy.Add;
        return (owner, unzip, busy);
    }

    private static CardStatus StatusOf(Extractions owner, string attempt) => owner.Cards.Single(c => c.Attempt == attempt).Status;

    [TestMethod]
    public async Task Dialog_OpensOnFirstExtraction_ClosesWhenAllEnd_AndReopensForTheNext()
    {
        var (owner, unzip, busy) = Create();
        unzip.Student("A", "A1").Student("B", "B1");

        var a = owner.PrepareAsync("A", "Ada");
        CollectionAssert.AreEqual(new[] { true }, busy, "opens when the first extraction starts");
        unzip.Finish("A1");
        await a;
        CollectionAssert.AreEqual(new[] { true, false }, busy, "closes once every extraction has ended");
        Assert.AreEqual(0, owner.Cards.Count, "a closed dialog starts empty next time");

        var b = owner.PrepareAsync("B", "Bob");
        CollectionAssert.AreEqual(new[] { true, false, true }, busy, "reopens for a new extraction");
        unzip.Finish("B1");
        await b;
    }

    [TestMethod]
    public async Task ReselectingAStudentStillUnzipping_WaitsOnTheSameRun()
    {
        var (owner, unzip, _) = Create();
        unzip.Student("A", "A1");

        var first = owner.PrepareAsync("A", "Ada");
        var again = owner.PrepareAsync("a", "Ada");

        Assert.AreSame(first, again);
        Assert.AreEqual(1, unzip.Calls.Count, "never a second extraction on the same folder");
        unzip.Finish("A1");
        await first;

        await Task.WhenAny(owner.PrepareAsync("A", "Ada"), Task.Delay(1000));
        Assert.AreEqual(2, unzip.Calls.Count, "a finished run is not reused");
    }

    [TestMethod]
    public async Task Students_RunSideBySide_EachStudentsAttemptsInOrder()
    {
        var (owner, unzip, _) = Create();
        unzip.Student("A", "A1", "A2").Student("B", "B1");

        var a = owner.PrepareAsync("A", "Ada");
        var b = owner.PrepareAsync("B", "Bob");

        Assert.AreEqual(CardStatus.Running, StatusOf(owner, "A1"));
        Assert.AreEqual(CardStatus.Waiting, StatusOf(owner, "A2"), "A's second attempt waits for its first");
        Assert.AreEqual(CardStatus.Running, StatusOf(owner, "B1"), "B doesn't wait for A");

        unzip.Finish("B1");
        Assert.AreEqual(CardStatus.Done, StatusOf(owner, "B1"));
        unzip.Finish("A1");
        Assert.AreEqual(CardStatus.Running, StatusOf(owner, "A2"));
        unzip.Finish("A2");
        await Task.WhenAll(a, b);
    }

    [TestMethod]
    public async Task CancellingOneCard_StopsOnlyThatAttempt()
    {
        var (owner, unzip, busy) = Create();
        unzip.Student("A", "A1", "A2");

        var a = owner.PrepareAsync("A", "Ada");
        owner.Cancel(owner.Cards.Single(c => c.Attempt == "A1"));

        // The cancelled wait resumes on the thread pool, so give A2 a moment to start.
        for (var i = 0; i < 100 && StatusOf(owner, "A2") != CardStatus.Running; i++) await Task.Delay(10);
        Assert.AreEqual(CardStatus.Running, StatusOf(owner, "A2"), "the next attempt still runs");
        CollectionAssert.AreEqual(new[] { true }, busy, "the dialog stays open");
        unzip.Finish("A2");

        CollectionAssert.AreEqual(new[] { "A2" }, (await a).Select(x => x.Name).ToArray());
    }

    [TestMethod]
    public async Task CancelAll_StopsEveryStudent_ButDoesNotPoisonTheNextOne()
    {
        var (owner, unzip, busy) = Create();
        unzip.Student("A", "A1", "A2").Student("B", "B1").Student("C", "C1");

        var a = owner.PrepareAsync("A", "Ada");
        var b = owner.PrepareAsync("B", "Bob");
        owner.CancelAll();

        Assert.AreEqual(0, (await a).Count + (await b).Count);
        CollectionAssert.AreEqual(new[] { true, false }, busy);

        var c = owner.PrepareAsync("C", "Cy");
        unzip.Finish("C1");
        Assert.AreEqual("C1", (await c).Single().Name, "a later student gets a live token");
    }

    [TestMethod]
    public async Task OnlyTheStillSelectedStudentFillsTheList()
    {
        var (owner, unzip, _) = Create();
        unzip.Student("A", "A1").Student("B", "B1");
        var list = new List<string>();
        var selected = "";

        // The shape MainWindowViewModel.LoadStudentAsync takes: await the owner, then check the selection.
        async Task Select(string folder)
        {
            selected = folder;
            var assignments = await owner.PrepareAsync(folder, folder);
            if (selected != folder) return;
            list.Clear();
            list.AddRange(assignments.Select(x => x.Name!));
        }

        var a = Select("A");
        var b = Select("B");
        unzip.Finish("A1");
        await a;
        Assert.AreEqual(0, list.Count, "A finished after B was selected");
        unzip.Finish("B1");
        await b;
        CollectionAssert.AreEqual(new[] { "B1" }, list);
    }

    [TestMethod]
    public async Task WithTheRealUnzip_CancelAllKeepsTheZips()
    {
        var student = Path.Combine(Path.GetTempPath(), "ExtractionsPrototype_" + Guid.NewGuid().ToString("N"));
        var zip = Path.Combine(student, "submission_2026-10-01_10-00-00", "a.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            archive.CreateEntry("Lab 2/Submission.cpp");
        try
        {
            var owner = new Extractions();
            owner.BusyChanged += busy => { if (busy) owner.CancelAll(); };

            await owner.PrepareAsync(student, "Ada");

            Assert.IsTrue(File.Exists(zip));
            Assert.IsFalse(owner.IsBusy);
        }
        finally
        {
            Directory.Delete(student, recursive: true);
        }
    }
}
