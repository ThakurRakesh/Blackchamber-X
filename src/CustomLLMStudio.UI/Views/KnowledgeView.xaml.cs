using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace CustomLLMStudio.UI.Views;

public sealed record CollectionItem(string Id, string Name, string Label, int DocsCount, string Status);

public partial class KnowledgeView : UserControl
{
    private static readonly string[] AudioExtensions = [".wav", ".mp3", ".m4a", ".ogg", ".flac"];
    private readonly MainWindow _mainWindow;

    public KnowledgeView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync(string? selectId = null)
    {
        await _mainWindow.RunAsync(async () =>
        {
            var client = _mainWindow.Client;
            var items = new List<CollectionItem>();
            foreach (var c in await client.CollectionsAsync())
            {
                var docs = await client.DocumentsAsync(c.Id);
                items.Add(new CollectionItem(c.Id, c.Name, c.Label, docs.Count, $"v{c.ActiveVersion} · {docs.Count(d => d.Status == "Indexed")} indexed"));
            }
            ListCollections.ItemsSource = items;
            ListCollections.SelectedItem = items.FirstOrDefault(i => i.Id == selectId) ?? items.FirstOrDefault();
            if (items.Count == 0) TxtAudioResult.Text = "No collections are visible at your clearance. Create one in the web console.";
        });
    }

    private void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose a document or audio file",
            Filter = "Documents and audio|*.txt;*.md;*.pdf;*.docx;*.csv;*.html;*.htm;*.json;*.log;*.wav;*.mp3;*.m4a;*.ogg;*.flac|All files|*.*"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) TxtAudioPath.Text = dlg.FileName;
    }

    private bool TryGetTarget(out CollectionItem collection, out string path)
    {
        collection = (ListCollections.SelectedItem as CollectionItem)!;
        path = TxtAudioPath.Text.Trim().Trim('"');
        if (collection is null)
        {
            MessageBox.Show(Window.GetWindow(this), "Select a collection first.", "Knowledge", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (!File.Exists(path))
        {
            MessageBox.Show(Window.GetWindow(this), "Choose a file that exists (use Browse…).", "Knowledge", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    private async void BtnUpload_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetTarget(out var col, out var path)) return;
        if (AudioExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            BtnTranscribe_Click(sender, e);
            return;
        }
        await _mainWindow.RunAsync(async () =>
        {
            TxtAudioResult.Text = $"Adding {Path.GetFileName(path)}…";
            var doc = await _mainWindow.Client.UploadDocumentAsync(col.Id, path);
            TxtAudioResult.Text = $"{doc.SourceUri}: {doc.Status}, {doc.ChunkCount} chunks, labelled {doc.Label}." +
                                  (string.IsNullOrEmpty(doc.StatusReason) ? "" : $" {doc.StatusReason}");
            await LoadAsync(col.Id);
        });
    }

    private async void BtnTranscribe_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetTarget(out var col, out var path)) return;
        await _mainWindow.RunAsync(async () =>
        {
            TxtAudioResult.Text = $"Transcribing {Path.GetFileName(path)}… this can take a while for long recordings.";
            var r = await _mainWindow.Client.IngestAudioAsync(col.Id, path);
            TxtAudioResult.Text = $"{r.Document.SourceUri}: {TimeSpan.FromSeconds(r.DurationSeconds):hh\\:mm\\:ss} of audio, {r.Segments} segments, " +
                                  $"{r.Document.ChunkCount} chunks indexed into '{col.Name}' ({r.Document.Label}).";
            await LoadAsync(col.Id);
        });
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("knowledge");
}
