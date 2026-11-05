using System.Windows;
using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public partial class DashboardView : UserControl
{
    private readonly MainWindow _mainWindow;

    public DashboardView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
    }

    private void BtnQuickChat_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new AgentChatView(_mainWindow));
    private void BtnQuickTrain_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new ModelsView(_mainWindow));
    private void BtnQuickIngest_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new KnowledgeView(_mainWindow));
    private void BtnQuickAudit_Click(object sender, RoutedEventArgs e) => _mainWindow.NavigateTo(new AuditView(_mainWindow));
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("dashboard");
}
