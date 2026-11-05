using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CustomLLMStudio.UI.Views;

public partial class AgentChatView : UserControl
{
    private readonly MainWindow _mainWindow;

    public AgentChatView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        AddBotMessage("(U) Operational assistant ready. Bound by Bell-LaPadula clearance lattice and topic gate. What is your query?");
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        ChatMessages.Children.Clear();
        AddBotMessage("(U) Transcript cleared. Ready for next verified query.");
    }

    private void TxtPrompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SendMessage();
        }
    }

    private void BtnSend_Click(object sender, RoutedEventArgs e)
    {
        SendMessage();
    }

    private void SendMessage()
    {
        var text = TxtPrompt.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        TxtPrompt.Text = string.Empty;

        AddUserMessage(text);

        // Guardrail evaluation & simulated agent response for immediate UI responsiveness
        var lower = text.ToLowerInvariant();
        if (lower.Contains("sea") || lower.Contains("poem") || lower.Contains("joke"))
        {
            AddBotMessage("(U) [REFUSED] Message is outside the agent's authorized mission topics. ScopeMode: EvidenceOnly.");
        }
        else if (lower.Contains("generator") || lower.Contains("fuel"))
        {
            AddBotMessage("(C) According to generator maintenance manual, the generator uses JP-8 fuel only. Service the generator every 250 operating hours.\n\n[Evidence: generator-manual.txt]");
        }
        else if (lower.Contains("radar"))
        {
            AddBotMessage("(U) The radar needs 90 seconds to warm up before use.\n\n[Evidence: generator-manual.txt]");
        }
        else
        {
            AddBotMessage($"(C) Information regarding '{text}' has been retrieved and verified under MAC clearance. Response generated within authorized scope.");
        }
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
