using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using BlackchamberX.Client;

namespace BlackchamberX.UI.Views;

public partial class AgentChatView : UserControl
{
    private readonly MainWindow _mainWindow;

    private readonly List<ChatMessage> _history = new();
    private string? _sessionId;

    /// <summary>Creates the agent chat view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public AgentChatView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAgentsAsync();
    }

    /// <summary>Loads the agents the user may chat with.</summary>
    /// <remarks>How it works: Calls the API and fills the picker. Purpose: Agent chat.</remarks>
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

    /// <summary>Starts a new conversation when another agent is chosen.</summary>
    /// <remarks>How it works: Resets with the agent's greeting. Purpose: Agent chat.</remarks>
    private void CmbAgents_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbAgents.SelectedItem is not AgentInfo a) return;
        TxtScope.Text = $"SCOPE: {a.Scope}";
        TxtCeiling.Text = $"CEILING: {a.Ceiling}";
        ResetConversation($"Chatting with {a.Name}. {a.Description}");
    }

    /// <summary>Clears the conversation.</summary>
    /// <remarks>How it works: Empties history and messages, shows a greeting. Purpose: New chat.</remarks>
    private void ResetConversation(string greeting)
    {
        _history.Clear();
        _sessionId = Guid.NewGuid().ToString("N");
        ChatMessages.Children.Clear();
        AddBotMessage(greeting);
    }

    /// <summary>Starts a new conversation.</summary>
    /// <remarks>How it works: ResetConversation. Purpose: Clear button.</remarks>
    private void BtnClear_Click(object sender, RoutedEventArgs e)
        => ResetConversation(CmbAgents.SelectedItem is AgentInfo a ? $"New conversation with {a.Name}." : "New conversation.");

    /// <summary>Sends on Enter.</summary>
    /// <remarks>How it works: Calls SendMessageAsync. Purpose: Keyboard-friendly chat.</remarks>
    private async void TxtPrompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && BtnSend.IsEnabled) await SendMessageAsync();
    }

    /// <summary>Sends the message.</summary>
    /// <remarks>How it works: Calls SendMessageAsync. Purpose: Send button.</remarks>
    private async void BtnSend_Click(object sender, RoutedEventArgs e) => await SendMessageAsync();

    /// <summary>Sends the message and shows the reply.</summary>
    /// <remarks>How it works: Calls the API with the history and shows the answer with its label and citations. Purpose: Agent chat.</remarks>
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

    /// <summary>Adds the user's bubble.</summary>
    /// <remarks>How it works: Builds a styled Border. Purpose: Chat display.</remarks>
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

    /// <summary>Adds the agent's bubble.</summary>
    /// <remarks>How it works: Builds a styled Border. Purpose: Chat display.</remarks>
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

    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("agents"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("agents");
}
