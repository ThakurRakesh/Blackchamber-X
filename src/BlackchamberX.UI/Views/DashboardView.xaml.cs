using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BlackchamberX.UI.Views;

public partial class DashboardView : UserControl
{
    private readonly MainWindow _mainWindow;

    /// <summary>Creates the dashboard view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public DashboardView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Live counts from the Studio. Each tile loads on its own, so one failure doesn't blank the rest.</summary>
    private async Task LoadAsync()
    {
        var c = _mainWindow.Client;
        await _mainWindow.RunAsync(async () =>
        {
            var agents = await c.AgentsAsync();
            TxtAgents.Text = $"{agents.Count} agent{(agents.Count == 1 ? "" : "s")}";
            TxtAgentsSub.Text = $"{agents.Count(a => a.IsPublished && !a.Disabled)} published and active";
        });
        await _mainWindow.RunAsync(async () =>
        {
            var models = await c.ModelsAsync();
            TxtModels.Text = $"{models.Count} model{(models.Count == 1 ? "" : "s")}";
            TxtModelsSub.Text = $"{models.Count(m => m.Status == "Valid")} validated · {models.Count(m => m.IsTrained)} trained here";
        });
        await _mainWindow.RunAsync(async () =>
        {
            var cols = await c.CollectionsAsync();
            TxtCollections.Text = $"{cols.Count} collection{(cols.Count == 1 ? "" : "s")}";
            TxtCollectionsSub.Text = "Visible at your clearance";
        });
        if (c.Account?.IsPrivileged == true)
        {
            await _mainWindow.RunAsync(async () =>
            {
                var check = await c.VerifyAuditAsync();
                TxtAudit.Text = check.Intact ? "Chain intact" : "CHAIN BROKEN";
                TxtAudit.Foreground = check.Intact ? (Brush)FindResource("AccentGreen") : (Brush)FindResource("AccentRed");
                TxtAuditSub.Text = $"{check.EventsChecked:N0} events checked";
            });
        }
        else
        {
            TxtAudit.Text = "Admins only";
            TxtAuditSub.Text = "Ask an administrator";
        }
    }

    /// <summary>Opens agent chat.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Quick action.</remarks>
    private void BtnQuickChat_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new AgentChatView(_mainWindow));
    /// <summary>Opens models and training.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Quick action.</remarks>
    private void BtnQuickTrain_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new ModelsView(_mainWindow));
    /// <summary>Opens knowledge.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Quick action.</remarks>
    private void BtnQuickIngest_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new KnowledgeView(_mainWindow));
    /// <summary>Opens the audit log.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Quick action.</remarks>
    private void BtnQuickAudit_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new AuditView(_mainWindow));
    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("dashboard"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("dashboard");
}
