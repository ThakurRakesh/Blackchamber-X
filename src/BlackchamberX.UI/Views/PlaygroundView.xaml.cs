using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using BlackchamberX.Client;

namespace BlackchamberX.UI.Views;

/// <summary>LM Studio style chat playground over a local GGUF model.</summary>
public partial class PlaygroundView : UserControl
{
    private readonly MainWindow _w;
    private readonly List<ChatMessage> _history = new();
    private CancellationTokenSource? _cts;

    /// <summary>Creates the playground view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public PlaygroundView(MainWindow w, string? model = null)
    {
        InitializeComponent();
        _w = w;
        Loaded += async (_, _) => await _w.RunAsync(async () =>
        {
            var models = (await _w.Client.LocalModelsAsync()).Select(m => m.Name).ToList();
            CmbModel.ItemsSource = models;
            CmbModel.SelectedItem = model is not null && models.Contains(model) ? model : models.FirstOrDefault();
            if (models.Count == 0) TxtStats.Text = "No local models yet: add one on the Local models screen.";
        });
    }

    /// <summary>Sends the message and streams the reply.</summary>
    /// <remarks>How it works: Builds the conversation, streams tokens into the chat box and shows speed stats. Purpose: LM Studio-style chat.</remarks>
    private async void BtnSend_Click(object sender, RoutedEventArgs e)
    {
        var text = TxtMessage.Text.Trim();
        if (text.Length == 0 || CmbModel.SelectedItem is not string model) return;
        _history.Add(new ChatMessage("user", text));
        TxtChat.AppendText($"You: {text}\n\nAssistant: ");
        TxtMessage.Clear();
        var messages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(TxtSystem.Text)) messages.Add(new ChatMessage("system", TxtSystem.Text.Trim()));
        messages.AddRange(_history);
        var temp = double.TryParse(TxtTemp.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 0.7;
        var max = int.TryParse(TxtMax.Text, out var m) ? m : 256;
        var reply = new System.Text.StringBuilder();
        _cts = new CancellationTokenSource();
        BtnSend.IsEnabled = false;
        TxtStats.Text = "Generating…";
        await _w.RunAsync(async () =>
        {
            try
            {
                var stats = await _w.Client.PlaygroundChatAsync(model, messages, temp, max, ChkSave.IsChecked == true, piece => Dispatcher.Invoke(() =>
                {
                    reply.Append(piece);
                    TxtChat.AppendText(piece);
                    TxtChat.ScrollToEnd();
                }), _cts.Token);
                if (stats is not null)
                    TxtStats.Text = $"{stats.EvalTokens} tokens · {stats.TokensPerSecond:0.0} tok/s · first token {stats.TimeToFirstTokenMs:0} ms · prompt {stats.PromptTokens} ({stats.CachedTokens} cached) · {stats.DoneReason}";
            }
            catch (OperationCanceledException) { TxtStats.Text = "Stopped."; }
        });
        TxtChat.AppendText("\n\n");
        _history.Add(new ChatMessage("assistant", reply.ToString()));
        BtnSend.IsEnabled = true;
    }

    /// <summary>Stops the current reply.</summary>
    /// <remarks>How it works: Cancels the token. Purpose: Stop button.</remarks>
    private void BtnStop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>Starts a new chat.</summary>
    /// <remarks>How it works: Clears history and text. Purpose: New chat button.</remarks>
    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        TxtChat.Clear();
        TxtStats.Text = "";
    }
}
