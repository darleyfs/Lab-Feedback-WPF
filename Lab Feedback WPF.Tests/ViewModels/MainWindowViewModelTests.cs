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
    private readonly FakeUnzip _unzip = new FakeUnzip().Student("A", Oct1).Student("B", Oct5);
    private readonly Student _ada = new("Ada", "Lovelace", "1", "A");
    private readonly Student _bob = new("Bob", "Babbage", "2", "B");
    private Extractions _extractions = null!;
    private MainWindowViewModel _vm = null!;

    [TestInitialize]
    public void CreateViewModel()
    {
        _extractions = new Extractions(_unzip.Prepare);
        _vm = new MainWindowViewModel(_extractions);
    }

    private string[] Listed() => _vm.Assignments.Select(a => a.Name!).ToArray();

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
}
