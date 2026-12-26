using System.Windows.Controls;

namespace BlackchamberX.UI.Views;

public sealed record SessionRow(string Title, string Agent, string Customer, string Status, string Updated);

public partial class InboxView : UserControl
{
    private readonly MainWindow _mainWindow;

    /// <summary>Creates the inbox view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public InboxView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Formats a time as 'x minutes ago'.</summary>
    /// <remarks>How it works: Picks seconds, minutes, hours or days. Purpose: Readable times.</remarks>
    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now"
            : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago"
            : utc.ToLocalTime().ToString("yyyy-MM-dd");
    }

    /// <summary>Loads inbox sessions.</summary>
    /// <remarks>How it works: Calls the API and fills the list. Purpose: Inbox screen.</remarks>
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

    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("inbox"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, System.Windows.RoutedEventArgs e) => _mainWindow.ShowTutorial("inbox");
}
