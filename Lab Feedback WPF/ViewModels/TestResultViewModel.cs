using Lab_Feedback_WPF.Models;
using System.Windows.Media;

namespace Lab_Feedback_WPF.ViewModels
{
    public class TestResultViewModel : ViewModelBase
    {
        private string _comments;

        public TestResult Model { get; }
        public string Name => Model.Name;
        public float PointsTotal => Model.PointsTotal;
        public string PointsTotalText => $" / {PointsTotal:F2}";
        public string DisplayDescription => string.IsNullOrWhiteSpace(Model.Description)
            ? "No description provided." : Model.Description;
        public bool HasDescription => !string.IsNullOrWhiteSpace(Model.Description);

        public float GradedPoints
        {
            get => Model.GradedPoints;
            set
            {
                if (_sheet.SetPoints(Model, value)) NotifyScoreChanged();
            }
        }

        public string PointsText => Model.GradedPoints.ToString("F2");

        public string Comments
        {
            get => _comments;
            set
            {
                if (SetField(ref _comments, value))
                    Model.Comments = value;
            }
        }

        public bool HasComments => !string.IsNullOrEmpty(_comments);

        public SolidColorBrush IndicatorColor => ScoreBrushes.For(FeedbackSheet.Band(Model.GradedPoints, PointsTotal));

        public event EventHandler? ScoreChanged;

        // Rubric rows with requirements are graded by ticking requirements, not by typing points.
        public IReadOnlyList<RequirementViewModel> Requirements { get; }
        public bool HasRequirements => Model.HasRequirements;
        public bool IsPointsEditable => !HasRequirements;
        public bool ShowDescription => !HasRequirements;
        public string LevelText => HasRequirements ? TestResult.LevelNames[Model.LevelIndex()] : string.Empty;

        private readonly FeedbackSheet _sheet;

        public TestResultViewModel(TestResult model, FeedbackSheet sheet)
        {
            Model = model;
            _sheet = sheet;
            _comments = model.Comments;

            Requirements = model.Requirements.Select(r => new RequirementViewModel(r, met => _sheet.SetMet(Model, r, met))).ToList();
            foreach (var requirement in Requirements)
                requirement.MetChanged += (_, _) =>
                {
                    NotifyScoreChanged();
                    OnPropertyChanged(nameof(LevelText));
                };
        }

        private void NotifyScoreChanged()
        {
            OnPropertyChanged(nameof(GradedPoints));
            OnPropertyChanged(nameof(IndicatorColor));
            OnPropertyChanged(nameof(PointsText));
            ScoreChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
