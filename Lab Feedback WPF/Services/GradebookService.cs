using Lab_Feedback_WPF.Models;
using System.IO;

namespace Lab_Feedback_WPF.Services
{
    /// <summary>
    /// Loads reschedule-relevant grade data by parsing each section's gradebook CSV and the
    /// class-wide reschedule CSV(s) (found at the root folder, shared across all sections).
    /// </summary>
    /// <summary>Everything the grade overview shows for one root folder.</summary>
    /// <param name="Unreadable">CSVs that couldn't be read, relative to the root folder.</param>
    public record Gradebook(
        IReadOnlyList<GradeRecord> Records,
        IReadOnlyList<SectionCheckStatus> SectionChecks,
        bool RescheduleFileFound,
        IReadOnlyList<string> Unreadable)
    {
        public static Gradebook Empty { get; } = new(Array.Empty<GradeRecord>(), Array.Empty<SectionCheckStatus>(), false, Array.Empty<string>());
    }

    public static class GradebookService
    {
        private static readonly string[] RescheduleIdColumns =
        {
            "Student ID#", "Student ID", "ID", "StudentID", "id", "student_id"
        };

        /// <summary>
        /// Loads every section under <paramref name="rootFolder"/>: the sections students submitted
        /// to plus any subfolder holding a gradebook CSV, so the overview lists every gradebook
        /// student even without submission folders. Empty when there are no sections.
        /// </summary>
        public static Gradebook Load(string rootFolder, IEnumerable<string> studentSections)
        {
            var sections = studentSections
                .Where(s => !string.IsNullOrEmpty(s))
                .Concat(FindSectionsWithGradebooks(rootFolder))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (sections.Count == 0) return Gradebook.Empty;

            var unreadable = new List<string>();
            var (rescheduledIds, rescheduleFound) = LoadRescheduleList(rootFolder, unreadable);
            var records = new List<GradeRecord>();
            var checks = new List<SectionCheckStatus>();
            foreach (var section in sections)
            {
                var (sectionRecords, gradebookFound) = LoadSection(Path.Combine(rootFolder, section), section, rescheduledIds, unreadable);
                records.AddRange(sectionRecords);
                checks.Add(new SectionCheckStatus(section, gradebookFound));
            }
            return new Gradebook(records, checks, rescheduleFound,
                unreadable.Select(f => Path.GetRelativePath(rootFolder, f)).ToList());
        }

        /// <summary>
        /// Finds and parses every class-wide reschedule CSV directly in <paramref name="rootFolder"/>.
        /// A CSV qualifies by its contents (a "Student Name" / "Student ID" header row), not its
        /// file name; IDs from all qualifying files are merged.
        /// </summary>
        private static (HashSet<string> RescheduledIds, bool Found) LoadRescheduleList(string rootFolder, List<string> unreadable)
        {
            var ids = new HashSet<string>();
            if (!Directory.Exists(rootFolder))
                return (ids, false);

            var found = false;
            foreach (var file in Directory.GetFiles(rootFolder, "*.csv", SearchOption.TopDirectoryOnly))
            {
                if (TryLoadRescheduledIds(file, unreadable, out var fileIds))
                {
                    found = true;
                    ids.UnionWith(fileIds);
                }
            }

            return (ids, found && unreadable.Count == 0);
        }

        /// <summary>
        /// Parses a section's gradebook CSV(s), cross-referencing against the already-loaded
        /// class-wide <paramref name="rescheduledIds"/>.
        /// </summary>
        private static (List<GradeRecord> Records, bool GradebookFound) LoadSection(
            string sectionFolder, string sectionName, HashSet<string> rescheduledIds, List<string> unreadable)
        {
            var records = new List<GradeRecord>();
            if (!Directory.Exists(sectionFolder)) return (records, false);

            var gradebookFiles = GetGradebookFiles(sectionFolder);

            foreach (var gradebookFile in gradebookFiles)
            {
                try
                {
                    records.AddRange(ParseGradebook(gradebookFile, sectionName, rescheduledIds).ToList());
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    unreadable.Add(gradebookFile);
                }
            }

            // A gradebook that couldn't be read counts as missing: its students are.
            return (records, gradebookFiles.Count > 0 && !gradebookFiles.Any(unreadable.Contains));
        }

        /// <summary>
        /// Names of the subfolders of <paramref name="rootFolder"/> that contain a gradebook CSV,
        /// so a section shows up in the overview even when it has no student folders.
        /// </summary>
        private static List<string> FindSectionsWithGradebooks(string rootFolder)
        {
            if (!Directory.Exists(rootFolder)) return new List<string>();

            try
            {
                return Directory.GetDirectories(rootFolder)
                    .Where(d => GetGradebookFiles(d).Count > 0)
                    .Select(Path.GetFileName)
                    .OfType<string>()
                    .ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }

        private static List<string> GetGradebookFiles(string folder)
        {
            try
            {
                return Directory.GetFiles(folder, "*.csv", SearchOption.TopDirectoryOnly)
                    .Where(f => Path.GetFileName(f).Contains("gradebook", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }

        private static bool IsRescheduleHeader(string[] fields) =>
            fields.Contains("Student Name") && fields.Any(f => f.Contains("Student ID"));

        /// <summary>
        /// Parses <paramref name="filePath"/> as a reschedule CSV. Returns false if the file has no
        /// reschedule header row or can't be read, which also adds it to <paramref name="unreadable"/>.
        /// </summary>
        private static bool TryLoadRescheduledIds(string filePath, List<string> unreadable, out HashSet<string> ids)
        {
            ids = new HashSet<string>();

            string[] headers;
            List<Dictionary<string, string>> rows;
            try
            {
                (headers, rows) = CsvUtils.ParseWithHeader(filePath, headerDetector: IsRescheduleHeader);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(filePath);
                return false;
            }

            // ParseWithHeader falls back to the first line when no header matches.
            if (!IsRescheduleHeader(headers))
                return false;

            foreach (var row in rows)
            {
                foreach (var col in RescheduleIdColumns)
                {
                    if (row.TryGetValue(col, out var value) && !string.IsNullOrWhiteSpace(value))
                    {
                        ids.Add(GradeRecord.NormalizeId(value));
                        break;
                    }
                }
            }

            return true;
        }

        private static IEnumerable<GradeRecord> ParseGradebook(
            string filePath, string sectionName, HashSet<string> rescheduledIds)
        {
            var (headers, rows) = CsvUtils.ParseWithHeader(filePath);
            if (headers.Length == 0) yield break;

            var idColumn = headers[0];

            foreach (var row in rows)
            {
                var name = row.TryGetValue("Activity", out var activity) ? activity.Trim() : string.Empty;
                if (string.IsNullOrEmpty(name) || name is "Unknown" or "Weight") continue;

                var rawId = row.TryGetValue(idColumn, out var idValue) ? idValue : string.Empty;
                if (!long.TryParse(rawId.Trim(), out _)) continue;

                var id = GradeRecord.NormalizeId(rawId);
                var actualGrade = SafeParseDouble(row.GetValueOrDefault("Actual Grade"));
                var bestPossible = SafeParseDouble(row.GetValueOrDefault("Best Possible"));
                var status = GradeRecord.CalculateStatus(row.GetValueOrDefault("Status"), actualGrade, bestPossible);

                yield return new GradeRecord(
                    sectionName, name, id, status, actualGrade, bestPossible,
                    rescheduledIds.Contains(id));
            }
        }

        private static double SafeParseDouble(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value == "-") return 0.0;
            return double.TryParse(value, out var result) ? result : 0.0;
        }
    }
}
