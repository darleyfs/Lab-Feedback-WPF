using Lab_Feedback_WPF.Models;
using Lab_Feedback_WPF.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Lab_Feedback_WPF.ViewModels
{
    public class MainWindowViewModel : ViewModelBase
    {
        private Student? _selectedStudent;
        private Assignment? _selectedAssignment;
        private FileTabViewModel? _selectedTab;
        private string _selectedFileContent = string.Empty;
        private bool _isSidePanelOpen;
        private bool _isEmptyState = true;
        private bool _isGradeOverviewVisible;
        private string _statusBuilds = "0";
        private string _statusScore = "0";
        private string _statusOutputLog = "N/A";
        private int _violationCount;
        private string _violationTooltip = string.Empty;
        private Brush _violationColor;
        private IEnumerable<int> _violationLines = Enumerable.Empty<int>();
        private string _markerStatus = "Off";
        private string _markerTooltip = string.Empty;
        private Brush _markerColor;
        private readonly MarkerSet? _markerSet;
        private readonly string? _markerSetError;

        private readonly Extractions _extractions;

        public ObservableCollection<Student> Students { get; } = new();
        public ObservableCollection<Assignment> Assignments { get; } = new();
        public ObservableCollection<FileTabViewModel> FileTabs { get; } = new();

        public event Action<string>? Toast;

        public GradingViewModel GradingVM { get; } = new();
        public GradeOverviewViewModel GradeOverviewVM { get; } = new();

        public MainWindowViewModel(Extractions extractions, MarkerSet? markerSet = null, string? markerSetError = null)
        {
            _extractions = extractions;
            _violationColor = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCCCCC"));
            _markerColor = _violationColor;
            _markerSet = markerSet;
            _markerSetError = markerSetError;
            GradingVM.Toast += message => Toast?.Invoke(message);

            OpenFolderCommand = new RelayCommand(OpenFolder);
            RefreshCommand = new RelayCommand(Refresh, () => _lastOpenedPath != null);
            ExitCommand = new RelayCommand(() => Application.Current.Shutdown());
            OpenStudentInExplorerCommand = new RelayCommand(OpenStudentInExplorer);
            CopyStudentInfoCommand = new RelayCommand(CopyStudentInfo);
            OpenAssignmentInExplorerCommand = new RelayCommand(OpenAssignmentInExplorer);
            ToggleSidePanelCommand = new RelayCommand(() => IsSidePanelOpen = !IsSidePanelOpen);
            SelectTabCommand = new RelayCommand<FileTabViewModel>(tab =>
            {
                if (tab != null) SelectedTab = tab;
            });
        }

        // ─── Properties ───────────────────────────────────────────────────────

        public Student? SelectedStudent
        {
            get => _selectedStudent;
            set
            {
                if (SetField(ref _selectedStudent, value))
                    LoadStudentAsync(value);
            }
        }

        public Assignment? SelectedAssignment
        {
            get => _selectedAssignment;
            set
            {
                if (!SetField(ref _selectedAssignment, value)) return;
                try
                {
                    LoadAssignment(value);
                }
                // WPF hides an error thrown by a bound setter, so App's handler never sees it.
                catch (Exception e)
                {
                    ClearFileTabs();
                    Toast?.Invoke($"{_selectedStudent?.FullName} · {value?.Name} couldn't be opened. {e.Message}");
                }
            }
        }

        public FileTabViewModel? SelectedTab
        {
            get => _selectedTab;
            set
            {
                if (_selectedTab != null) _selectedTab.IsSelected = false;
                SetField(ref _selectedTab, value);
                if (value != null)
                {
                    value.IsSelected = true;
                    SelectedFileContent = value.File.Code;
                    IsEmptyState = false;
                    IsGradeOverviewVisible = false;
                }
                ShowViolations();
            }
        }

        public string SelectedFileContent
        {
            get => _selectedFileContent;
            private set => SetField(ref _selectedFileContent, value);
        }

        public bool IsSidePanelOpen
        {
            get => _isSidePanelOpen;
            set => SetField(ref _isSidePanelOpen, value);
        }

        public bool IsEmptyState
        {
            get => _isEmptyState;
            set => SetField(ref _isEmptyState, value);
        }

        public bool IsGradeOverviewVisible
        {
            get => _isGradeOverviewVisible;
            set => SetField(ref _isGradeOverviewVisible, value);
        }

        public string StatusBuilds
        {
            get => _statusBuilds;
            set => SetField(ref _statusBuilds, value);
        }

        public string StatusScore
        {
            get => _statusScore;
            set => SetField(ref _statusScore, value);
        }

        public string StatusOutputLog
        {
            get => _statusOutputLog;
            set => SetField(ref _statusOutputLog, value);
        }

        public int ViolationCount
        {
            get => _violationCount;
            set => SetField(ref _violationCount, value);
        }

        public string ViolationTooltip
        {
            get => _violationTooltip;
            set => SetField(ref _violationTooltip, value);
        }

        public Brush ViolationColor
        {
            get => _violationColor;
            set => SetField(ref _violationColor, value);
        }

        public IEnumerable<int> ViolationLines
        {
            get => _violationLines;
            private set => SetField(ref _violationLines, value);
        }

        public string MarkerStatus
        {
            get => _markerStatus;
            set => SetField(ref _markerStatus, value);
        }

        public string MarkerTooltip
        {
            get => _markerTooltip;
            set => SetField(ref _markerTooltip, value);
        }

        public Brush MarkerColor
        {
            get => _markerColor;
            set => SetField(ref _markerColor, value);
        }

        // ─── Commands ─────────────────────────────────────────────────────────

        public ICommand OpenFolderCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ExitCommand { get; }
        public ICommand OpenStudentInExplorerCommand { get; }
        public ICommand CopyStudentInfoCommand { get; }
        public ICommand OpenAssignmentInExplorerCommand { get; }
        public ICommand ToggleSidePanelCommand { get; }
        public ICommand SelectTabCommand { get; }

        // ─── Folder / Student Loading ─────────────────────────────────────────

        private string? _lastOpenedPath;

        private void OpenFolder()
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog();
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            LoadFolder(dialog.SelectedPath);
        }

        private void Refresh()
        {
            if (_lastOpenedPath != null)
                LoadFolder(_lastOpenedPath);
        }

        public void LoadFolder(string path)
        {
            _lastOpenedPath = path;

            var classFolder = ClassFolder.Load(path);
            Students.Clear();
            foreach (var s in classFolder.Students)
                Students.Add(s);

            GradeOverviewVM.Load(classFolder.Gradebook);

            if (classFolder.Skipped.Count > 0)
                Toast?.Invoke($"Skipped folders that aren't named Last_First-ID or can't be read: {string.Join(", ", classFolder.Skipped)}");
            if (classFolder.Gradebook.Unreadable.Count > 0)
                Toast?.Invoke($"Couldn't read these CSVs, so the grade overview may be incomplete: {string.Join(", ", classFolder.Gradebook.Unreadable)}");
        }

        private async void LoadStudentAsync(Student? student)
        {
            Assignments.Clear();
            if (student?.Folder == null) return;

            var prepared = await _extractions.PrepareAsync(student.Folder, student.FullName);
            // The grader clicked ahead while this student unzipped: their list belongs to the new selection.
            if (student != SelectedStudent) return;

            Assignments.Clear();
            foreach (var a in prepared.Assignments)
                Assignments.Add(a);

            if (prepared.LatestAttemptLeftZipped)
                Toast?.Invoke(prepared.Problem == null
                    ? $"{student.FullName}'s latest attempt wasn't unzipped. Select them again to finish it."
                    : $"{student.FullName}'s latest attempt wasn't fully unzipped. {prepared.Problem} Select them again to retry.");
        }

        // ─── Assignment / File Loading ────────────────────────────────────────

        private void LoadAssignment(Assignment? assignment)
        {
            ClearFileTabs();

            if (assignment?.Name == null || assignment.Folder == null) return;

            IsGradeOverviewVisible = false;
            var submission = Submissions.Open(assignment, _markerSet);
            _violations = submission.Violations;
            _markers = submission.Markers;

            foreach (var file in submission.StudentFiles)
                FileTabs.Add(new FileTabViewModel(file));
            SelectedTab = FileTabs.FirstOrDefault(t => t.File == submission.PrimaryFile);

            StatusBuilds = submission.BuildLog?.Count.ToString() ?? "Missing";
            StatusScore = submission.BuildLog?.LastOrDefault()?.Number.ToString() ?? "N/A";
            StatusOutputLog = submission.HasOutputLog ? "Found" : "Missing";

            GradingVM.LoadResults(submission.Results ?? new LabResults(), _selectedStudent, submission.IsUntested,
                submission.ViolationNames);

            if (submission.Problems.Count > 0)
                Toast?.Invoke($"{_selectedStudent?.FullName} · {assignment.Name}: {string.Join(" ", submission.Problems)}");
        }

        private void ClearFileTabs()
        {
            FileTabs.Clear();
            _selectedTab = null;
            SelectedFileContent = string.Empty;
            IsEmptyState = true;
            _violations = ViolationReport.Empty;
            _markers = ViolationReport.Empty;
            ShowViolations();
            GradingVM.Clear();
        }

        // ─── Violations ───────────────────────────────────────────────────────

        private ViolationReport _violations = ViolationReport.Empty;
        private ViolationReport _markers = ViolationReport.Empty;

        // Markers share the violation line highlight; the status bar keeps them apart.
        private void ShowViolations()
        {
            ViolationLines = _selectedTab != null
                ? _violations.LinesIn(_selectedTab.File.Path).Union(_markers.LinesIn(_selectedTab.File.Path)).ToList()
                : Array.Empty<int>();
            MarkerStatus = _markerSet == null ? (_markerSetError != null ? "Error" : "Off") : _markers.Total.ToString();
            MarkerTooltip = _markerSetError
                ?? (_markerSet == null ? $"Set {MarkerSet.PathVariable} to the staff repo's markers.json to check for markers." : _markers.Summary);
            MarkerColor = _markers.Total > 0 || _markerSetError != null ? Brushes.Orange : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCCCCC"));
            ViolationCount = _violations.Total;
            ViolationTooltip = _violations.Summary;
            ViolationColor = _violations.Total switch
            {
                > 3 => Brushes.Red,
                > 0 => Brushes.Orange,
                _ => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCCCCC"))
            };
        }

        // ─── Context Menu Actions ─────────────────────────────────────────────

        private void OpenStudentInExplorer()
        {
            if (_selectedStudent == null) return;
            if (!string.IsNullOrEmpty(_selectedStudent.Folder) && Directory.Exists(_selectedStudent.Folder))
                Process.Start("explorer.exe", _selectedStudent.Folder);
            else
                MessageBox.Show("Invalid file path or file does not exist.", "Error");
        }

        private void CopyStudentInfo()
        {
            if (_selectedStudent == null) return;
            if (!ClipboardText.TryCopy($"{_selectedStudent.FirstName} {_selectedStudent.LastName}\t{_selectedStudent.IdNumber}"))
                Toast?.Invoke(ClipboardText.BusyMessage);
        }

        private void OpenAssignmentInExplorer()
        {
            if (_selectedAssignment == null) return;
            if (!string.IsNullOrEmpty(_selectedAssignment.Folder) && Directory.Exists(_selectedAssignment.Folder))
                Process.Start("explorer.exe", _selectedAssignment.Folder);
            else
                MessageBox.Show("Invalid folder path or folder does not exist.", "Error");
        }
    }
}
