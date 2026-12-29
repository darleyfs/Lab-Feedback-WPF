using Lab_Feedback_WPF.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestResult = Lab_Feedback_WPF.Models.TestResult;

namespace Lab_Feedback_WPF_Tests.Models;

[TestClass]
public class FeedbackSheetTests
{
    // Two 10-point tests, one passed and one half done: 15 / 20 (75%).
    private static FeedbackSheet Loaded()
    {
        var sheet = new FeedbackSheet();
        sheet.Load(new LabResults
        {
            Name = "Lab 3",
            Results =
            {
                new TestResult { Name = "Add", Description = "Adds two numbers", PointsTotal = 10, PointsReceived = 10 },
                new TestResult { Name = "Divide", Description = "Divides safely", PointsTotal = 10, PointsReceived = 5 }
            }
        });
        return sheet;
    }

    private static Deduction Tick(FeedbackSheet sheet, string label)
    {
        var deduction = sheet.Deductions.Single(d => d.Label == label);
        deduction.IsApplied = true;
        return deduction;
    }

    // ─── Grade ────────────────────────────────────────────────────────────────

    [TestMethod]
    public void Load_StartsFromAutograderPoints()
    {
        var sheet = Loaded();

        Assert.AreEqual(15f, sheet.FinalGrade);
        Assert.AreEqual(20f, sheet.Possible);
        Assert.AreEqual(75f, sheet.Percentage);
    }

    [TestMethod]
    public void Deductions_SubtractPoints_AndNeverGoBelowZero()
    {
        var sheet = Loaded();

        Tick(sheet, "Method has multiple returns");
        Assert.AreEqual(5f, sheet.FinalGrade);

        Tick(sheet, "Method lacks descriptive comments");
        Assert.AreEqual(0f, sheet.FinalGrade);
    }

    [TestMethod]
    public void AutoZero_MakesGradeZero()
    {
        var sheet = Loaded();

        Tick(sheet, "Violates external resource policy");

        Assert.IsTrue(sheet.IsAutoZero);
        Assert.IsFalse(sheet.IsResubmit);
        Assert.AreEqual(0f, sheet.FinalGrade);
    }

    [TestMethod]
    public void RemovingBadSubmission_KeepsOtherAutoZero()
    {
        var sheet = Loaded();
        Tick(sheet, "Violates external resource policy");
        var bad = Tick(sheet, "Bad submission");

        bad.IsApplied = false;

        Assert.IsTrue(sheet.IsAutoZero, "The external-resource zero still applies");
        Assert.AreEqual(0f, sheet.FinalGrade);
    }

    [TestMethod]
    public void Load_ResetsDeductionsAndPoints()
    {
        var sheet = Loaded();
        Tick(sheet, "Bad submission");
        sheet.Rows[1].GradedPoints = 0;

        sheet.Load(new LabResults { Results = { new TestResult { Name = "Add", PointsTotal = 10, PointsReceived = 8 } } });

        Assert.IsFalse(sheet.Deductions.Any(d => d.IsApplied));
        Assert.AreEqual(8f, sheet.FinalGrade);
    }

    // The deductions LabTester's Results.h writes, in its exact JSON shape.
    private static LabResults FromLabTester(params string[] titles) =>
        System.Text.Json.JsonSerializer.Deserialize<LabResults>(
            "{\"name\": \"Lab 3\", \"results\": [{\"name\": \"Add\", \"pointsTotal\": 10, \"pointsReceived\": 10}], " +
            "\"deductions\": [" + string.Join(", ", titles.Select(t => $"{{\"title\": \"{t}\", \"penalty\": 10}}")) + "]}")!;

    private static string[] Ticked(FeedbackSheet sheet) =>
        sheet.Deductions.Where(d => d.IsApplied).Select(d => d.Label).ToArray();

    [TestMethod]
    public void Load_TicksDeductionsTheAutograderFound()
    {
        var sheet = new FeedbackSheet();

        sheet.Load(FromLabTester(
            "No method may not contain multiple return statements.",
            "All methods must contain description comments.",
            "Late"));

        CollectionAssert.AreEqual(new[] { "Method has multiple returns", "Method lacks descriptive comments" }, Ticked(sheet));
        Assert.AreEqual(0f, sheet.FinalGrade);
    }

