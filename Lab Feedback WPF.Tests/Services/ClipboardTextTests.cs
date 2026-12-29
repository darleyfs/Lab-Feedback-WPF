using System.Runtime.InteropServices;
using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class ClipboardTextTests
{
    [TestMethod]
    public void TryCopy_BusyTwice_CopiesOnce()
    {
        var copied = new List<string>();
        var busy = 2;

        var succeeded = ClipboardText.TryCopy("feedback", text =>
        {
            if (busy-- > 0) throw new COMException("OpenClipboard Failed");
            copied.Add(text);
        });

        Assert.IsTrue(succeeded);
        CollectionAssert.AreEqual(new[] { "feedback" }, copied);
    }

    [TestMethod]
    public void TryCopy_AlwaysBusy_ReturnsFalse() =>
        Assert.IsFalse(ClipboardText.TryCopy("feedback", _ => throw new COMException("OpenClipboard Failed")));
}
