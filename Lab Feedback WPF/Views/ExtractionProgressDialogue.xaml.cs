using Lab_Feedback_WPF.Services;
using System.Windows;
using Wpf.Ui.Controls;

namespace Lab_Feedback_WPF.Views
{
    /// <summary>A view of every extraction's card. <see cref="Extractions"/> decides when it shows.</summary>
    public partial class ExtractionProgressDialog : FluentWindow
    {
        private readonly Extractions _extractions;

        public ExtractionProgressDialog(Extractions extractions)
        {
            InitializeComponent();
            _extractions = extractions;
            DataContext = extractions;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e) =>
            _extractions.Cancel((ExtractionCard)((FrameworkElement)sender).DataContext);

        private void CancelAllButton_Click(object sender, RoutedEventArgs e) => _extractions.CancelAll();
    }
}
