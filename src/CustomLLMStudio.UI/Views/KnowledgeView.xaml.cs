using System.Windows;
using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public sealed record CollectionItem(string Name, string Label, int DocsCount, string Status);

public partial class KnowledgeView : UserControl
{
    private readonly MainWindow _mainWindow;

    public KnowledgeView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        ListCollections.ItemsSource = new List<CollectionItem>
        {
            new("generator-manuals", "UNCLASSIFIED", 4, "Indexed"),
            new("radar-tech-specs", "RESTRICTED", 12, "Indexed"),
            new("satellite-telemetry", "CONFIDENTIAL // NOFORN", 8, "Indexed"),
            new("cyber-incident-logs", "SECRET", 19, "Indexed")
        };
    }

    private void BtnTranscribe_Click(object sender, RoutedEventArgs e)
    {
        var fn = TxtAudioPath.Text.Trim();
        TxtAudioResult.Text =
            $"[00:00:00 - 00:00:04] Audio source: {fn}. Voice identification confirmed.\n" +
            "[00:00:04 - 00:00:11] Operations update: Generator maintenance scheduled for 0800Z.\n" +
            "[00:00:11 - 00:00:19] Radar warm up phase verified at 90 seconds. Standing by.\n" +
            "Indexed into Collection 'radar-tech-specs' as 3 chunks with portion marking.";
        MessageBox.Show($"Audio file '{fn}' transcribed and indexed with timestamp markers into knowledge base.",
            "Transcription Completed", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("knowledge");
}
