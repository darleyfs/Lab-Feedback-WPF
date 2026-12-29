using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Lab_Feedback_WPF.Views
{
    public partial class GradeOverviewView : UserControl
    {
        public GradeOverviewView()
        {
            InitializeComponent();
        }

        private void CopyStatus_TargetUpdated(object sender, System.Windows.Data.DataTransferEventArgs e)
        {
            var tb = (TextBlock)sender;
            var peer = UIElementAutomationPeer.FromElement(tb) ?? UIElementAutomationPeer.CreatePeerForElement(tb);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
