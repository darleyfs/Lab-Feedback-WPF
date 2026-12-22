using System.Security.AccessControl;
using System.Security.Principal;
using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class ClassFolderTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"class_folder_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private ClassFolder Load(params string[] folders)
    {
        foreach (var folder in folders)
            Directory.CreateDirectory(Path.Combine(_root, folder));
        return ClassFolder.Load(_root);
    }

    private static string[] LastNames(ClassFolder folder) => folder.Students.Select(s => s.LastName).ToArray();

    [TestMethod]
    public void FlatStudentFolders_HaveNoSection()
    {
        var folder = Load("Smith_John-0001234567", "Doe_Jane-0007654321");

        CollectionAssert.AreEqual(new[] { "Doe", "Smith" }, LastNames(folder));
        Assert.IsTrue(folder.Students.All(s => s.Section == string.Empty));
        Assert.AreEqual("0001234567", folder.Students[1].IdNumber);
    }

    [TestMethod]
    public void SectionFolders_TagEachStudent_OrderedBySectionThenLastName()
    {
        var folder = Load("04/Adams_Amy-3", "01/Smith_John-1", "01/Doe_Jane-2");

        CollectionAssert.AreEqual(new[] { "Doe", "Smith", "Adams" }, LastNames(folder));
        CollectionAssert.AreEqual(new[] { "01", "01", "04" }, folder.Students.Select(s => s.Section).ToArray());
    }

    [TestMethod]
    public void GradebookBesideTheStudents_IsLoaded_AndIsNotAStudent()
    {
        Directory.CreateDirectory(Path.Combine(_root, "01"));
        File.WriteAllText(Path.Combine(_root, "01", "Gradebook_01.csv"),
            "ID,Activity,Actual Grade,Best Possible,Status\n0001,Smith John,0,40,ACTIVE\n");

        var folder = Load("01/Smith_John-0001");

        Assert.AreEqual(1, folder.Students.Count);
        Assert.AreEqual("Smith John", folder.Gradebook.Records.Single().Name);
        Assert.AreEqual(0, folder.Skipped.Count);
    }

    [TestMethod]
    public void StrayFolderInASection_IsSkipped_AndEveryoneElseLoads()
    {
        var folder = Load("01/Adams_Amy-0001", "01/Extras", "01/Zed_Zoe-0003", "02/Young_Yan-0004");

        CollectionAssert.AreEqual(new[] { "Adams", "Zed", "Young" }, LastNames(folder));
        CollectionAssert.AreEqual(new[] { Path.Combine("01", "Extras") }, folder.Skipped.ToArray());
    }

    [TestMethod]
    public void StrayFolderBesideFlatStudents_IsSkipped()
    {
        var folder = Load("Adams_Amy-0001", "Extras", "Zed_Zoe-0003");

        CollectionAssert.AreEqual(new[] { "Adams", "Zed" }, LastNames(folder));
        CollectionAssert.AreEqual(new[] { "Extras" }, folder.Skipped.ToArray());
    }

    [TestMethod]
    [DataRow("Baker_Mary-Jane-0002", "Baker", "Mary-Jane", "0002")]
    [DataRow("Smith-Jones_Al-0005", "Smith-Jones", "Al", "0005")]
    [DataRow("Cruz_Ana_Maria-0006", "Cruz", "Ana_Maria", "0006")]
    public void StudentFolderName_GivesNameAndId(string name, string last, string first, string id)
    {
        var student = Load(Path.Combine("01", name)).Students.Single();

        Assert.AreEqual((last, first, id), (student.LastName, student.FirstName, student.IdNumber));
    }

    [TestMethod]
    public void UnreadableSection_IsSkipped_AndTheOthersLoad()
    {
        Directory.CreateDirectory(Path.Combine(_root, "01"));

        var folder = LoadWhileDenied(Path.Combine(_root, "01"), "02/Young_Yan-0004");

        CollectionAssert.AreEqual(new[] { "Young" }, LastNames(folder));
        CollectionAssert.AreEqual(new[] { "01" }, folder.Skipped.ToArray());
    }

    [TestMethod]
    public void UnreadableClassFolder_IsReported()
    {
        var folder = LoadWhileDenied(_root);

        Assert.AreEqual(0, folder.Students.Count);
        CollectionAssert.AreEqual(new[] { _root }, folder.Skipped.ToArray());
    }

    [TestMethod]
    public void SectionThatIsABrokenLink_IsSkipped_AndTheOthersLoad()
    {
        var link = Path.Combine(_root, "01");
        var target = Directory.CreateDirectory(_root + "_target");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target.FullName}\"")
            { CreateNoWindow = true })!.WaitForExit();
        target.Delete();
        Assert.AreNotEqual((FileAttributes)(-1), new DirectoryInfo(link).Attributes, "the link was made");

        try
        {
            var folder = Load("02/Young_Yan-0004");

            CollectionAssert.AreEqual(new[] { "Young" }, LastNames(folder));
            CollectionAssert.AreEqual(new[] { "01" }, folder.Skipped.ToArray());
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    /// <summary>Loads the class folder while <paramref name="denied"/> exists but can't be listed.</summary>
    private ClassFolder LoadWhileDenied(string denied, params string[] folders)
    {
        var section = new DirectoryInfo(denied);
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var deny = new FileSystemAccessRule(everyone, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = section.GetAccessControl();
        security.AddAccessRule(deny);
        section.SetAccessControl(security);
        try
        {
            return Load(folders);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            section.SetAccessControl(security);
        }
    }

    [TestMethod]
    public void MissingClassFolder_IsReported()
    {
        var missing = Path.Combine(_root, "gone");

        var folder = ClassFolder.Load(missing);

        Assert.AreEqual(0, folder.Students.Count);
        CollectionAssert.AreEqual(new[] { missing }, folder.Skipped.ToArray());
    }
}