    [TestMethod]
    public void Load_TicksPolicyZeroForAnyBannedFeature()
    {
        foreach (var title in new[]
        {
            "C++ pointers cannot be used in PG1. Please review the External Resource Policy.",
            "The const keyword cannot be used in PG1. Please review the External Resource Policy.",
            "C++ references cannot be used in PG1. Please review the External Resource Policy."
        })
        {
            var sheet = new FeedbackSheet();
            sheet.Load(FromLabTester(title, title));

            CollectionAssert.AreEqual(new[] { "Violates external resource policy" }, Ticked(sheet), title);
        }
    }

    [TestMethod]
    public void Load_UntestedSubmission_TicksOnlyUntested()
    {
        var sheet = new FeedbackSheet();

        sheet.Load(FromLabTester("No method may not contain multiple return statements."), isUntested: true);

        CollectionAssert.AreEqual(new[] { "Untested submission" }, Ticked(sheet));
    }

    [TestMethod]
    public void Band_UsesFullCloseLowThresholds()
    {
        Assert.AreEqual(ScoreBand.Full, FeedbackSheet.Band(10, 10));
        Assert.AreEqual(ScoreBand.Close, FeedbackSheet.Band(7, 10));
        Assert.AreEqual(ScoreBand.Low, FeedbackSheet.Band(6.9f, 10));
        Assert.AreEqual(ScoreBand.Unscored, FeedbackSheet.Band(0, 0));
    }

    [TestMethod]
    public void ScoreColor_FollowsGradeFormBands()
    {
        Assert.AreEqual("rgb(0, 199, 199)", FeedbackSheet.ScoreColor(10, 10));
        Assert.AreEqual("rgb(0, 194, 0)", FeedbackSheet.ScoreColor(17.8f, 20));
        Assert.AreEqual("rgb(206, 134, 0)", FeedbackSheet.ScoreColor(4.5f, 10));
        Assert.AreEqual("rgb(161, 0, 0)", FeedbackSheet.ScoreColor(4.4f, 10));
        Assert.AreEqual("rgb(0, 199, 199)", FeedbackSheet.ScoreColor(0, 0));
    }

    // ─── Remarks ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void DefaultRemarks_FollowTheFinalGrade()
    {
        var sheet = Loaded();
        Assert.AreEqual("<p>Good job on this assignment!</p>", sheet.DefaultRemarks("Ada")); // 75%

        sheet.Rows[1].GradedPoints = 6;
        Assert.AreEqual("<p>Great job on this assignment!</p>", sheet.DefaultRemarks("Ada")); // 80%

        sheet.Rows[1].GradedPoints = 10;
        Assert.AreEqual("<p>Excellent job on this assignment!</p>", sheet.DefaultRemarks("Ada")); // 100%

        Tick(sheet, "Method has multiple returns");
        Assert.AreEqual("<p>Good work on this assignment!</p>", sheet.DefaultRemarks("Ada")); // 50% after the deduction
    }

    [TestMethod]
    public void DefaultRemarks_ExplainAutoZeros()
    {
        var sheet = Loaded();

        Tick(sheet, "Violates external resource policy");
        StringAssert.Contains(sheet.DefaultRemarks("Ada"), "External Research Use Policy");
        StringAssert.Contains(sheet.DefaultRemarks("Ada"), "no resubmissions are allowed");

        Tick(sheet, "Bad submission");
        StringAssert.StartsWith(sheet.DefaultRemarks("Ada"), "<p>Hey Ada,</p>");
        StringAssert.Contains(sheet.DefaultRemarks("Ada"), "<em>Required Software</em>");
    }

    [TestMethod]
    public void DefaultRemarks_PolicyZeroListsTheViolationsFound()
    {
        var sheet = new FeedbackSheet();
        sheet.Load(new LabResults(), violationNames: new[] { "the <code>const</code> keyword", "C++ references", "iterators" });

        Tick(sheet, "Violates external resource policy");

        StringAssert.StartsWith(sheet.DefaultRemarks("Ada"),
            "<p>Unfortunately, this assignment contains the <code>const</code> keyword, C++ references, and " +
            "iterators, which the External Research Use Policy outlines as not being usable within the course.");

        sheet.Load(new LabResults(), violationNames: new[] { "C++ references" });
        Tick(sheet, "Violates external resource policy");
        StringAssert.StartsWith(sheet.DefaultRemarks("Ada"),
            "<p>Unfortunately, this assignment contains C++ references, which the External");
    }

