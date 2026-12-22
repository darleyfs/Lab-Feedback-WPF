using Lab_Feedback_WPF.Services;

namespace Lab_Feedback_WPF.ViewModels
{
    public class FileTabViewModel : ViewModelBase
    {
        private bool _isSelected;

        public StudentFile File { get; }
        public string FileName => File.Name;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }

        public FileTabViewModel(StudentFile file) => File = file;
    }
}
