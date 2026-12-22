using Lab_Feedback_WPF.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Lab_Feedback_WPF.Services
{
    internal class ViolationsMatcher
    {
        private List<string> _searchStrings;

        public ViolationsMatcher(List<string> searchStrings)
        {
            _searchStrings = searchStrings ?? throw new ArgumentNullException(nameof(searchStrings));
        }

        /// <summary>
        /// Gets matches with context as a list of structured objects
        /// </summary>
        /// <param name="text">Text to search in</param>
        /// <param name="contextLength">Number of characters to show before and after each match</param>
        /// <param name="comparisonType">String comparison type</param>
        /// <returns>List of match context objects</returns>
        private List<MatchContext> GetMatchContexts(string text, int contextLength = 30, StringComparison comparisonType = StringComparison.Ordinal)
        {
            var results = new List<MatchContext>();

            if (string.IsNullOrEmpty(text))
                return results;

            var allMatches = GetAllMatches(text, comparisonType);

            foreach (var match in allMatches)
            {
                // Calculate context boundaries
                int contextStart = Math.Max(0, match.Position - contextLength);
                int contextEnd = Math.Min(text.Length, match.Position + match.Length + contextLength);

                // Extract context
                string beforeContext = text.Substring(contextStart, match.Position - contextStart);
                string matchedText = text.Substring(match.Position, match.Length);
                string afterContext = text.Substring(match.Position + match.Length, contextEnd - (match.Position + match.Length));

                results.Add(new MatchContext
                {
                    SearchString = match.SearchString,
                    MatchedText = matchedText,
                    Position = match.Position,
                    BeforeContext = beforeContext,
                    AfterContext = afterContext,
                    FullContext = $"{(contextStart > 0 ? "..." : "")}{beforeContext}[{matchedText}]{afterContext}{(contextEnd < text.Length ? "..." : "")}"
                });
            }

            return results;
        }

        private List<MatchInfo> GetAllMatches(string text, StringComparison comparisonType)
        {
            if (string.IsNullOrEmpty(text))
                return new List<MatchInfo>();

            // Strip comments and literals so terms like "try" are not flagged when they appear in them.
            // Positions in the stripped texts correspond 1-to-1 with the original text.
            string code = StripCommentsAndLiterals(text);
            string codeWithLiterals = StripComments(text);

            // Get all search strings sorted by length (longest first) to prioritize longer matches
            var sortedSearchStrings = _searchStrings.Where(s => !string.IsNullOrEmpty(s))
                                                   .OrderByDescending(s => s.Length)
                                                   .ToList();

            var allMatches = new List<MatchInfo>();

            foreach (string searchString in sortedSearchStrings)
            {
                // Terms like "resize()" match any call to that method, regardless of arguments
                bool isMethodPattern = searchString.EndsWith("()") && searchString.Length > 2
                    && searchString[..^2].All(c => char.IsLetterOrDigit(c) || c == '_');
                string effectiveSearch = isMethodPattern ? searchString[..^2] : searchString;
                // An escape like \0 can only be written inside a literal.
                string searchableText = searchString[0] == '\\' ? codeWithLiterals : code;

                int startIndex = 0;
                while (startIndex < searchableText.Length)
                {
                    int index = searchableText.IndexOf(effectiveSearch, startIndex, comparisonType);
                    if (index == -1)
                        break;

                    bool matched;
                    if (isMethodPattern)
                    {
                        int afterName = index + effectiveSearch.Length;
                        matched = afterName < searchableText.Length && searchableText[afterName] == '('
                            && IsWordBoundaryBefore(searchableText, index);
                    }
                    else
                    {
                        matched = IsExactMatch(searchableText, searchString, index);
                    }

                    if (matched)
                    {
                        allMatches.Add(new MatchInfo
                        {
                            SearchString = searchString,
                            Position = index,
                            Length = effectiveSearch.Length
                        });
                    }

                    startIndex = index + 1;
                }
            }

            // Sort by position
            allMatches.Sort((x, y) => x.Position.CompareTo(y.Position));

            // Remove overlapping matches (prioritize longer matches)
            var validMatches = new List<MatchInfo>();

            foreach (var match in allMatches)
            {
                bool overlaps = false;
                foreach (var existing in validMatches)
                {
                    // Check if this match overlaps with an existing match
                    if (match.Position < existing.Position + existing.Length &&
                        match.Position + match.Length > existing.Position)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (!overlaps)
                {
                    validMatches.Add(match);
                }
            }

            return validMatches;
        }

        /// <summary>
        /// Finds all violations in the specified text and returns their details, including line number, matched text,
        /// context, and line content.
        /// </summary>
        /// <remarks>Each violation includes the line number where it occurs, the matched text, the
        /// surrounding context, and the content of the line containing the violation.</remarks>
        /// <param name="text">The text to analyze for violations. Cannot be null or empty.</param>
        /// <param name="contextLength">The number of characters to include before and after each violation as context. Must be non-negative. The
        /// default is 50.</param>
        /// <returns>A list of violations found in the text. The list is empty if no violations are detected.</returns>
        public List<Violation> GetViolations(string text, int contextLength = 50)
        {
            if (string.IsNullOrEmpty(text)) return new List<Violation>();

            var contexts = GetMatchContexts(text, contextLength);
            var lines = text.Split('\n');

            return contexts.Select(ctx =>
            {
                // Calculate line number from character position
                var textUpToMatch = text[..ctx.Position];
                var lineNumber = textUpToMatch.Count(c => c == '\n') + 1;
                var lineContent = lineNumber <= lines.Length
                    ? lines[lineNumber - 1].Trim()
                    : string.Empty;

                return new Violation(lineNumber, ctx.MatchedText, ctx.FullContext, lineContent);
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

        private bool IsWordBoundaryBefore(string text, int index)
        {
            if (index == 0) return true;
            char charBefore = text[index - 1];
            return !char.IsLetterOrDigit(charBefore) && charBefore != '_';
        }

        private bool IsExactMatch(string text, string searchString, int index)
        {
            // For alphanumeric strings (words), check word boundaries
            if (searchString.Any(c => char.IsLetterOrDigit(c)))
            {
                // Check character before the match
                if (index > 0)
                {
                    char charBefore = text[index - 1];
                    if (char.IsLetterOrDigit(charBefore) || charBefore == '_')
                    {
                        return false;
                    }
                }

                // Check character after the match
                if (index + searchString.Length < text.Length)
                {
                    char charAfter = text[index + searchString.Length];
                    if (char.IsLetterOrDigit(charAfter) || charAfter == '_')
                    {
                        return false;
                    }
                }
            }
            else
            {
                // For symbol-only strings, check that they're not part of a longer operator, like && or &=
                int end = index + searchString.Length;
                if (index > 0 && text[index - 1] == searchString[0]) return false;
                if (end < text.Length && (text[end] == searchString[^1] || text[end] == '=')) return false;
            }

            return true;
        }

        // Helper class for match information
        private class MatchInfo
        {
            public string SearchString { get; set; }
            public int Position { get; set; }
            public int Length { get; set; }
        }
    }

    /// <summary>
    /// Represents a match with its surrounding context
    /// </summary>
    internal class MatchContext
    {
        public string SearchString { get; set; }
        public string MatchedText { get; set; }
        public int Position { get; set; }
        public string BeforeContext { get; set; }
        public string AfterContext { get; set; }
        public string FullContext { get; set; }
    }
}
