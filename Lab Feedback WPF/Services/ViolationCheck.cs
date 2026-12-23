using Lab_Feedback_WPF.Models;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lab_Feedback_WPF.Services
{
    /// <summary>The violations (or markers) found in a submission's student files, by file path.</summary>
    public class ViolationReport
    {
        private readonly string _noun;

        public IReadOnlyDictionary<string, IReadOnlyList<Violation>> ByFile { get; }

        public ViolationReport(IReadOnlyDictionary<string, IReadOnlyList<Violation>> byFile, string noun = "violation")
        {
            ByFile = byFile;
            _noun = noun;
        }

        public static ViolationReport Empty { get; } = new(new Dictionary<string, IReadOnlyList<Violation>>());

        public int Total => ByFile.Values.Sum(v => v.Count);

        /// <summary>Each distinct matched term, in file then line order.</summary>
        public IReadOnlyList<string> Terms =>
            ByFile.Values.SelectMany(v => v).Select(v => v.MatchedText).Distinct().ToList();

        public IReadOnlyList<int> LinesIn(string file) =>
            ByFile.TryGetValue(file, out var violations)
                ? violations.Select(v => v.LineNumber).ToList()
                : Array.Empty<int>();

        /// <summary>Plain-text list for the status bar tooltip; empty when there are none.</summary>
        public string Summary
        {
            get
            {
                if (Total == 0) return string.Empty;

                var sb = new StringBuilder();
                sb.AppendLine($"Found {Total} {_noun}(s):\n");
                foreach (var (file, violations) in ByFile.Where(f => f.Value.Count > 0))
                {
                    sb.AppendLine($"── {Path.GetFileName(file)}");
                    foreach (var v in violations)
                        sb.AppendLine($"  Line {v.LineNumber}: '{v.MatchedText}'  {v.Context}");
                    sb.AppendLine();
                }
                return sb.ToString().TrimEnd();
            }
        }
    }

    /// <summary>
    /// Finds banned terms (language features PG1 doesn't allow) in student code. Comments and
    /// the text inside literals are ignored. Violations are evidence for the grader; they don't change the grade.
    /// </summary>
    public static class ViolationCheck
    {
        // Each banned term and how the remarks name it (HTML).
        private static readonly Dictionary<string, string> Terms = new()
        {
            ["&"] = "C++ references",
            ["const"] = "the <code>const</code> keyword",
            ["static_cast"] = "<code>static_cast</code>",
            ["reinterpret_cast"] = "<code>reinterpret_cast</code>",
            ["dynamic_cast"] = "<code>dynamic_cast</code>",
            ["resize()"] = "the <code>resize()</code> method",
            ["ignore()"] = "the <code>ignore()</code> method",
            ["clear()"] = "the <code>clear()</code> method",
            ["auto"] = "the <code>auto</code> keyword",
            ["try"] = "<code>try</code> blocks",
            ["size_t"] = "the <code>size_t</code> type",
            ["goto"] = "<code>goto</code> statements",
            ["catch"] = "<code>catch</code> blocks",
            ["\\0"] = "null terminators (<code>\\0</code>)",
            ["(...)"] = "catch-all <code>(...)</code> handlers",
            ["var"] = "the <code>var</code> keyword",
            ["continue"] = "<code>continue</code> statements",
            ["iterator"] = "iterators"
        };

        private const string Word = @"[\p{L}\p{Nd}_]";
        private const int ContextLength = 50;

        // A word needs word boundaries, name() is any call to it, and a symbol must not be part of a longer
        // operator, like && or &=.
        private static string Pattern(string term) =>
            term.EndsWith("()") ? $@"(?<!{Word}){Regex.Escape(term[..^2])}(?=\()"
            : term.Any(char.IsLetterOrDigit) ? $@"(?<!{Word}){Regex.Escape(term)}(?!{Word})"
            : $@"(?<!{Regex.Escape(term[..1])}){Regex.Escape(term)}(?!{Regex.Escape(term[^1..])}|=)";

        private static readonly Regex Banned = new(string.Join("|", Terms.Keys.Select(Pattern)));

        /// <param name="files">Each student file's path and its code.</param>
        public static ViolationReport Check(IEnumerable<KeyValuePair<string, string>> files) =>
            new(files.ToDictionary(f => f.Key, f => (IReadOnlyList<Violation>)Find(f.Value)));

        private static List<Violation> Find(string text)
        {
            // Comments and literals are blanked so a term inside them isn't flagged. An escape like \0
            // can only be written inside a literal, so it is looked for with the literals kept.
            var code = StripCommentsAndLiterals(text);
            var withLiterals = StripComments(text);
            var matches = Banned.Matches(code).Where(m => m.Value != @"\0")
                .Concat(Banned.Matches(withLiterals).Where(m => m.Value == @"\0"))
                .OrderBy(m => m.Index);

            return matches.Select(m =>
            {
                var start = Math.Max(0, m.Index - ContextLength);
                var end = Math.Min(text.Length, m.Index + m.Length + ContextLength);
                var context = $"{(start > 0 ? "..." : "")}{text[start..m.Index]}[{m.Value}]{text[(m.Index + m.Length)..end]}{(end < text.Length ? "..." : "")}";
                return new Violation(text.AsSpan(0, m.Index).Count('\n') + 1, m.Value, context);
            }).ToList();
        }

        // Everything that can hide a comment or be hidden by one. Alternatives are tried in order at each position.
        private static readonly Regex CommentOrLiteral = new("""
            (?<comment> //[^\n]* | /\*[\s\S]*?(?:\*/|\z) )
            | (?<!\w)(?:u8|[uUL])?R"(?<delimiter>[^()\\\s]{0,16})\([\s\S]*?\)\k<delimiter>"
            | "(?:\\\r?\n|\\.|[^"\\\n])*"?    # a string or character ends with its line, so an unclosed one can't hide the next
            | '(?:\\\r?\n|\\.|[^'\\\n])*'?
            | \b\d(?:'?[\w.])*                # a number, so the ' in 1'000 doesn't open a character
            """, RegexOptions.IgnorePatternWhitespace);

        // Replaces C++ comment content with spaces so positions are preserved.
        internal static string StripComments(string text) =>
            CommentOrLiteral.Replace(text, m => m.Groups["comment"].Success ? Blank(m.Value) : m.Value);

        private static string StripCommentsAndLiterals(string text) =>
            CommentOrLiteral.Replace(text, m => char.IsDigit(m.Value[0]) ? m.Value : Blank(m.Value));

        private static string Blank(string text) => Regex.Replace(text, @"[^\n]", " ");

        /// <summary>The remarks' HTML name for a matched term.</summary>
        public static string Describe(string matchedText) =>
            Terms.TryGetValue(matchedText, out var name) || Terms.TryGetValue(matchedText + "()", out name)
                ? name
                : $"<code>{WebUtility.HtmlEncode(matchedText)}</code>";
    }
}
