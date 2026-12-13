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
    private readonly FakeUnzip _unzip = new FakeUnzip().Student("A", Oct1).Student("B", Oct5).Student("J", Oct1, Oct5);
    private readonly Student _ada = new("Ada", "Lovelace", "1", "A");
    private readonly Student _bob = new("Bob", "Babbage", "2", "B");
    private readonly Student _jane = new("Jane", "Smith", "3", "J");
    private readonly List<string> _toasts = new();
    private Extractions _extractions = null!;
    private MainWindowViewModel _vm = null!;

    [TestInitialize]
    public void CreateViewModel()
    {
        _extractions = new Extractions(_unzip.Prepare);
        _vm = new MainWindowViewModel(_extractions);
        _vm.Toast += _toasts.Add;
    }

    private string[] Listed() => _vm.Assignments.Select(a => a.Name!).ToArray();

    private void CancelJanes(string time) =>
        _extractions.Cancel(_extractions.Cards.Single(c => c.Title == $"Smith, Jane · {time}"));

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
    public void CancellingOneOfTwoAttempts_ToastsTheOneLeftZipped_AndListsWhatWasUnzipped()
    {
        _vm.SelectedStudent = _jane;

        CancelJanes("Oct 1, 10:00 AM");
        _unzip.Finish("J", Oct5);

        CollectionAssert.AreEqual(new[] { "1 attempt wasn't unzipped. Select Smith, Jane again to finish them." }, _toasts);
        CollectionAssert.AreEqual(new[] { Oct5 }, Listed());
    }

    [TestMethod]
    public void CancellingTheLatestAttempt_ToastsThatItWasntUnzipped()
    {
        _vm.SelectedStudent = _ada;

        _extractions.CancelAll();

        CollectionAssert.AreEqual(new[] { "Lovelace, Ada's latest attempt wasn't unzipped. Select them again to finish it." }, _toasts);
    }

    [TestMethod]
    public void CancelAll_ToastsEveryAttemptLeftZipped()
    {
        _vm.SelectedStudent = _jane;

        _extractions.CancelAll();

        CollectionAssert.AreEqual(new[] { "2 attempts weren't unzipped. Select Smith, Jane again to finish them." }, _toasts);
    }

    [TestMethod]
    public void SelectingTheStudentAgainAfterACancel_FinishesThem_WithoutAToast()
    {
        _vm.SelectedStudent = _jane;
        CancelJanes("Oct 1, 10:00 AM");
        _unzip.Finish("J", Oct5);
        _toasts.Clear();

        _vm.SelectedStudent = _bob;
        _unzip.Finish("B", Oct5);
        _vm.SelectedStudent = _jane;
        _unzip.Finish("J", Oct1);

        CollectionAssert.Contains(Listed(), Oct1, "the cancelled attempt was unzipped");
        Assert.AreEqual(0, _toasts.Count, "nothing is left zipped");
    }

    [TestMethod]
    public void StudentDeselectedBeforeTheirRunEnds_GetsNoToast()
    {
        _vm.SelectedStudent = _jane;
        _vm.SelectedStudent = _bob;

        CancelJanes("Oct 1, 10:00 AM");
        _unzip.Finish("J", Oct5);

        Assert.AreEqual(0, _toasts.Count);
    }
}
