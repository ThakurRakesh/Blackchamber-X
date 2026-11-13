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
        Loaded += async (_, _) => await LoadAsync();
    }

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now"
            : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago"
            : utc.ToLocalTime().ToString("yyyy-MM-dd");
    }

    private async Task LoadAsync()
    {
        await _mainWindow.RunAsync(async () =>
        {
            var agents = (await _mainWindow.Client.AgentsAsync()).ToDictionary(a => a.Id, a => a.Name);
            ListSessions.ItemsSource = (await _mainWindow.Client.InboxSessionsAsync())
                .Select(s => new SessionRow(s.Title, agents.GetValueOrDefault(s.AgentId, s.AgentId),
                    s.CustomerEmail ?? s.CustomerName ?? "—", s.Status, Ago(s.UpdatedUtc)))
                .ToList();
        });
    }

    private void BtnPageTutorial_Click(object sender, System.Windows.RoutedEventArgs e) => _mainWindow.ShowTutorial("inbox");
}
