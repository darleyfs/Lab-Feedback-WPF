using System.Security.AccessControl;
using System.Security.Principal;
using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;
using Lab_Feedback_WPF.ViewModels;
using Lab_Feedback_WPF_Tests.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Lab_Feedback_WPF_Tests.Services.FakeUnzip;

namespace Lab_Feedback_WPF_Tests.ViewModels;

[TestClass]
public class MainWindowViewModelTests
{
    private readonly FakeUnzip _unzip = new FakeUnzip().Student("A", Oct1).Student("B", Oct5).Student("J", Oct5);
    private readonly Student _ada = new("Ada", "Lovelace", "1", "A");
    private readonly Student _bob = new("Bob", "Babbage", "2", "B");
    private readonly Student _jane = new("Jane", "Smith", "3", "J");
    private readonly List<string> _toasts = new();
    private Extractions _extractions = null!;
    private MainWindowViewModel _vm = null!;

    [TestInitialize]
    public void CreateViewModel()
    {
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        _extractions = new Extractions(_unzip.Prepare);
        _vm = new MainWindowViewModel(_extractions);
        _vm.Toast += _toasts.Add;
    }

    [TestCleanup]
    public void Cleanup()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        if (_folder != null) Directory.Delete(Path.GetDirectoryName(_folder)!, recursive: true);
    }

    private string[] Listed() => _vm.Assignments.Select(a => a.Name!).ToArray();

    private void CancelJanes() =>
        _extractions.Cancel(_extractions.Cards.Single(c => c.Title == "Smith, Jane · Oct 5, 10:00 AM"));

    // ─── Opening an assignment ────────────────────────────────────────────────

    private string? _folder;

    private Assignment Lab2(params (string File, string Text)[] files)
    {
        _folder = Path.Combine(Path.GetTempPath(), $"open_assignment_test_{Guid.NewGuid():N}", "Lab 2");
        Directory.CreateDirectory(_folder);
        foreach (var (file, text) in files)
            File.WriteAllText(Path.Combine(_folder, file), text);
        return new Assignment("Lab 2", _folder);
    }

    [TestMethod]
    public void OpeningAnAssignment_ShowsItsPrimaryFile()
    {
        _vm.SelectedAssignment = Lab2(("Other.h", "int other;"), ("Submission.cpp", "auto x = 1;"));

        Assert.AreEqual("Submission.cpp", _vm.SelectedTab!.FileName);
        Assert.IsTrue(_vm.SelectedTab.IsSelected);
        Assert.AreEqual("auto x = 1;", _vm.SelectedFileContent);
        Assert.IsFalse(_vm.IsEmptyState);
        Assert.AreEqual(2, _vm.FileTabs.Count);
        Assert.AreEqual(1, _vm.ViolationCount);
        CollectionAssert.AreEqual(new[] { 1 }, _vm.ViolationLines.ToArray());
    }

    [TestMethod]
    public void SwitchingTabs_ShowsThatFilesCodeAndViolations()
    {
        _vm.SelectedAssignment = Lab2(("Other.h", "int a;\ngoto b;"), ("Submission.cpp", "auto x = 1;"));
        var opened = _vm.SelectedTab!;

        _vm.SelectedTab = _vm.FileTabs.Single(t => t.FileName == "Other.h");

        Assert.IsFalse(opened.IsSelected);
        Assert.AreEqual("int a;\ngoto b;", _vm.SelectedFileContent);
        CollectionAssert.AreEqual(new[] { 2 }, _vm.ViolationLines.ToArray());
    }

    [TestMethod]
    public void OpeningAnAssignment_HidesTheGradeOverview()
    {
        _vm.IsGradeOverviewVisible = true;

        _vm.SelectedAssignment = Lab2(("Submission.cpp", "int x = 1;"));

        Assert.IsFalse(_vm.IsGradeOverviewVisible);
    }

    [TestMethod]
    public void OpeningAnAssignmentWithNoStudentFiles_ToastsTheProblem_AndStaysEmpty()
    {
        _vm.SelectedStudent = _ada;
        _vm.IsGradeOverviewVisible = true;

        _vm.SelectedAssignment = Lab2(("Utility.h", ""));

        Assert.IsTrue(_vm.IsEmptyState);
        Assert.IsFalse(_vm.IsGradeOverviewVisible);
        CollectionAssert.AreEqual(new[] { "Lovelace, Ada · Lab 2: There may be a problem with the folder structure." }, _toasts);
    }

    [TestMethod]
    public void OpeningAnAssignmentWithALockedFile_OpensTheRest_AndToastsItsName()
    {
        _vm.SelectedStudent = _ada;
        var assignment = Lab2(("Other.h", "goto a;"), ("Submission.cpp", "auto x = 1;"));

        using (new FileStream(Path.Combine(_folder!, "Other.h"), FileMode.Open, FileAccess.Read, FileShare.None))
            _vm.SelectedAssignment = assignment;

        Assert.AreEqual("auto x = 1;", _vm.SelectedFileContent);
        Assert.AreEqual("Missing", _vm.StatusBuilds, "the status bar belongs to this submission");
        StringAssert.Contains(_toasts.Single(), "Other.h could not be read");
    }

    [TestMethod]
    public void OpeningAnAssignmentWithAFolderThatCannotBeRead_StaysEmpty_AndToastsWhy()
    {
        _vm.SelectedStudent = _ada;
        var assignment = Lab2(("Submission.cpp", "auto x = 1;"));
        var denied = Directory.CreateDirectory(Path.Combine(_folder!, "x64"));
        var security = denied.GetAccessControl();
        var deny = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.ListDirectory, AccessControlType.Deny);
        security.AddAccessRule(deny);
        denied.SetAccessControl(security);
        try
        {
            _vm.SelectedAssignment = assignment;
        }
        finally
        {
            security.RemoveAccessRule(deny);
            denied.SetAccessControl(security);
        }

        Assert.IsTrue(_vm.IsEmptyState);
        StringAssert.StartsWith(_toasts.Single(), "Lovelace, Ada · Lab 2 couldn't be opened.");
        StringAssert.Contains(_toasts.Single(), denied.FullName);
    }

    [TestMethod]
    public void Markers_ShowInTheStatusBar_AndNeverReachTheFeedback()
    {
        var vm = new MainWindowViewModel(_extractions, MarkerSet.Parse("""{ "markers": { "bx": "Lab 2" } }"""));

        // Tested, and with the policy zero ticked, because only that feedback names what was found.
        vm.SelectedAssignment = Lab2(("Submission.cpp", "auto total_bx = 1;"), ("output.log", ""), ("results.json", """{ "name": "Lab 2", "results": [] }"""));
        vm.GradingVM.Deductions.Single(d => d.Label == "Violates external resource policy").IsApplied = true;
        var html = vm.GradingVM.GenerateFeedbackHtml();

        Assert.AreEqual("1", vm.MarkerStatus);
        CollectionAssert.AreEqual(new[] { 1 }, vm.ViolationLines.ToArray());
        StringAssert.Contains(html, "<code>auto</code>");
        Assert.IsFalse(html.Contains("bx"));
    }

    // ─── Selecting a student ──────────────────────────────────────────────────

    [TestMethod]
    public void SelectingBWhileAUnzips_AKeepsRunning_AndAsAssignmentsNeverFillTheList()
    {
        _vm.SelectedStudent = _ada;
        _vm.SelectedStudent = _bob;

        Assert.AreEqual(CardStatus.Running, _extractions.Cards.Single(c => c.Title.StartsWith("Lovelace")).Status);
        _unzip.Finish("A", Oct1);
        Assert.AreEqual(0, _vm.Assignments.Count, "A finished after B was selected");

        _unzip.Finish("B", Oct5);
        CollectionAssert.AreEqual(new[] { Oct5 }, Listed());
    }

    [TestMethod]
    public void SelectingANewStudent_ClearsThePreviousListAtOnce()
    {
        _vm.SelectedStudent = _ada;
        _unzip.Finish("A", Oct1);
        CollectionAssert.AreEqual(new[] { Oct1 }, Listed());

        _vm.SelectedStudent = _bob;

        Assert.AreEqual(0, _vm.Assignments.Count, "B is still unzipping");
    }

    [TestMethod]
    public void SelectingAStudentStillUnzipping_AwaitsTheSameRun()
    {
        _vm.SelectedStudent = _ada;
        _vm.SelectedStudent = _bob;
        _vm.SelectedStudent = _ada;

        CollectionAssert.AreEqual(new[] { "A", "B" }, _unzip.Calls);
        _unzip.Finish("A", Oct1);
        CollectionAssert.AreEqual(new[] { Oct1 }, Listed());
    }

    [TestMethod]
    public void SelectingAStudentStillUnzipping_ListsThemAsSoonAsTheRunFinishes_EveryTime()
    {
        for (var i = 0; i < 100; i++)
        {
            var unzip = new FakeUnzip().Student("A", Oct1).Student("B", Oct5);
            var vm = new MainWindowViewModel(new Extractions(unzip.Prepare));
            vm.SelectedStudent = _ada;
            vm.SelectedStudent = _bob;
            vm.SelectedStudent = _ada;

            unzip.Finish("A", Oct1);

            Assert.AreEqual(1, vm.Assignments.Count, $"iteration {i}");
        }
    }

    [TestMethod]
    public void CancellingTheLatestAttempt_ToastsThatItWasntUnzipped()
    {
        _vm.SelectedStudent = _ada;

        _extractions.CancelAll();

        CollectionAssert.AreEqual(new[] { "Lovelace, Ada's latest attempt wasn't unzipped. Select them again to finish it." }, _toasts);
    }

    [TestMethod]
    public void AnAttemptThatFailsToUnzip_ToastsWhatWentWrong()
    {
        _vm.SelectedStudent = _ada;

        _unzip.Fail("A", Oct1);

        CollectionAssert.AreEqual(new[] { "Lovelace, Ada's latest attempt wasn't fully unzipped. Bad zip. Select them again to retry." }, _toasts);
    }

    [TestMethod]
    public void SelectingTheStudentAgainAfterACancel_FinishesThem_WithoutAToast()
    {
        _vm.SelectedStudent = _jane;
        CancelJanes();
        _toasts.Clear();

        _vm.SelectedStudent = _bob;
        _unzip.Finish("B", Oct5);
        _vm.SelectedStudent = _jane;
        _unzip.Finish("J", Oct5);

        CollectionAssert.AreEqual(new[] { Oct5 }, Listed(), "the cancelled attempt was unzipped");
        Assert.AreEqual(0, _toasts.Count, "nothing is left zipped");
    }

    [TestMethod]
    public void StudentDeselectedBeforeTheirRunEnds_GetsNoToast()
    {
        _vm.SelectedStudent = _jane;
        _vm.SelectedStudent = _bob;

        CancelJanes();

        Assert.AreEqual(0, _toasts.Count);
    }

    [TestMethod]
    public void LoadingAClassFolder_ListsTheStudents_AndToastsWhatItSkipped()
    {
        var root = Path.Combine(Path.GetTempPath(), $"class_folder_vm_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "01", "Adams_Amy-0001"));
        Directory.CreateDirectory(Path.Combine(root, "01", "Extras"));
        try
        {
            _vm.LoadFolder(root);

            Assert.AreEqual("Adams, Amy", _vm.Students.Single().FullName);
            StringAssert.Contains(_toasts.Single(), Path.Combine("01", "Extras"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void LoadingAClassFolder_WithCsvsThatCannotBeRead_LoadsTheRest_AndToastsTheirNames()
    {
        var root = Path.Combine(Path.GetTempPath(), $"class_folder_vm_test_{Guid.NewGuid():N}");
        const string gradebook = "ID,Activity,Actual Grade,Best Possible,Status\n0001234567,Smith John,0,40,ACTIVE\n";
        foreach (var section in new[] { "01", "02" })
        {
            Directory.CreateDirectory(Path.Combine(root, section, "Adams_Amy-0001"));
            File.WriteAllText(Path.Combine(root, section, "Gradebook.csv"), gradebook);
        }
        File.WriteAllText(Path.Combine(root, "reschedules.csv"), "Student Name,Student ID#\n");
        try
        {
            using (new FileStream(Path.Combine(root, "01", "Gradebook.csv"), FileMode.Open, FileAccess.Read, FileShare.None))
            using (new FileStream(Path.Combine(root, "reschedules.csv"), FileMode.Open, FileAccess.Read, FileShare.None))
                _vm.LoadFolder(root);

            Assert.AreEqual(2, _vm.Students.Count);
            Assert.AreEqual("02", _vm.GradeOverviewVM.Records.Single().Section);
            StringAssert.Contains(_toasts.Single(), Path.Combine("01", "Gradebook.csv"));
            StringAssert.Contains(_toasts.Single(), "reschedules.csv");
            Assert.IsFalse(_vm.GradeOverviewVM.SectionChecks.Single(c => c.Section == "01").GradebookFound, "no green check without its students");
            StringAssert.Contains(_vm.GradeOverviewVM.UnreadableWarning, "reschedules.csv");

            _vm.LoadFolder(root);
            Assert.AreEqual(string.Empty, _vm.GradeOverviewVM.UnreadableWarning, "refreshing clears it");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
