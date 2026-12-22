using Lab_Feedback_WPF.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Lab_Feedback_WPF_Tests.Services;

[TestClass]
public class ViolationCheckTests
{
    private static ViolationReport CheckCode(string code) =>
        ViolationCheck.Check(new Dictionary<string, string> { ["Main.cpp"] = code });

    private static int Count(string code) => CheckCode(code).Total;

    // -------------------------------------------------------------------------
    // Core word-boundary matching
    // -------------------------------------------------------------------------

    [TestMethod]
    public void ExactKeyword_IsDetected() => Assert.AreEqual(1, Count("auto x = 5;"));

    [TestMethod]
    public void KeywordPartOfLongerWord_IsNotDetected() => Assert.AreEqual(0, Count("int automatic = 0;"));

    [TestMethod]
    public void MultipleKeywordOccurrences_AllCounted() => Assert.AreEqual(2, Count("auto x = 0;\nauto y = 1;"));

    [TestMethod]
    public void Terms_AreDistinctInOrderFound() =>
        CollectionAssert.AreEqual(new[] { "auto", "&" }, CheckCode("auto x = 0;\nauto* p = &x;").Terms.ToList());

    [TestMethod]
    public void Describe_NamesEachTermForTheRemarks()
    {
        Assert.AreEqual("C++ references", ViolationCheck.Describe("&"));
        Assert.AreEqual("the <code>const</code> keyword", ViolationCheck.Describe("const"));
        Assert.AreEqual("the <code>resize()</code> method", ViolationCheck.Describe(CheckCode("v.resize(3);").Terms.Single()));
        Assert.AreEqual("<code>&lt;x&gt;</code>", ViolationCheck.Describe("<x>"));
    }

    [TestMethod]
    public void Context_ShowsFiftyCharactersEachSide_WithEllipsesWhereCut()
    {
        var before = new string('x', 49) + " ";
        var after = " " + new string('y', 49);
        var code = new string('x', 10) + before + "auto" + after + new string('y', 10);

        var violation = CheckCode(code).ByFile["Main.cpp"].Single();

        Assert.AreEqual($"...{before}[auto]{after}...", violation.Context);
    }

    [TestMethod]
    public void Context_NearTheEdges_HasNoEllipses() =>
        Assert.AreEqual("int [auto];", CheckCode("int auto;").ByFile["Main.cpp"].Single().Context);

    [TestMethod]
    public void Context_SpansLines_AndLineNumberCountsFromOne()
    {
        var violation = CheckCode("int a;\nauto b;").ByFile["Main.cpp"].Single();

        Assert.AreEqual(2, violation.LineNumber);
        Assert.AreEqual("int a;\n[auto] b;", violation.Context);
    }

    [TestMethod]
    public void MultipleDistinctTerms_AllCounted() => Assert.AreEqual(3, Count("try { } catch (...) { }")); // try, catch, (...)

    // -------------------------------------------------------------------------
    // Symbols
    // -------------------------------------------------------------------------

    [TestMethod]
    public void AddressOrReference_IsDetected() => Assert.AreEqual(1, Count("int* p = &x;"));

    [TestMethod]
    public void LogicalAnd_IsNotDetected() => Assert.AreEqual(0, Count("if (a && b) { }"));

    [TestMethod]
    public void NullTerminatorLiteral_IsDetected() => Assert.AreEqual(1, Count(@"char c = '\0';"));

    [TestMethod]
    [DataRow("void F(vector<int>& v) { }")]
    [DataRow("f(&x);")]
    [DataRow("p=&x;")]
    [DataRow("auto_ptr = [&] { };")]
    public void ReferenceNextToPunctuation_IsDetected(string code) => Assert.AreEqual("&", CheckCode(code).Terms.Single());

    [TestMethod]
    [DataRow("if ((a)&&(b)) { }")]
    [DataRow("flags &= mask;")]
    public void OtherAmpersandOperators_AreNotDetected(string code) => Assert.AreEqual(0, Count(code));

    [TestMethod]
    public void CatchAllNextToABrace_IsDetected() =>
        CollectionAssert.AreEqual(new[] { "catch", "(...)" }, CheckCode("catch(...){").Terms.ToList());

    // -------------------------------------------------------------------------
    // Method-call pattern  (e.g. "resize()" matches any call to resize)
    // -------------------------------------------------------------------------

    [TestMethod]
    public void MethodPattern_MatchesNoArgCall() => Assert.AreEqual(1, Count("v.resize();"));

    [TestMethod]
    public void MethodPattern_MatchesSingleArgCall() => Assert.AreEqual(1, Count("v.resize(10);"));

    [TestMethod]
    public void MethodPattern_MatchesMultiArgCall() => Assert.AreEqual(1, Count("v.resize(n, 0);"));

    [TestMethod]
    public void MethodPattern_DoesNotMatchDifferentMethodWithSamePrefix() => Assert.AreEqual(0, Count("v.my_resize(10);"));