    [TestMethod]
    public void DefaultRemarks_UntestedSubmissionAddressesTheStudent()
    {
        var sheet = Loaded();

        Tick(sheet, "Untested submission");

        Assert.IsTrue(sheet.IsResubmit);
        StringAssert.StartsWith(sheet.DefaultRemarks("Ada"), "<p>Hey Ada,</p>");
        StringAssert.Contains(sheet.DefaultRemarks("Ada"), "<code>output.log</code>");
    }

    [TestMethod]
    public void Load_Untested_StartsWithUntestedSubmissionApplied()
    {
        var sheet = Loaded();

        sheet.Load(new LabResults(), isUntested: true);

        Assert.AreEqual("Untested submission", sheet.Deductions.Single(d => d.IsApplied).Label);
    }

    // ─── Feedback HTML ────────────────────────────────────────────────────────

    [TestMethod]
    public void ToHtml_HasEachTestDeductionsAndFinalGrade()
    {
        var sheet = Loaded();
        Tick(sheet, "Method has multiple returns");

        var html = sheet.ToHtml("Ada", "<p>Hi</p>");

        StringAssert.Contains(html, "<span class=\"student\">Ada</span>");
        StringAssert.Contains(html, "<span class=\"intro\"><p>Hi</p></span>");
        StringAssert.Contains(html, "Add: <span style=\"color: rgb(0, 199, 199);\">10.0/10.0</span>");
        StringAssert.Contains(html, "Divide: <span style=\"color: rgb(206, 134, 0);\">5.0/10.0</span>");
        StringAssert.Contains(html, "<strong>-10pts:</strong> Method has multiple returns");
        StringAssert.Contains(html, "Final Grade: <span class=\"grade\">5.0</span>/20");
        Assert.IsFalse(html.Contains("<table"), "No comments means no comment blocks");
    }

    [TestMethod]
    public void ToHtml_AutoZeroListsHundredPointDeduction()
    {
        var sheet = Loaded();
        Tick(sheet, "Violates external resource policy");

        var html = sheet.ToHtml("Ada", "");

        StringAssert.Contains(html, "<strong>-100pts:</strong> Violates external resource policy");
        StringAssert.Contains(html, "Final Grade: <span class=\"grade\">0.0</span>/20");
    }

    [TestMethod]
    public void ToHtml_BadSubmissionIsJustTheRemarks()
    {
        var sheet = Loaded();
        Tick(sheet, "Bad submission");

        Assert.AreEqual("<p>Please resubmit.</p>", sheet.ToHtml("Ada", "<p>Please resubmit.</p>"));
    }

    [TestMethod]
    public void ToHtml_EscapesAutograderText_AndKeepsTheGradersHtml()
    {
        var sheet = new FeedbackSheet();
        sheet.Load(new LabResults
        {
            Results =
            {
                new TestResult { Name = "Fill & Print", PointsTotal = 10, Requirements = { new Requirement { Id = "include", Label = "Includes <iostream>" } } },
                new TestResult { Name = "Sort", Description = "Takes vector<int>", PointsTotal = 10, Comments = "<em>Nice</em>" }
            }
        });

        var html = sheet.ToHtml("Ada", "<p>Hi</p>");

        StringAssert.Contains(html, "Fill &amp; Print:");
        StringAssert.Contains(html, "Includes &lt;iostream&gt;");
        StringAssert.Contains(html, "Takes vector&lt;int&gt;");
        StringAssert.Contains(html, "<p>Hi</p>");
        StringAssert.Contains(html, "<em>Nice</em>");
    }

    [TestMethod]
    public void ToHtml_NothingLoaded_IsEmpty()
    {
        Assert.AreEqual(string.Empty, new FeedbackSheet().ToHtml("Ada", "<p>Hi</p>"));
    }
}
