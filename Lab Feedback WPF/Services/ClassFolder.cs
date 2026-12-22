using Lab_Feedback_WPF.Models;
using System.IO;
using System.Text.RegularExpressions;

namespace Lab_Feedback_WPF.Services
{
    /// <summary>
    /// Everything read from the class folder the grader opened. It holds one folder per section, or the
    /// student folders themselves when there are no sections.
    /// </summary>
    /// <param name="Students">Every student, ordered by section, then last name.</param>
    /// <param name="Skipped">Folders left out, relative to the class folder: not named like a student folder, or unreadable.</param>
    public record ClassFolder(IReadOnlyList<Student> Students, Gradebook Gradebook, IReadOnlyList<string> Skipped)
    {
        // "Last_First-ID". The ID follows the last hyphen, because first names can be hyphenated.
        private static readonly Regex StudentFolderName = new(@"^(?<last>[^_]+)_(?<first>.+)-(?<id>\d+)$");

        public static ClassFolder Load(string path)
        {
            var students = new List<Student>();
            var skipped = new List<string>();

            var folders = SubfoldersOf(path);
            if (folders.Any(f => StudentFolderName.IsMatch(Path.GetFileName(f))))
                AddStudents(folders, section: string.Empty);
            else
                foreach (var folder in folders)
                    AddStudents(SubfoldersOf(folder), Path.GetFileName(folder));

            var ordered = students
                .OrderBy(s => s.Section, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.LastName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new ClassFolder(ordered, GradebookService.Load(path, ordered.Select(s => s.Section)), skipped);

            string NameOf(string folder) => folder == path ? path : Path.GetRelativePath(path, folder);

            string[] SubfoldersOf(string folder)
            {
                try
                {
                    return Directory.GetDirectories(folder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    skipped.Add(NameOf(folder));
                    return Array.Empty<string>();
                }
            }

            void AddStudents(string[] studentFolders, string section)
            {
                foreach (var folder in studentFolders)
                {
                    var name = StudentFolderName.Match(Path.GetFileName(folder));
                    if (name.Success)
                        students.Add(new Student(name.Groups["first"].Value, name.Groups["last"].Value,
                            name.Groups["id"].Value, folder, section));
                    else
                        skipped.Add(NameOf(folder));
                }
            }
        }
    }
}
