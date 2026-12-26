using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BlackchamberX.Client;
using BlackchamberX.UI.Views;

namespace BlackchamberX.UI;

public partial class MainWindow : Window
{
    private readonly Stack<UserControl> _history = new();
    private bool _signingOut;

    /// <summary>The signed-in API session every screen uses.</summary>
    public StudioClient Client { get; }
    private int _busy;

    public MainWindow(StudioClient client)
    {
        InitializeComponent();
        Client = client;
        var a = client.Account!;
        TxtClearance.Text = $"{a.Email} · CLEARANCE: {a.Clearance.ToUpperInvariant()}";
        TxtStatusLeft.Text = $"Connected to {client.BaseAddress}";
        TxtStatusRight.Text = a.IsPrivileged ? $"{a.Type} (administrator)" : a.Type;
        Closing += (_, e) =>
        {
            // the window never closes by itself: closing it means Exit (with confirmation) unless signing out
            if (_signingOut) return;
            e.Cancel = true;
            BtnExit_Click(this, new RoutedEventArgs());
        };
        NavigateTo(new DashboardView(this), isBackNav: true);
    }

    /// <summary>Runs an API call for a screen; errors are shown, never thrown. Returns false when it failed.</summary>
    public async Task<bool> RunAsync(Func<Task> work)
    {
        try
        {
            Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            if (++_busy == 1) BusyOverlay.Visibility = Visibility.Visible;
            await work();
            return true;
        }
        catch (StudioApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
        {
            MessageBox.Show(this, "Your session has ended. Please sign in again.", "Blackchamber-X", MessageBoxButton.OK, MessageBoxImage.Information);
            await SignOutAsync();
            return false;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, App.Describe(ex), "Blackchamber-X", MessageBoxButton.OK, ex is StudioApiException ? MessageBoxImage.Warning : MessageBoxImage.Error);
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            if (--_busy == 0) BusyOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void BtnSignOut_Click(object sender, RoutedEventArgs e) => await SignOutAsync();

    private async Task SignOutAsync()
    {
        try { await Client.SignOutAsync(); } catch (StudioApiException) { /* already signed out on the server */ }
        Client.Dispose();
        _signingOut = true;
        Close();
        ((App)System.Windows.Application.Current).ShowSignIn();
    }

    public void NavigateTo(UserControl view, bool isBackNav = false)
    {
        if (!isBackNav && MainContent.Content is UserControl current)
        {
            _history.Push(current);
        }

        MainContent.Content = view;
        BtnBack.IsEnabled = _history.Count > 0;
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count > 0)
        {
            var previous = _history.Pop();
            NavigateTo(previous, isBackNav: true);
        }
        // If history is empty, never auto-close or exit (per UI/UX specification)
    }

    private void BtnHome_Click(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        NavigateTo(new DashboardView(this), isBackNav: true);
    }

    public void ShowTutorial(string? topic = null)
    {
        if (string.IsNullOrEmpty(topic))
        {
            topic = MainContent.Content switch
            {
                TestingGroundView => "testing",
                ModelsView => "models",
                AgentChatView => "agents",
                KnowledgeView => "knowledge",
                CodeGraphView => "code",
                InboxView => "inbox",
                AuditView => "audit",
                _ => "dashboard"
            };
        }

        var win = new TutorialWindow(topic)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void BtnTutorial_Click(object sender, RoutedEventArgs e) => ShowTutorial();

    private void BtnExit_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "Are you sure you want to exit Blackchamber-X?\nAll active operations and models are securely encrypted at rest.",
            "Confirm Exit — Blackchamber-X",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            _ = Client.SignOutAsync();
            System.Windows.Application.Current.Shutdown();
        }
    }

    private void NavDashboard_Click(object sender, RoutedEventArgs e) => NavigateTo(new DashboardView(this));
    private void NavAgents_Click(object sender, RoutedEventArgs e) => NavigateTo(new AgentChatView(this));
    private void NavTestingGround_Click(object sender, RoutedEventArgs e) => NavigateTo(new TestingGroundView(this));
    private void NavModels_Click(object sender, RoutedEventArgs e) => NavigateTo(new ModelsView(this));
    private void NavKnowledge_Click(object sender, RoutedEventArgs e) => NavigateTo(new KnowledgeView(this));
    private void NavCode_Click(object sender, RoutedEventArgs e) => NavigateTo(new CodeGraphView(this));
    private void NavInbox_Click(object sender, RoutedEventArgs e) => NavigateTo(new InboxView(this));
    private void NavAudit_Click(object sender, RoutedEventArgs e) => NavigateTo(new AuditView(this));
    private void NavLocalModels_Click(object sender, RoutedEventArgs e) => NavigateTo(new LocalModelsView(this));
    private void NavPlayground_Click(object sender, RoutedEventArgs e) => NavigateTo(new PlaygroundView(this));
    private void NavBrowser_Click(object sender, RoutedEventArgs e) => NavigateTo(new BrowserAgentView(this));
    private void NavTokens_Click(object sender, RoutedEventArgs e) => NavigateTo(new TokenSaverView(this));
    private void NavLab_Click(object sender, RoutedEventArgs e) => NavigateTo(new SecurityLabView(this));
    private void NavCrypto_Click(object sender, RoutedEventArgs e) => NavigateTo(new EncryptionView(this));
}
