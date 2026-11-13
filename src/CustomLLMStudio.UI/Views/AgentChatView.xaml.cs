using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using CustomLLMStudio.Client;

namespace CustomLLMStudio.UI.Views;

public partial class AgentChatView : UserControl
{
    private readonly MainWindow _mainWindow;

    private readonly List<ChatMessage> _history = new();
    private string? _sessionId;

    public AgentChatView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAgentsAsync();
    }

    private async Task LoadAgentsAsync()
    {
        await _mainWindow.RunAsync(async () =>
        {
            var agents = (await _mainWindow.Client.AgentsAsync()).Where(a => !a.Disabled).OrderBy(a => a.Name).ToList();
            CmbAgents.ItemsSource = agents;
            if (agents.Count == 0)
            {
                AddBotMessage("No agents are available to you yet. Build one in the web console, or ask an administrator to publish one.");
                BtnSend.IsEnabled = false;
                return;
            }
            CmbAgents.SelectedIndex = 0;
        });
    }

    private void CmbAgents_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbAgents.SelectedItem is not AgentInfo a) return;
        TxtScope.Text = $"SCOPE: {a.Scope}";
        TxtCeiling.Text = $"CEILING: {a.Ceiling}";
        ResetConversation($"Chatting with {a.Name}. {a.Description}");
    }

    private void ResetConversation(string greeting)
    {
        _history.Clear();
        _sessionId = Guid.NewGuid().ToString("N");
        ChatMessages.Children.Clear();
        AddBotMessage(greeting);
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
        => ResetConversation(CmbAgents.SelectedItem is AgentInfo a ? $"New conversation with {a.Name}." : "New conversation.");

    private async void TxtPrompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && BtnSend.IsEnabled) await SendMessageAsync();
    }

    private async void BtnSend_Click(object sender, RoutedEventArgs e) => await SendMessageAsync();

    private async Task SendMessageAsync()
    {
        var text = TxtPrompt.Text.Trim();
        if (string.IsNullOrEmpty(text) || CmbAgents.SelectedItem is not AgentInfo agent) return;
        TxtPrompt.Text = string.Empty;
        AddUserMessage(text);
        _history.Add(new ChatMessage("user", text));
        BtnSend.IsEnabled = false;
        var ok = await _mainWindow.RunAsync(async () =>
        {
            var reply = await _mainWindow.Client.ChatAsync(agent.Slug, _history.ToList(), _sessionId);
            _history.Add(new ChatMessage("assistant", reply.Text));
            var meta = reply.Meta;
            var footer = meta.Refused
                ? "\n\n[Refused: outside this agent's approved scope]"
                : meta.Citations is { Count: > 0 } cites
                    ? "\n\nSources: " + string.Join("; ", cites.Select(c => $"[{c.N}] {c.Source} ({c.Label})"))
                    : string.Empty;
            AddBotMessage($"({meta.Classification}) {reply.Text}{footer}");
        });
        if (!ok) _history.RemoveAt(_history.Count - 1);   // let the user retry the same question
        BtnSend.IsEnabled = true;
        TxtPrompt.Focus();
    }

    private void AddUserMessage(string text)
    {
        var border = new Border
        {
            Background = (Brush)FindResource("PrimaryBlue"),
            CornerRadius = new CornerRadius(8, 8, 2, 8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(60, 4, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var tb = new TextBlock
        {
            Text = text,
            Foreground = (Brush)FindResource("TextLight"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13
        };
        border.Child = tb;
        ChatMessages.Children.Add(border);
        ChatScroll.ScrollToBottom();
    }

    private void AddBotMessage(string text)
    {
        var border = new Border
        {
            Background = (Brush)FindResource("BgCard"),
            BorderBrush = (Brush)FindResource("BorderColor"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8, 8, 8, 2),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 60, 4),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var tb = new TextBlock
        {
            Text = text,
            Foreground = (Brush)FindResource("TextLight"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13
        };
        border.Child = tb;
        ChatMessages.Children.Add(border);
        ChatScroll.ScrollToBottom();
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("agents");
}
