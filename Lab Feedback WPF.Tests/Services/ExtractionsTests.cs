using System.IO.Compression;
using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Lab_Feedback_WPF_Tests.Services.FakeUnzip;

namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class ExtractionsTests
{
    private const string AdaOct1 = "Ada · Oct 1, 10:00 AM";
    private const string AdaOct5 = "Ada · Oct 5, 10:00 AM";
    private const string BobOct1 = "Bob · Oct 1, 10:00 AM";

    private readonly FakeUnzip _unzip = new();
    private readonly List<bool> _busy = new();
    private Extractions _owner = null!;

    [TestInitialize]
    public void CreateOwner()
    {
        _owner = new Extractions(_unzip.Prepare);
        _owner.BusyChanged += _busy.Add;
    }

    private ExtractionCard Card(string title) => _owner.Cards.Single(c => c.Title == title);

    private static void AssertLive(CancellationToken token)
    {
        Assert.AreNotEqual(CancellationToken.None, token);
        Assert.IsTrue(token.CanBeCanceled);
        Assert.IsFalse(token.IsCancellationRequested);
    }

    private static string[] Names(PreparedStudent prepared) =>
        prepared.Assignments.Select(a => a.Name!).ToArray();

    [TestMethod]
    public async Task OverlappingStudents_AllGetCardsInOneOwner_AndEachRunsToCompletion()
    {
        _unzip.Student("A", Oct1, Oct5).Student("B", Oct1);

        var a = _owner.PrepareAsync("A", "Ada");
        var b = _owner.PrepareAsync("B", "Bob");

        CollectionAssert.AreEquivalent(new[] { AdaOct1, AdaOct5, BobOct1 }, _owner.Cards.Select(c => c.Title).ToArray());
        Assert.AreEqual(CardStatus.Running, Card(AdaOct1).Status);
        Assert.AreEqual(CardStatus.Waiting, Card(AdaOct5).Status, "a student's attempts unzip in order");
        Assert.AreEqual(CardStatus.Running, Card(BobOct1).Status, "students run side by side");
        Assert.AreEqual(3, _owner.Running);

        _unzip.Finish("B", Oct1);
        _unzip.Finish("A", Oct1);
        Assert.AreEqual(CardStatus.Running, Card(AdaOct5).Status);
        _unzip.Finish("A", Oct5);

        CollectionAssert.AreEqual(new[] { Oct1, Oct5 }, Names(await a));
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await b));
        CollectionAssert.AreEqual(new[] { true, false }, _busy);
    }

    [TestMethod]
    public async Task StudentStartedAfterAnotherFinished_GetsACardAndALiveToken()
    {
        _unzip.Student("A", Oct1).Student("B", Oct1);
        var a = _owner.PrepareAsync("A", "Ada");
        _unzip.Finish("A", Oct1);
        await a;
        Assert.AreEqual(0, _owner.Cards.Count, "the dialog reopens empty");

        var b = _owner.PrepareAsync("B", "Bob");

        Assert.AreEqual(BobOct1, _owner.Cards.Single().Title);
        AssertLive(_unzip.Tokens.Last());
        CollectionAssert.AreEqual(new[] { true, false, true }, _busy, "the dialog shows again");
        _unzip.Finish("B", Oct1);
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await b));
    }

    [TestMethod]
    public async Task StudentStartedAsTheOwnerGoesIdle_GetsACardAndALiveToken()
    {
        _unzip.Student("A", Oct1).Student("B", Oct1);
        Task<PreparedStudent>? b = null;
        _owner.BusyChanged += busy => { if (!busy && b == null) b = _owner.PrepareAsync("B", "Bob"); };

        var a = _owner.PrepareAsync("A", "Ada");
        _unzip.Finish("A", Oct1);
        await a;

        Assert.AreEqual(BobOct1, _owner.Cards.Single().Title);
        AssertLive(_unzip.Tokens.Last());
        CollectionAssert.AreEqual(new[] { true, false, true }, _busy);
        _unzip.Finish("B", Oct1);
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await b!));
    }

    [TestMethod]
    public async Task CancellingOneCard_CancelsOnlyThatAttempt()
    {
        _unzip.Student("A", Oct1, Oct5).Student("B", Oct1);
        var a = _owner.PrepareAsync("A", "Ada");
        var b = _owner.PrepareAsync("B", "Bob");

        _owner.Cancel(Card(AdaOct1));

        Assert.AreEqual(CardStatus.Cancelled, Card(AdaOct1).Status);
        Assert.AreEqual(CardStatus.Running, Card(AdaOct5).Status, "the student's next attempt still runs");
        Assert.AreEqual(CardStatus.Running, Card(BobOct1).Status, "other students keep running");
        Assert.AreEqual(2, _owner.Running);
        CollectionAssert.AreEqual(new[] { true }, _busy, "the dialog stays open");

        _unzip.Finish("A", Oct5);
        _unzip.Finish("B", Oct1);
        CollectionAssert.AreEqual(new[] { Oct5 }, Names(await a));
        Assert.AreEqual(1, (await a).AttemptsLeftZipped);
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await b));
        Assert.AreEqual(0, (await b).AttemptsLeftZipped);
    }

    [TestMethod]
    public async Task CancelAll_CancelsEveryCard_GoesIdle_AndLaterStudentsGetLiveTokens()
    {
        _unzip.Student("A", Oct1, Oct5).Student("B", Oct1).Student("C", Oct1);
        var a = _owner.PrepareAsync("A", "Ada");
        var b = _owner.PrepareAsync("B", "Bob");

        _owner.CancelAll();

        Assert.AreEqual(0, (await a).Assignments.Count + (await b).Assignments.Count);
        Assert.IsTrue(_unzip.Tokens.All(t => t.IsCancellationRequested));
        CollectionAssert.AreEqual(new[] { true, false }, _busy);
        Assert.AreEqual(0, _owner.Cards.Count);

        var c = _owner.PrepareAsync("C", "Cy");
        AssertLive(_unzip.Tokens.Last());
        _unzip.Finish("C", Oct1);
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await c));
    }

    [TestMethod]
    public async Task ClosingMidRun_CancelAll_CancelsEveryRunningCardOfEveryStudent()
    {
        _unzip.Student("A", Oct1, Oct5).Student("B", Oct1, Oct5);
        var a = _owner.PrepareAsync("A", "Ada");
        var b = _owner.PrepareAsync("B", "Bob");
        _unzip.Finish("A", Oct1);
        var unfinished = _unzip.Tokens.Skip(1).ToList();

        _owner.CancelAll();

        Assert.IsTrue(unfinished.All(t => t.IsCancellationRequested), "both students' running and waiting attempts");
        CollectionAssert.AreEqual(new[] { Oct1 }, Names(await a), "the attempt that finished is kept");
        Assert.AreEqual(0, (await b).Assignments.Count);
        CollectionAssert.AreEqual(new[] { true, false }, _busy);
        Assert.AreEqual(0, _owner.Cards.Count);
    }

    [TestMethod]
    public async Task GoesIdleExactlyOnce_WhenEveryCardHasFinishedFailedOrBeenCancelled()
    {
        _unzip.Student("A", Oct1, Oct5).Student("B", Oct1);
        var a = _owner.PrepareAsync("A", "Ada");
        var b = _owner.PrepareAsync("B", "Bob");

        _unzip.Finish("A", Oct1);
        _unzip.Fail("B", Oct1);
        Assert.AreEqual(CardStatus.Failed, Card(BobOct1).Status);
        CollectionAssert.AreEqual(new[] { true }, _busy, "one attempt is still running");

        _owner.Cancel(Card(AdaOct5));
        await Task.WhenAll(a, b);

        CollectionAssert.AreEqual(new[] { true, false }, _busy);
        _owner.CancelAll();
        CollectionAssert.AreEqual(new[] { true, false }, _busy, "nothing left to end");
    }

    [TestMethod]
    public async Task PrepareThatThrows_StillEndsItsCards()
    {
        var owner = new Extractions(async (_, createProgress) =>
        {
            createProgress().AddOperation("x", Oct1, 1);
            await Task.Yield();
            throw new IOException("disk gone");
        });
        var busy = new List<bool>();
        owner.BusyChanged += busy.Add;

        await Assert.ThrowsExceptionAsync<IOException>(() => owner.PrepareAsync("A", "Ada"));

        CollectionAssert.AreEqual(new[] { true, false }, busy);
        Assert.AreEqual(0, owner.Cards.Count);
    }

    [TestMethod]
    public async Task SelectingAStudentStillUnzipping_AwaitsTheSameRun()
    {
        _unzip.Student("A", Oct1);

        var first = _owner.PrepareAsync("A", "Ada");
        var again = _owner.PrepareAsync("a", "Ada");

        Assert.AreSame(first, again);
        CollectionAssert.AreEqual(new[] { "A" }, _unzip.Calls, "never a second extraction on the same folder");
        Assert.AreEqual(1, _owner.Cards.Count);
        _unzip.Finish("A", Oct1);
        await first;

        await _owner.PrepareAsync("A", "Ada");
        Assert.AreEqual(2, _unzip.Calls.Count, "a finished run is not reused");
    }

    [TestMethod]
    public void CardTitle_NamesTheStudentAndWhenTheAttemptWasUploaded()
    {
        _unzip.Student("A", Oct1, "submission_2_at_2026-12-10_17-40-01");

        _owner.PrepareAsync("A", "Smith, Jane");

        CollectionAssert.AreEqual(new[] { "Smith, Jane · Oct 1, 10:00 AM", "Smith, Jane · Dec 10, 5:40 PM" },
            _owner.Cards.Select(c => c.Title).ToArray());
    }

    [TestMethod]
    public void CardTitle_WithoutAnAttemptFolder_IsTheNameAlone()
    {
        _unzip.Student("A", "Smith_Jane-123");

        _owner.PrepareAsync("A", "Smith, Jane");

        Assert.AreEqual("Smith, Jane", _owner.Cards.Single().Title);
    }

    [TestMethod]
    public void Card_ShowsPercentAndCurrentFile()
    {
        _unzip.Student("A", Oct1);
        _owner.PrepareAsync("A", "Ada");
        var card = Card(AdaOct1);
        Assert.AreEqual(0, card.Percent);
        Assert.AreEqual("Extracting: a.zip", card.CurrentFile);

        _owner.Cancel(card);

        Assert.AreEqual("Cancelled", card.CurrentFile);
    }

    [TestMethod]
    public async Task WithTheRealUnzip_CancelAll_KeepsEveryZipAndAttemptFolder()
    {
        var student = Path.Combine(Path.GetTempPath(), "ExtractionsTests_" + Guid.NewGuid().ToString("N"), "Lovelace_Ada-123");
        var zips = new[] { Oct1, Oct5 }.Select(attempt => Path.Combine(student, attempt, "a.zip")).ToList();
        foreach (var zip in zips)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            archive.CreateEntry("PracticalShop/PracticalShop.cpp");
        }

        try
        {
            var owner = new Extractions();
            var busy = new List<bool>();
            owner.BusyChanged += busy.Add;
            owner.Cards.CollectionChanged += (_, _) => { if (owner.Cards.Count == 2) owner.CancelAll(); };

            var prepared = await owner.PrepareAsync(student, "Lovelace, Ada");

            Assert.AreEqual(0, prepared.Assignments.Count);
            Assert.AreEqual(2, prepared.AttemptsLeftZipped);
            Assert.IsTrue(zips.All(File.Exists), "a cancelled attempt keeps its zip");
            CollectionAssert.AreEqual(new[] { true, false }, busy);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(student)!, recursive: true);
        }
    }

    [TestMethod]
    public async Task WithTheRealUnzip_CancelAllAfterTheFirstAttempt_DeletesNoAttemptFolder()
    {
        var student = Path.Combine(Path.GetTempPath(), "ExtractionsTests_" + Guid.NewGuid().ToString("N"), "Lovelace_Ada-123");
        var zips = new[] { Oct1, Oct5 }.Select(attempt => Path.Combine(student, attempt, "a.zip")).ToList();
        foreach (var zip in zips)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            archive.CreateEntry("PracticalShop/PracticalShop.cpp");
        }

        try
        {
            var owner = new Extractions();
            owner.Cards.CollectionChanged += (_, e) =>
            {
                foreach (ExtractionCard card in e.NewItems ?? Array.Empty<ExtractionCard>())
                    card.PropertyChanged += (_, p) =>
                    {
                        if (p.PropertyName == nameof(ExtractionCard.Current) && card.Current == card.TotalFiles)
                            owner.CancelAll();
                    };
            };

            await owner.PrepareAsync(student, "Lovelace, Ada");

            Assert.IsTrue(Directory.Exists(Path.Combine(student, Oct1, "PracticalShop")), "the unzipped attempt stays where it is");
            Assert.IsFalse(File.Exists(zips[0]));
            Assert.IsTrue(File.Exists(zips[1]), "the cancelled attempt keeps its zip");
            Assert.IsFalse(Directory.Exists(Path.Combine(student, "PracticalShop")), "attempts are not reduced until all are unzipped");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(student)!, recursive: true);
        }
    }
}