    [TestMethod]
    public void MethodPattern_IsCaseSensitive() => Assert.AreEqual(0, Count("v.Resize(10);"));

    [TestMethod]
    public void MethodPattern_CountsMultipleCalls() => Assert.AreEqual(2, Count("a.resize(5); b.resize(n);"));

    [TestMethod]
    public void MethodPattern_IgnoreAndClear() => Assert.AreEqual(2, Count("cin.ignore(100, 'x'); v.clear();"));

    // -------------------------------------------------------------------------
    // Comment stripping
    // -------------------------------------------------------------------------

    [TestMethod]
    public void KeywordInSingleLineComment_IsNotDetected() => Assert.AreEqual(0, Count("// try this approach"));

    [TestMethod]
    public void KeywordAfterInlineComment_IsNotDetected() => Assert.AreEqual(0, Count("int x = 0; // try again"));

    [TestMethod]
    public void KeywordInCodeBeforeComment_IsDetected() => Assert.AreEqual(1, Count("try { } // handle errors"));

    [TestMethod]
    public void KeywordInBlockComment_IsNotDetected() => Assert.AreEqual(0, Count("/* try to avoid exceptions */"));

    [TestMethod]
    public void KeywordInBlockCommentOnlyOneOfTwo_CountsOne() => Assert.AreEqual(1, Count("/* try */ try { }"));

    [TestMethod]
    public void KeywordInMultilineBlockComment_IsNotDetected() => Assert.AreEqual(1, Count("/*\n * try this\n */\ntry { }"));

    // -------------------------------------------------------------------------
    // Literals
    // -------------------------------------------------------------------------

    [TestMethod]
    [DataRow("cout << \"try again & continue\";")]
    [DataRow("cout << \"say \\\"try\\\" again\";")]
    [DataRow("cout << \"one \\\r\n try\";")]
    [DataRow("cout << R\"(a \" try & )\" b)\";")]
    [DataRow("cout << R\"x(a )\" try\n& auto)x\";")]
    [DataRow("char c = '&';")]
    public void TextInALiteral_IsNotDetected(string code) => Assert.AreEqual(0, Count(code));

    [TestMethod]
    [DataRow("cout << \"try // \"; auto x = 1;")]
    [DataRow("cout << R\"(say \"try // auto)\"; auto x = 1;")]
    [DataRow("char q = '\"'; auto x = 1;")]
    public void CodeAfterALiteral_IsStillChecked(string code) => Assert.AreEqual("auto", CheckCode(code).Terms.Single());

    [TestMethod]
    [DataRow("int n = 1'000; // try auto")]
    [DataRow("int n = 0xFF'FF'00'11; // try auto")]
    [DataRow("cout << R\"(a \" b)\"; // try auto")]
    public void CommentAfterAnOddQuote_IsStillIgnored(string code) => Assert.AreEqual(0, Count(code));

    [TestMethod]
    [DataRow("cout << \"oops;\nauto x = 1; // try")]
    [DataRow("#pragma region Student's code\nauto x = 1; // try")]
    public void UnclosedQuote_OnlyAffectsItsOwnLine(string code) => Assert.AreEqual("auto", CheckCode(code).Terms.Single());

    [TestMethod]
    public void NullTerminatorInAString_IsDetected() => Assert.AreEqual(1, Count(@"if (s == ""\0"") { }"));

    // -------------------------------------------------------------------------
    // Report
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Report_GivesLineNumbersPerFile()
    {
        var report = ViolationCheck.Check(new Dictionary<string, string>
        {
            ["C:/s/Main.cpp"] = "int x = 0;\nauto y = 1;",
            ["C:/s/Shop.cpp"] = "// auto in a comment\nint z;"
        });

        Assert.AreEqual(1, report.Total);
        CollectionAssert.AreEqual(new[] { 2 }, report.LinesIn("C:/s/Main.cpp").ToArray());
        Assert.AreEqual(0, report.LinesIn("C:/s/Shop.cpp").Count);
        Assert.AreEqual(0, report.LinesIn("C:/s/Other.cpp").Count);
    }

    [TestMethod]
    public void Summary_GroupsByFileName()
    {
        var report = ViolationCheck.Check(new Dictionary<string, string>
        {
            ["C:/s/Main.cpp"] = "auto y = 1;",
            ["C:/s/Clean.cpp"] = "int z;"
        });

        StringAssert.StartsWith(report.Summary, "Found 1 violation(s):");
        StringAssert.Contains(report.Summary, "── Main.cpp");
        StringAssert.Contains(report.Summary, "  Line 1: 'auto'");
        Assert.IsFalse(report.Summary.Contains("Clean.cpp"), "Files without violations are left out");
    }

    [TestMethod]
    public void Empty_HasNothing()
    {
        Assert.AreEqual(0, ViolationReport.Empty.Total);
        Assert.AreEqual(string.Empty, ViolationReport.Empty.Summary);
    }
}
