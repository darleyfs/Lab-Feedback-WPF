using System.IO.Compression;
using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class SubmissionsTests
{
    private string _student = null!;

    [TestInitialize]
    public void CreateStudentFolder()
    {
        _student = Path.Combine(Path.GetTempPath(), "SubmissionsTests_" + Guid.NewGuid().ToString("N"), "Lovelace_Ada-123");
        Directory.CreateDirectory(_student);
    }

    [TestCleanup]
    public void DeleteStudentFolder() => Directory.Delete(Path.GetDirectoryName(_student)!, recursive: true);

    private void Write(string relativePath, string text = "")
    {
        var path = Path.Combine(_student, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Zip(string relativeZipPath, params (string Entry, string Text)[] entries)
    {
        var path = Path.Combine(_student, relativeZipPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write(text);
        }
    }

    private Assignment Assignment(string name) => new(name, Path.Combine(_student, name));

    // ─── PrepareAsync ─────────────────────────────────────────────────────────

    [TestMethod]
    public async Task Prepare_UnzipsUpload_AndFindsTheAssignment()
    {
        Zip("upload.zip", ("Lab 3A/Lab 3A/Submission.cpp", "int main() {}"));

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual(1, assignments.Count);
        Assert.AreEqual("Lab 3A", assignments[0].Name);
        Assert.AreEqual(AssignmentKind.Lab, assignments[0].Kind);
        Assert.IsTrue(File.Exists(Path.Combine(_student, "Lab 3A", "Lab 3A", "Submission.cpp")));
        Assert.IsFalse(File.Exists(Path.Combine(_student, "upload.zip")), "Extracted zips are deleted");
    }

    [TestMethod]
    public async Task Prepare_ZippedAttempts_ThroughExtractions_KeepsTheLatest()
    {
        Zip("submission_1_at_2026-12-09_23-46-10/a.zip", ("Lab_2_Conversions/Lab 2/Lab 2/Submission.cpp", "first"));
        Zip("submission_2_at_2026-12-10_17-40-01/b.zip", ("Lab_2_Conversions/Lab 2/Lab 2/Submission.cpp", "second"));

        var assignments = (await new Extractions().PrepareAsync(_student, "Lovelace, Ada")).Assignments;

        var opened = Submissions.Open(assignments.Single());
        Assert.AreEqual("second", opened.PrimaryFile!.Code);
    }

    private const string OldAttempt = "submission_2026-10-01_10-00-00";
    private const string NewAttempt = "submission_2026-10-05_10-00-00";

    private static CancellationTokenSource Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source;
    }

    private bool ZipStillThere(string attempt, string zip) => File.Exists(Path.Combine(_student, attempt, zip));

    // ─── Only the latest attempt ──────────────────────────────────────────────

    private bool AttemptFolderLeft() =>
        Directory.GetDirectories(_student).Any(d => Path.GetFileName(d).StartsWith("submission_"));

    private void ZipTwoDifferentAttempts()
    {
        Zip($"{OldAttempt}/a.zip", ("Lab 1/Submission.cpp", "old only"), ("PracticalShop/PracticalShop.cpp", "old"));
        Zip($"{NewAttempt}/b.zip", ("PracticalShop/PracticalShop.cpp", "new"));
    }

    [TestMethod]
    public async Task Prepare_TwoZippedAttempts_UnzipsOnlyTheNewest_AndLeavesNoAttemptFolder()
    {
        ZipTwoDifferentAttempts();
        var progress = new RecordingProgress();

        var assignments = (await Submissions.PrepareAsync(_student, () => progress)).Assignments;

        CollectionAssert.AreEqual(new[] { NewAttempt }, progress.Titles);
        CollectionAssert.AreEqual(new[] { "PracticalShop" }, assignments.Select(a => a.Name).ToArray());
        Assert.AreEqual("new", File.ReadAllText(Path.Combine(_student, "PracticalShop", "PracticalShop.cpp")));
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, "Lab 1")), "nothing of the older attempt is kept");
        Assert.IsFalse(AttemptFolderLeft());
    }

    [TestMethod]
    public async Task Prepare_CorruptOlderZip_IsNeverOpened_SoThereIsNoErrorAndNoCard()
    {
        File.WriteAllText(CreateFile($"{OldAttempt}/a.zip"), "not a zip");
        Zip($"{NewAttempt}/b.zip", ("PracticalShop/PracticalShop.cpp", "new"));
        var progress = new RecordingProgress();

        var assignments = (await Submissions.PrepareAsync(_student, () => progress)).Assignments;

        CollectionAssert.AreEqual(new[] { NewAttempt }, progress.Titles);
        Assert.AreEqual(0, progress.FailureMessages.Count);
        Assert.AreEqual("PracticalShop", assignments.Single().Name);
        Assert.IsFalse(AttemptFolderLeft(), "the older zipped attempt is deleted unopened");
    }

    [TestMethod]
    public async Task Prepare_OlderAttemptAlreadyUnzipped_IsNotListedWhileTheNewestIsStillZipped()
    {
        Write($"{OldAttempt}/PracticalShop/PracticalShop.cpp", "old");
        Zip($"{NewAttempt}/b.zip", ("PracticalShop/PracticalShop.cpp", "new"));

        var assignments = (await Submissions.PrepareAsync(_student, () => new CancellingProgress(
            _ => Cancelled(), onFirstUpdate: _ => { }))).Assignments;

        Assert.AreEqual(0, assignments.Count);
    }

    [TestMethod]
    public async Task Prepare_CancellingTheNewestAttempt_LeavesEveryAttemptFolderAndZip()
    {
        ZipTwoDifferentAttempts();

        var prepared = await Submissions.PrepareAsync(_student, () => new CancellingProgress(
            _ => Cancelled(), onFirstUpdate: _ => { }));

        Assert.IsTrue(prepared.LatestAttemptLeftZipped);
        Assert.IsTrue(ZipStillThere(OldAttempt, "a.zip"));
        Assert.IsTrue(ZipStillThere(NewAttempt, "b.zip"));
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, "PracticalShop")));
    }

    [TestMethod]
    public async Task Prepare_SelectingAgainAfterCancellingTheNewest_FinishesAndDeletesTheOlderAttempts()
    {
        ZipTwoDifferentAttempts();
        await Submissions.PrepareAsync(_student, () => new CancellingProgress(
            _ => Cancelled(), onFirstUpdate: _ => { }));

        var finished = await Submissions.PrepareAsync(_student, null);

        Assert.IsFalse(finished.LatestAttemptLeftZipped);
        Assert.AreEqual("new", File.ReadAllText(Path.Combine(_student, "PracticalShop", "PracticalShop.cpp")));
        Assert.AreEqual("PracticalShop", finished.Assignments.Single().Name);
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, "Lab 1")));
        Assert.IsFalse(AttemptFolderLeft());
    }

    [TestMethod]
    public void Prepare_CancelledAfterTheZipUnzipped_KeepsTheZip()
    {
        var big = new byte[20_000_000];
        new Random(1).NextBytes(big);
        var zip = CreateFile("work.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("PracticalShop/big.bin", CompressionLevel.NoCompression).Open();
            entry.Write(big);
        }
        var ui = new QueuedSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var owner = new Extractions();
            var run = owner.PrepareAsync(_student, "Lovelace, Ada");
            ui.WaitForPost();

            owner.Cancel(owner.Cards.Single());
            ui.PumpUntilCompleted(run);

            Assert.IsTrue(File.Exists(zip), "a card that says Cancelled keeps its zip");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }

    [TestMethod]
    public async Task Prepare_BadZip_EndsItsCardAsFailed()
    {
        File.WriteAllText(CreateFile("bad.zip"), "not a zip");
        var owner = new Extractions();
        ExtractionCard? card = null;
        owner.Cards.CollectionChanged += (_, e) => card ??= e.NewItems?.Cast<ExtractionCard>().FirstOrDefault();

        await owner.PrepareAsync(_student, "Lovelace, Ada");

        Assert.AreEqual(CardStatus.Failed, card!.Status);
    }

    [TestMethod]
    public void Prepare_CancelledDuringTheWaitAfterABadZip_EndsItsCardAsCancelled()
    {
        File.WriteAllText(CreateFile("bad.zip"), "not a zip");
        var ui = new QueuedSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var owner = new Extractions();
            var run = owner.PrepareAsync(_student, "Lovelace, Ada");
            ui.WaitForPost();
            var card = owner.Cards.Single();
            ui.PumpUntil(() => card.CurrentFile.StartsWith("Error:"));

            owner.Cancel(card);
            ui.PumpUntilCompleted(run);

            Assert.AreEqual(CardStatus.Cancelled, card.Status);
            Assert.AreEqual("Cancelled", card.CurrentFile);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }

    /// <summary>Holds every await continuation until the test runs it, so a test decides what happens first.</summary>
    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Run, object? State)> _posts = new();

        public override void Post(SendOrPostCallback d, object? state) => _posts.Add((d, state));

        public void WaitForPost() => Assert.IsTrue(SpinWait.SpinUntil(() => _posts.Count > 0, 10_000));

        public void PumpUntilCompleted(Task task) => PumpUntil(() => task.IsCompleted);

        public void PumpUntil(Func<bool> done)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!done() && DateTime.UtcNow < deadline)
                if (_posts.TryTake(out var post, 50)) post.Run(post.State);
            Assert.IsTrue(done());
        }
    }

    [TestMethod]
    public async Task Prepare_BadZipInTheNewestAttempt_DeletesNothing()
    {
        Zip($"{OldAttempt}/a.zip", ("PracticalShop/PracticalShop.cpp", "old"));
        File.WriteAllText(CreateFile($"{NewAttempt}/b.zip"), "not a zip");

        await Submissions.PrepareAsync(_student, null);

        Assert.IsTrue(ZipStillThere(OldAttempt, "a.zip"));
        Assert.IsTrue(ZipStillThere(NewAttempt, "b.zip"), "the bad zip stays so selecting again retries it");
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, "PracticalShop")));
    }

    [TestMethod]
    public async Task Prepare_FileThatCannotBeWritten_KeepsTheZip_AndUnzipsTheRest()
    {
        Zip($"{NewAttempt}/b.zip", ("Lab 1/Submission.cpp", "new"), ("Lab 1/Other.h", "other"));
        // A folder with the file's name blocks it with the same exception a read-only file does.
        var blocker = Directory.CreateDirectory(Path.Combine(_student, NewAttempt, "Lab 1", "Submission.cpp"));
        var progress = new RecordingProgress();

        var prepared = await Submissions.PrepareAsync(_student, () => progress);

        Assert.IsTrue(ZipStillThere(NewAttempt, "b.zip"), "the zip holds the only copy of the file");
        Assert.IsTrue(prepared.LatestAttemptLeftZipped);
        StringAssert.Contains(progress.FailureMessages.Single(), "Lab 1/Submission.cpp");
        Assert.IsTrue(File.Exists(Path.Combine(_student, NewAttempt, "Lab 1", "Other.h")));

        blocker.Delete();
        await Submissions.PrepareAsync(_student, null);

        Assert.AreEqual("new", File.ReadAllText(Path.Combine(_student, "Lab 1", "Submission.cpp")), "selecting again finishes it");
    }

    [TestMethod]
    public async Task Prepare_NewestAttemptIsEmpty_UnzipsTheOlderOne()
    {
        Zip($"{OldAttempt}/a.zip", ("Lab 1/Submission.cpp", "old"));
        Directory.CreateDirectory(Path.Combine(_student, NewAttempt));

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual("Lab 1", assignments.Single().Name);
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, OldAttempt)));
        Assert.IsTrue(Directory.Exists(Path.Combine(_student, NewAttempt)), "a newer folder that is not an attempt stays");
    }

    [TestMethod]
    public async Task Prepare_NewestAttemptHoldsOnlyAStrayFile_UnzipsTheOlderOne()
    {
        Zip($"{OldAttempt}/a.zip", ("Lab 1/Submission.cpp", "old"));
        Write($"{NewAttempt}/comment.txt", "late");

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual("Lab 1", assignments.Single().Name);
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, OldAttempt)));
        Assert.IsTrue(File.Exists(Path.Combine(_student, NewAttempt, "comment.txt")), "a newer folder that is not an attempt stays");
    }

    [TestMethod]
    public async Task Prepare_NoAttemptHoldsAZipOrAFolder_DeletesNothing()
    {
        Directory.CreateDirectory(Path.Combine(_student, OldAttempt));
        Write($"{NewAttempt}/comment.txt", "late");

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual(0, assignments.Count);
        Assert.IsTrue(Directory.Exists(Path.Combine(_student, OldAttempt)));
        Assert.IsTrue(File.Exists(Path.Combine(_student, NewAttempt, "comment.txt")));
    }

    [TestMethod]
    public async Task Prepare_FolderWhoseNameIsNotADate_IsNotAnAttempt()
    {
        Zip($"{OldAttempt}/a.zip", ("Lab 1/Submission.cpp", "dated"));
        Zip("submission_final/f.zip", ("Lab 9/Submission.cpp", "final"));

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual("Lab 1", assignments.Single().Name);
        Assert.IsTrue(File.Exists(Path.Combine(_student, "submission_final", "f.zip")), "not unzipped, not deleted");
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, OldAttempt)));
    }

    [TestMethod]
    public async Task Prepare_OlderAttemptCannotBeDeleted_NeverBringsItsContentBack()
    {
        Zip($"{OldAttempt}/old.zip", ("Lab 1/Submission.cpp", "old"));
        Write($"{NewAttempt}/Lab 9 New/Submission.cpp", "new");

        using (new FileStream(Path.Combine(_student, OldAttempt, "old.zip"), FileMode.Open, FileAccess.Read, FileShare.None))
            await Submissions.PrepareAsync(_student, null);
        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual("Lab 9 New", assignments.Single().Name);
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, "Lab 1")), "the older attempt never reaches the student folder");
        Assert.IsFalse(AttemptFolderLeft());
    }

    [TestMethod]
    public async Task Prepare_NewestAttemptHoldsOnlyARar_KeepsItAndUnzipsTheOlderOne()
    {
        Zip($"{OldAttempt}/a.zip", ("Lab 1/Submission.cpp", "old"));
        Write($"{NewAttempt}/work.rar", "rar");

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        Assert.AreEqual("Lab 1", assignments.Single().Name);
        Assert.IsTrue(File.Exists(Path.Combine(_student, NewAttempt, "work.rar")));
        Assert.IsFalse(Directory.Exists(Path.Combine(_student, OldAttempt)));
    }

    private string CreateFile(string relativePath)
    {
        var path = Path.Combine(_student, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private sealed class RecordingProgress : IExtractionProgress
    {
        public List<string> Titles { get; } = new();
        public List<string> FailureMessages { get; } = new();

        public ExtractionOperationToken AddOperation(string id, string title, int totalFiles)
        {
            Titles.Add(title);
            return new ExtractionOperationToken(CancellationToken.None);
        }

        public void UpdateOperation(string id, int current, string fileName) { }
        public void CompleteOperation(string id) { }
        public void FailOperation(string id, string message) => FailureMessages.Add(message);
    }

    /// <summary>
    /// Gives each attempt the token source <c>sourceFor</c> picks by title, and runs <c>onFirstUpdate</c>
    /// on that source when its extraction starts.
    /// </summary>
    private sealed class CancellingProgress : IExtractionProgress
    {
        private readonly Func<string, CancellationTokenSource> _sourceFor;
        private readonly Action<CancellationTokenSource> _onFirstUpdate;
        private readonly Dictionary<string, CancellationTokenSource> _sources = new();

        public CancellingProgress(Func<string, CancellationTokenSource> sourceFor, Action<CancellationTokenSource> onFirstUpdate)
        {
            _sourceFor = sourceFor;
            _onFirstUpdate = onFirstUpdate;
        }

        public ExtractionOperationToken AddOperation(string id, string title, int totalFiles)
        {
            var source = _sourceFor(title);
            _sources[id] = source;
            return new ExtractionOperationToken(source.Token);
        }

        public void UpdateOperation(string id, int current, string fileName)
        {
            if (_sources.Remove(id, out var source)) _onFirstUpdate(source);
        }

        public void CompleteOperation(string id) { }
        public void FailOperation(string id, string message) { }
    }

    [TestMethod]
    public async Task Prepare_SkipsDotFolders_AndBuildOutput()
    {
        Write("Lab 2/Submission.cpp");
        Write(".vs/Lab 4A/x.txt");
        Write("bin/Lab 5A/x.txt");

        var assignments = (await Submissions.PrepareAsync(_student, null)).Assignments;

        CollectionAssert.AreEqual(new[] { "Lab 2" }, assignments.Select(a => a.Name).ToArray());
    }

    [TestMethod]
    public async Task Prepare_OnlyCreatesProgressWhenThereIsSomethingToUnzip()
    {
        Write("Lab 2/Submission.cpp");
        var created = false;

        await Submissions.PrepareAsync(_student, () => { created = true; throw new AssertFailedException("no zips, no dialog"); });

        Assert.IsFalse(created);
    }

    [TestMethod]
    public async Task Prepare_IgnoresZipEntriesThatEscapeTheFolder()
    {
        Zip("upload.zip", ("../escaped.txt", "nope"), ("Lab 2/Submission.cpp", ""));

        await Submissions.PrepareAsync(_student, null);

        Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(_student)!, "escaped.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(_student, "Lab 2", "Submission.cpp")));
        Assert.IsTrue(File.Exists(Path.Combine(_student, "upload.zip")), "the zip holds the only copy of the skipped file");
    }

    [TestMethod]
    public async Task Prepare_NameWindowsDoesNotAllow_UnzipsTheRest_AndReportsIt()
    {
        Zip("upload.zip", ("Lab 2/why?.cpp", "bad name"), ("Lab 2/Submission.cpp", ""));
        var progress = new RecordingProgress();

        var prepared = await Submissions.PrepareAsync(_student, () => progress);

        Assert.IsTrue(File.Exists(Path.Combine(_student, "Lab 2", "Submission.cpp")));
        Assert.IsTrue(File.Exists(Path.Combine(_student, "upload.zip")));
        Assert.IsTrue(prepared.LatestAttemptLeftZipped, "a zip straight in the student folder counts too");
        StringAssert.Contains(progress.FailureMessages.Single(), "why?.cpp");
        StringAssert.Contains(prepared.Problem, "why?.cpp");
    }

    [TestMethod]
    public async Task Prepare_FolderEntryWithoutATrailingSlash_IsNotAFailure()
    {
        Zip("upload.zip", ("Lab 2/Submission.cpp", "code"), ("Lab 2", ""));

        var prepared = await Submissions.PrepareAsync(_student, null);

        Assert.IsFalse(prepared.LatestAttemptLeftZipped);
        Assert.IsFalse(File.Exists(Path.Combine(_student, "upload.zip")));
    }

    [TestMethod]
    public async Task Prepare_MissingFolder_FindsNothing()
    {
        Assert.AreEqual(0, (await Submissions.PrepareAsync(Path.Combine(_student, "nope"), null)).Assignments.Count);
    }

    // ─── Open ─────────────────────────────────────────────────────────────────

    [TestMethod]
    public void Open_Lab_HidesStarterFiles_AndOpensSubmissionFirst()
    {
        Write("Lab 3A/Lab 3A/StudentWork.h");
        Write("Lab 3A/Lab 3A/Submission.cpp");
        Write("Lab 3A/Lab 3A/Lab3A.cpp");
        Write("Lab 3A/Lab 3A/Utility.h");
        Write("Lab 3A/x64/Debug/hdkvkt.txt", "2026-10-01 10:00:00 - 40\n2026-10-01 10:05:00 - 85\n");
        Write("Lab 3A/x64/Debug/results.json", "{\"name\": \"Lab 3A\", \"results\": [{\"name\": \"Add\", \"pointsTotal\": 10, \"pointsReceived\": 10}]}");
        Write("Lab 3A/x64/Debug/output.log");

        var submission = Submissions.Open(Assignment("Lab 3A"));

        CollectionAssert.AreEquivalent(new[] { "StudentWork.h", "Submission.cpp" },
            submission.StudentFiles.Select(f => f.Name).ToArray());
        Assert.AreEqual("Submission.cpp", submission.PrimaryFile!.Name);
        Assert.AreEqual("Lab 3A", submission.Results!.Name);
        Assert.AreEqual(2, submission.BuildLog!.Count);
        Assert.AreEqual(85, submission.BuildLog[^1].Number);
        Assert.AreEqual(0, submission.Problems.Count);
    }

    [TestMethod]
    public void Open_Lab_FallsBackToStudentWork()
    {
        Write("Lab 2/Lab 2/StudentWork.h");
        Write("Lab 2/Lab 2/Other.cpp");

        Assert.AreEqual("StudentWork.h", Submissions.Open(Assignment("Lab 2")).PrimaryFile!.Name);
    }

    [TestMethod]
    public void Open_CurrentPractical_OpensFileNamedAfterProject_AndReadsBuildLog()
    {
        Write("PracticalShop/PracticalShop/Inventory.cpp");
        Write("PracticalShop/PracticalShop/PracticalShop.cpp");
        Write("PracticalShop/PracticalShop/ShopUtils.cpp");
        Write("PracticalShop/x64/Debug/hdkvkt.txt", "2026-10-01 10:00:00 - 72\n");

        var submission = Submissions.Open(Assignment("PracticalShop"));

        Assert.AreEqual("PracticalShop.cpp", submission.PrimaryFile!.Name);
        Assert.IsFalse(submission.StudentFiles.Any(f => f.Name == "ShopUtils.cpp"));
        Assert.AreEqual(72, submission.BuildLog!.Single().Number);
    }

    [TestMethod]
    public void Open_OldMidtermPractical_OpensHighScoreTable()
    {
        Write("Midterm_Practical_Highscore/HighScore_Table/Helper.cpp");
        Write("Midterm_Practical_Highscore/HighScore_Table/HighScore_Table.cpp");
        Write("Midterm_Practical_Highscore/HighScore_Table/Aaa.cpp");

        var submission = Submissions.Open(Assignment("Midterm_Practical_Highscore"));

        Assert.AreEqual("HighScore_Table.cpp", submission.PrimaryFile!.Name);
    }

    [TestMethod]
    public void Open_UnknownLayout_FallsBackToFirstStudentFile()
    {
        Write("PracticalNew/Main.cpp");

        Assert.AreEqual("Main.cpp", Submissions.Open(Assignment("PracticalNew")).PrimaryFile!.Name);
    }

    [TestMethod]
    public void Open_MissingBuildLogAndResults_AreReportedNotThrown()
    {
        Write("Lab 2/Submission.cpp");

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsNull(submission.BuildLog);
        Assert.IsNull(submission.Results);
        Assert.IsFalse(submission.HasOutputLog);
        Assert.AreEqual(0, submission.Problems.Count);
    }

    private const string ValidResults = "{\"name\": \"Lab 2\", \"results\": []}";

    [TestMethod]
    public void Open_MissingResultsJson_IsUntested()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/output.log");

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsTrue(submission.IsUntested);
        Assert.IsNull(submission.Results);
    }

    [TestMethod]
    public void Open_MissingOutputLog_IsUntested()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/results.json", ValidResults);

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsTrue(submission.IsUntested);
        Assert.IsFalse(submission.HasOutputLog);
    }

    [TestMethod]
    public void Open_ResultsJsonAndOutputLog_IsNotUntested()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/results.json", ValidResults);
        Write("Lab 2/deep/er/output.log");

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsFalse(submission.IsUntested);
        Assert.IsTrue(submission.HasOutputLog);
    }

    [TestMethod]
    public void Open_UnreadableResultsJsonWithOutputLog_IsNotUntested()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/results.json", "{ not json");
        Write("Lab 2/output.log");

        Assert.IsFalse(Submissions.Open(Assignment("Lab 2")).IsUntested);
    }

    [TestMethod]
    public void Open_NoStudentFiles_ReportsFolderProblem()
    {
        Write("Lab 2/Utility.h");

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsNull(submission.PrimaryFile);
        CollectionAssert.Contains(submission.Problems.ToList(), "There may be a problem with the folder structure.");
    }

    [TestMethod]
    public void Open_BrokenResultsJson_IsReported()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/results.json", "{ not json");

        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.IsNull(submission.Results);
        CollectionAssert.Contains(submission.Problems.ToList(), "The autograder's results.json could not be read.");
    }

    [TestMethod]
    public void Open_LockedResultsAndBuildLog_AreReported()
    {
        Write("Lab 2/Submission.cpp");
        Write("Lab 2/results.json", ValidResults);
        Write("Lab 2/hdkvkt.txt");

        using var results = new FileStream(Path.Combine(_student, "Lab 2", "results.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        using var buildLog = new FileStream(Path.Combine(_student, "Lab 2", "hdkvkt.txt"), FileMode.Open, FileAccess.Read, FileShare.None);
        var submission = Submissions.Open(Assignment("Lab 2"));

        Assert.AreEqual("Submission.cpp", submission.PrimaryFile!.Name);
        CollectionAssert.AreEqual(
            new[] { "The autograder's results.json could not be read.", "The build log could not be read." }, submission.Problems.ToArray());
    }

    [TestMethod]
    public void Open_FindsViolations_AndMarkersOnlyWhenGivenAMarkerSet()
    {
        Write("Lab 2/Submission.cpp", "auto total_bx = 1;");
        Write("Lab 2/Utility.h", "auto hidden_bx = 1;");
        var markerSet = MarkerSet.Parse("""{ "markers": { "bx": "Lab 2" } }""");

        var submission = Submissions.Open(Assignment("Lab 2"), markerSet);

        Assert.AreEqual(1, submission.Violations.Total, "starter files are not checked");
        CollectionAssert.AreEqual(new[] { "the <code>auto</code> keyword" }, submission.ViolationNames.ToArray());
        CollectionAssert.AreEqual(new[] { "total_bx" }, submission.Markers.Terms.ToArray());
        Assert.AreEqual(0, Submissions.Open(Assignment("Lab 2")).Markers.Total);
    }
}
