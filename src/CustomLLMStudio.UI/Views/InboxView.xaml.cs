using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public sealed record SessionRow(string Title, string Agent, string Customer, string Status, string Updated);

public partial class InboxView : UserControl
{
    private readonly MainWindow _mainWindow;

    public InboxView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        ListSessions.ItemsSource = new List<SessionRow>
        {
            new("Incident Report #412", "secops-sentinel", "analyst@zarqev.mil", "Open", "2 mins ago"),
            new("Radar Pre-flight Check", "radar-ops", "pilot@zarqev.mil", "Resolved", "15 mins ago"),
            new("Generator Spec Verification", "generator-tech", "engineer@zarqev.mil", "Open", "1 hour ago")
        };
    }

    private void BtnPageTutorial_Click(object sender, System.Windows.RoutedEventArgs e) => _mainWindow.ShowTutorial("inbox");
}
