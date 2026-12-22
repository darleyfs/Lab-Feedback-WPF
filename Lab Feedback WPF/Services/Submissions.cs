using Lab_Feedback_WPF.Models;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lab_Feedback_WPF.Services
{
    /// <summary>What <see cref="Submissions.Open"/> found for one submission.</summary>
    /// <param name="StudentFiles">Source files the student wrote; starter files are left out.</param>
    /// <param name="PrimaryFile">The student file to show first, or null if there are no student files.</param>
    /// <param name="Results">The autograder's results.json, or null if there isn't one.</param>
    /// <param name="BuildLog">The build log, or null if there isn't one.</param>
    /// <param name="HasOutputLog">True when the submission includes an output.log.</param>
    /// <param name="Problems">Messages for the grader, e.g. an unreadable results.json.</param>
    /// <param name="IsUntested">True when results.json or output.log is missing. An unreadable results.json does not count.</param>
    public record OpenedSubmission(
        IReadOnlyList<string> StudentFiles,
        string? PrimaryFile,
        LabResults? Results,
        IReadOnlyList<BuildLogEntry>? BuildLog,
        bool HasOutputLog,
        IReadOnlyList<string> Problems,
        bool IsUntested);

    /// <summary>What <see cref="Submissions.PrepareAsync"/> left for one student.</summary>
    /// <param name="Assignments">The assignments found, ordered by name.</param>
    /// <param name="LatestAttemptLeftZipped">True when the newest attempt, or the student folder when there are no attempts, still holds a zip (cancelled, a bad zip, or a file that couldn't be written).</param>
    /// <param name="Problem">What went wrong while unzipping, for the grader, or null.</param>
    public record PreparedStudent(List<Assignment> Assignments, bool LatestAttemptLeftZipped, string? Problem = null);

    /// <summary>
    /// Everything that knows how a student's submissions sit on disk: zips, "submission_*"
    /// attempt folders, Lab and Practical folder names, starter files, results.json and the build log.
    /// </summary>
    public static class Submissions
    {
        private static readonly HashSet<string> StarterFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            "DONOTUSEANYTHINGINTHISFILE.h", "Source.h", "Helper.cpp", "Helper.h",
            "Source.cpp", "Test.cpp", "Test.h", "Tester.cpp", "Tester.h",
            "Utility.cpp", "Utility.h", "UI.h", "ShopUtils.cpp", "ShopUtils.h",
            "LabUI.h", "resource.h", "LLMChecker.h", "ProgressBar.h", "Result.h",
            "Results.h", "ResultsLib.h", "LabTestUtils.h", "Console.h", "Console.cpp"
        };

        // ─── Prepare ──────────────────────────────────────────────────────────

        /// <summary>
        /// Unzips the student's newest attempt (or the student folder when there are no attempts) and
        /// returns the assignments found. Once the newest attempt holds no zip, its contents move into
        /// the student folder, and it and the older attempts are deleted. Changes the folder on disk.
        /// <paramref name="createProgress"/> is only called when there is something to unzip.
        /// </summary>
        public static async Task<PreparedStudent> PrepareAsync(string studentFolder, Func<IExtractionProgress>? createProgress)
        {
            if (!Directory.Exists(studentFolder)) return new PreparedStudent(new List<Assignment>(), false);

            var latest = LatestAttempt(studentFolder);
            var zipFolder = latest ?? studentFolder;
            var zips = Directory.GetFiles(zipFolder, "*.zip");
            string? problem = null;
            if (zips.Length > 0)
            {
                var progress = createProgress?.Invoke();
                var id = Guid.NewGuid().ToString();
                var token = progress?.AddOperation(id, Path.GetFileName(zipFolder), zips.Length);
                problem = await ExtractZipsAsync(zipFolder, zips, id, token, progress);
            }

            // A zip left in the newest attempt means it was cancelled or had a bad zip: leave every
            // attempt alone so selecting the student again finishes it.
            var leftZipped = Directory.GetFiles(zipFolder, "*.zip").Length > 0;
            if (latest != null && !leftZipped && MoveUpAndDeleteAttempts(studentFolder, latest))
                latest = null;

            return new PreparedStudent(FindAssignments(latest ?? studentFolder), leftZipped, problem);
        }

        // ─── Open ─────────────────────────────────────────────────────────────

        public static OpenedSubmission Open(Assignment assignment)
        {
            var problems = new List<string>();
            var name = assignment.Name ?? string.Empty;
            var folder = assignment.Folder;

            if (folder == null || !Directory.Exists(folder))
            {
                problems.Add("There may be a problem with the folder structure.");
                return new OpenedSubmission(Array.Empty<string>(), null, null, null, false, problems, false);
            }

            var starterFiles = new HashSet<string>(StarterFiles, StringComparer.OrdinalIgnoreCase);
            if (assignment.Kind == AssignmentKind.Lab)
            {
                // The Lab's own test runner, e.g. "Lab 3A.cpp" or "Lab3A.cpp".
                starterFiles.Add(name + ".cpp");
                starterFiles.Add(name.Replace(" ", "") + ".cpp");
            }

            var studentFiles = new[] { "*.h", "*.cpp", "*.hpp" }
                .SelectMany(pattern => Directory.GetFiles(folder, pattern, SearchOption.AllDirectories))
                .Where(f => !starterFiles.Contains(Path.GetFileName(f)))
                .ToList();

            var primaryFile = PrimaryFile(assignment, studentFiles);
            if (primaryFile == null)
                problems.Add("There may be a problem with the folder structure.");

            var resultsPath = FindFile(folder, "results.json");
            var results = resultsPath == null ? null : LoadResults(resultsPath, problems);

            var hasOutputLog = FindFile(folder, "output.log") != null;

            var buildLogPath = FindFile(folder, "hdkvkt.txt");
            var buildLog = buildLogPath == null ? null : ParseBuildLog(buildLogPath);

            return new OpenedSubmission(studentFiles, primaryFile, results, buildLog, hasOutputLog, problems,
                IsUntested: resultsPath == null || !hasOutputLog);
        }

        private static string? PrimaryFile(Assignment assignment, List<string> studentFiles)
        {
            string? Named(string fileName) =>
                studentFiles.FirstOrDefault(f => Path.GetFileName(f).Equals(fileName, StringComparison.OrdinalIgnoreCase));

            var name = assignment.Name ?? string.Empty;
            var preferred = assignment.Kind == AssignmentKind.Lab
                ? Named("Submission.cpp") ?? Named("StudentWork.h")
                : name.StartsWith("Midterm") ? Named("HighScore_Table.cpp")
                : name.StartsWith("Final") ? Named("RPG_Shop.cpp")
                : Named(name + ".cpp");

            return preferred ?? studentFiles.FirstOrDefault();
        }

        private static LabResults? LoadResults(string path, List<string> problems)
        {
            try
            {
                return JsonSerializer.Deserialize<LabResults>(File.ReadAllText(path));
            }
            catch (JsonException)
            {
                problems.Add("The autograder's results.json could not be read.");
                return null;
            }
        }

        private static List<BuildLogEntry> ParseBuildLog(string path) =>
            File.ReadAllLines(path)
                .Select(line => line.Split(" - "))
                .Where(parts => parts.Length == 2 && int.TryParse(parts[1], out _))
                .Select(parts => new BuildLogEntry(parts[0], int.Parse(parts[1])))
                .ToList();

        private static string? FindFile(string folder, string fileName) =>
            Directory.GetFiles(folder, fileName, SearchOption.AllDirectories).FirstOrDefault();

        // ─── Assignment discovery ─────────────────────────────────────────────

        private static List<Assignment> FindAssignments(string folder)
        {
            var assignments = new List<Assignment>();
            SearchForAssignments(folder, assignments);
            return assignments.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void SearchForAssignments(string folder, List<Assignment> assignments)
        {
            foreach (var entry in Directory.GetDirectories(folder))
            {
                var name = Path.GetFileName(entry);

                if (name.StartsWith(".") || name == "bin" || name == "obj")
                    continue;

                if (IsAssignmentFolderName(name))
                    assignments.Add(new Assignment(name, entry));
                else
                    SearchForAssignments(entry, assignments);
            }
        }

        private static bool IsAssignmentFolderName(string name) =>
            name.StartsWith("Lab ") || name.Contains("Practical");

        // ─── Attempts ("submission_<date>" folders) ───────────────────────────

        private static List<string> AttemptFolders(string studentFolder) =>
            Directory.GetDirectories(studentFolder)
                .Where(d => AttemptDate(Path.GetFileName(d)) != DateTime.MinValue)
                .OrderBy(d => AttemptDate(Path.GetFileName(d)))
                .ToList();

        /// <summary>
        /// The newest attempt folder by date that holds a zip or any folder, or null when there is none. An
        /// attempt with neither has nothing to unzip or keep, so it never hides an older attempt's zip.
        /// </summary>
        private static string? LatestAttempt(string studentFolder) =>
            AttemptFolders(studentFolder)
                .LastOrDefault(a => Directory.GetFiles(a, "*.zip").Length > 0 || Directory.GetDirectories(a).Length > 0);

        /// <summary>
        /// Deletes the attempts dated before <paramref name="latest"/>, moves its contents into the student
        /// folder, then deletes it. Newer attempt folders are left alone. Returns false, with the latest attempt
        /// untouched where it can be retried, when an older attempt cannot be deleted or the move fails.
        /// </summary>
        private static bool MoveUpAndDeleteAttempts(string studentFolder, string latest)
        {
            try
            {
                foreach (var older in AttemptFolders(studentFolder).TakeWhile(a => a != latest))
                    Directory.Delete(older, recursive: true);

                foreach (var entry in Directory.GetFileSystemEntries(latest))
                {
                    var destination = Path.Combine(studentFolder, Path.GetFileName(entry));
                    if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
                    else File.Delete(destination);

                    if (Directory.Exists(entry)) Directory.Move(entry, destination);
                    else File.Move(entry, destination);
                }

                Directory.Delete(latest, recursive: true);
                return true;
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"Error keeping the latest attempt: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine($"Error keeping the latest attempt: {ex.Message}");
            }

            return false;
        }

        internal static DateTime AttemptDate(string? folderPath)
        {
            if (folderPath == null) return DateTime.MinValue;

            foreach (var part in folderPath.Split(Path.DirectorySeparatorChar))
            {
                if (!part.StartsWith("submission_", StringComparison.OrdinalIgnoreCase))
                    continue;

                var match = Regex.Match(part, @"(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})");
                if (match.Success &&
                    DateTime.TryParseExact(match.Value, "yyyy-MM-dd_HH-mm-ss", null,
                        System.Globalization.DateTimeStyles.None, out var date))
                {
                    return date;
                }
            }

            return DateTime.MinValue;
        }

        // ─── Zips ─────────────────────────────────────────────────────────────

        /// <summary>Extracts <paramref name="zipFiles"/> into <paramref name="folder"/>, then deletes them. Returns what went wrong, or null.</summary>
        private static async Task<string?> ExtractZipsAsync(string folder, string[] zipFiles, string operationId,
            ExtractionOperationToken? token, IExtractionProgress? progress)
        {
            var errors = new List<string>();
            try
            {
                for (var i = 0; i < zipFiles.Length; i++)
                {
                    if (token?.CancellationToken.IsCancellationRequested == true) return null;

                    var fileName = Path.GetFileName(zipFiles[i]);
                    progress?.UpdateOperation(operationId, i, $"Extracting: {fileName}");

                    try
                    {
                        await ExtractZipAsync(zipFiles[i], folder, token?.CancellationToken ?? CancellationToken.None);
                        // ✕ can land after the last entry was checked but before this continuation runs.
                        token?.CancellationToken.ThrowIfCancellationRequested();
                        File.Delete(zipFiles[i]);
                        progress?.UpdateOperation(operationId, i + 1, $"Done: {fileName}");
                    }
                    catch (OperationCanceledException)
                    {
                        return null;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex.Message);
                        progress?.UpdateOperation(operationId, i + 1, $"Error: {ex.Message}");
                        await Task.Delay(1000);
                    }
                }

                if (errors.Count == 0)
                {
                    progress?.CompleteOperation(operationId);
                    return null;
                }

                var problem = string.Join(" ", errors);
                progress?.FailOperation(operationId, problem);
                return problem;
            }
            catch (Exception ex)
            {
                progress?.FailOperation(operationId, ex.Message);
                return ex.Message;
            }
        }

        private static Task ExtractZipAsync(string zipFile, string folder, CancellationToken cancellationToken) =>
            Task.Run(() =>
            {
                var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
                using var archive = ZipFile.OpenRead(zipFile);
                var unwritten = new List<string>();

                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // Zips come from students: skip entries that would land outside the folder ("zip slip").
                    var destination = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                    // Some tools write a folder as an empty entry without the trailing slash.
                    var isFolder = entry.Name == "" || (entry.Length == 0 && Directory.Exists(destination));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!isFolder) unwritten.Add(entry.FullName);
                        continue;
                    }

                    try
                    {
                        if (isFolder)
                        {
                            Directory.CreateDirectory(destination);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                            entry.ExtractToFile(destination, overwrite: true);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        unwritten.Add(entry.FullName);
                    }
                }

                // Thrown once the rest is unzipped: the caller then keeps the zip, which holds the only copy.
                if (unwritten.Count > 0)
                    throw new IOException($"Couldn't write {string.Join(", ", unwritten.Take(3))}"
                        + (unwritten.Count > 3 ? $" and {unwritten.Count - 3} more." : "."));
            }, cancellationToken);
    }
}
