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

    /// <summary>Creates the main window.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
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

    /// <summary>Signs out when the button is clicked.</summary>
    /// <remarks>How it works: Calls SignOutAsync. Purpose: Header Sign out button.</remarks>
    private async void BtnSignOut_Click(object sender, RoutedEventArgs e) => await SignOutAsync();

    /// <summary>Signs out and returns to the sign-in window.</summary>
    /// <remarks>How it works: Ends the server session, disposes the client and reopens sign-in. Purpose: Clean sign-out.</remarks>
    private async Task SignOutAsync()
    {
        try { await Client.SignOutAsync(); } catch (StudioApiException) { /* already signed out on the server */ }
        Client.Dispose();
        _signingOut = true;
        Close();
        ((App)System.Windows.Application.Current).ShowSignIn();
    }

    /// <summary>Shows a screen.</summary>
    /// <remarks>How it works: Pushes the current screen on the history unless going back, then swaps the content. Purpose: Navigation with a working Back button.</remarks>
    public void NavigateTo(UserControl view, bool isBackNav = false)
    {
        if (!isBackNav && MainContent.Content is UserControl current)
        {
            _history.Push(current);
        }

        MainContent.Content = view;
        BtnBack.IsEnabled = _history.Count > 0;
    }

    /// <summary>Goes back to the previous screen.</summary>
    /// <remarks>How it works: Pops the history. Purpose: Back button.</remarks>
    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count > 0)
        {
            var previous = _history.Pop();
            NavigateTo(previous, isBackNav: true);
        }
        // If history is empty, never auto-close or exit (per UI/UX specification)
    }

    /// <summary>Goes to the dashboard.</summary>
    /// <remarks>How it works: Clears the history and shows the dashboard. Purpose: Home button.</remarks>
    private void BtnHome_Click(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        NavigateTo(new DashboardView(this), isBackNav: true);
    }

    /// <summary>Opens the tutorial window.</summary>
    /// <remarks>How it works: Optionally on a topic. Purpose: Built-in help.</remarks>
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

    /// <summary>Opens the tutorial.</summary>
    /// <remarks>How it works: Calls ShowTutorial. Purpose: Help button.</remarks>
    private void BtnTutorial_Click(object sender, RoutedEventArgs e) => ShowTutorial();

    /// <summary>Asks before closing the app.</summary>
    /// <remarks>How it works: Confirms, then shuts down. Purpose: Exit button.</remarks>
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

    /// <summary>Shows the dashboard.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavDashboard_Click(object sender, RoutedEventArgs e) => NavigateTo(new DashboardView(this));
    /// <summary>Shows agent chat.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavAgents_Click(object sender, RoutedEventArgs e) => NavigateTo(new AgentChatView(this));
    /// <summary>Shows the testing ground.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavTestingGround_Click(object sender, RoutedEventArgs e) => NavigateTo(new TestingGroundView(this));
    /// <summary>Shows models and training.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavModels_Click(object sender, RoutedEventArgs e) => NavigateTo(new ModelsView(this));
    /// <summary>Shows knowledge.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavKnowledge_Click(object sender, RoutedEventArgs e) => NavigateTo(new KnowledgeView(this));
    /// <summary>Shows the code graph.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavCode_Click(object sender, RoutedEventArgs e) => NavigateTo(new CodeGraphView(this));
    /// <summary>Shows the inbox.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavInbox_Click(object sender, RoutedEventArgs e) => NavigateTo(new InboxView(this));
    /// <summary>Shows the audit log.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavAudit_Click(object sender, RoutedEventArgs e) => NavigateTo(new AuditView(this));
    /// <summary>Shows local models.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavLocalModels_Click(object sender, RoutedEventArgs e) => NavigateTo(new LocalModelsView(this));
    /// <summary>Shows the chat playground.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavPlayground_Click(object sender, RoutedEventArgs e) => NavigateTo(new PlaygroundView(this));
    /// <summary>Shows the browser agent.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavBrowser_Click(object sender, RoutedEventArgs e) => NavigateTo(new BrowserAgentView(this));
    /// <summary>Shows the token saver and search.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavTokens_Click(object sender, RoutedEventArgs e) => NavigateTo(new TokenSaverView(this));
    /// <summary>Shows the security testing lab.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavLab_Click(object sender, RoutedEventArgs e) => NavigateTo(new SecurityLabView(this));
    /// <summary>Shows encryption.</summary>
    /// <remarks>How it works: NavigateTo. Purpose: Sidebar.</remarks>
    private void NavCrypto_Click(object sender, RoutedEventArgs e) => NavigateTo(new EncryptionView(this));
}
