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
    public void RestoreSynchronizationContext() => SynchronizationContext.SetSynchronizationContext(null);

    private string[] Listed() => _vm.Assignments.Select(a => a.Name!).ToArray();

    private void CancelJanes() =>
        _extractions.Cancel(_extractions.Cards.Single(c => c.Title == "Smith, Jane · Oct 5, 10:00 AM"));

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
