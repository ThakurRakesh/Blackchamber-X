using System.Windows;
using System.Windows.Controls;
using CustomLLMStudio.UI.Views;

namespace CustomLLMStudio.UI;

public partial class MainWindow : Window
{
    private readonly Stack<UserControl> _history = new();

    public MainWindow()
    {
        InitializeComponent();
        NavigateTo(new DashboardView(this), isBackNav: true);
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
            "Are you sure you want to exit Custom LLM Studio?\nAll active operations and models are securely encrypted at rest.",
            "Confirm Exit — ZARQEV TECHNOLOGIES",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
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
}
