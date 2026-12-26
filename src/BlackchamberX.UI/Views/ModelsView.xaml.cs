using System.Windows;
using System.Windows.Controls;

namespace BlackchamberX.UI.Views;

public sealed record ModelItem(string Name, string Runtime, string Parameters, string Classification, string Loss, string Status);

public partial class ModelsView : UserControl
{
    private readonly MainWindow _mainWindow;

    /// <summary>Creates the models view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public ModelsView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Formats a byte count.</summary>
    /// <remarks>How it works: GB, MB or KB. Purpose: Readable sizes.</remarks>
    private static string Size(long bytes) => bytes switch
    {
        <= 0 => "—",
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{bytes / 1024.0:0} KB"
    };

    /// <summary>Loads models, media engines and runtimes.</summary>
    /// <remarks>How it works: Calls the API for each panel. Purpose: Models screen.</remarks>
    private async Task LoadAsync()
    {
        var c = _mainWindow.Client;
        await _mainWindow.RunAsync(async () =>
        {
            ListModels.ItemsSource = (await c.ModelsAsync())
                .Select(m => new ModelItem(m.Name, m.Runtime, Size(m.FileSizeBytes), m.Label, m.Format, m.Promoted ? "Promoted" : m.Status))
                .ToList();
        });
        await _mainWindow.RunAsync(async () =>
        {
            var media = await c.MediaModelsAsync();
            TxtMedia.Text = media.Installed.Count == 0
                ? "No speech, voice or image model installed yet. An administrator installs them on the web console's Media models screen."
                : string.Join("\n", media.Installed.Select(m => $"• {m.Name} ({m.Kind}, {Size(m.SizeBytes)})"));
        });
        await _mainWindow.RunAsync(async () =>
        {
            var health = await c.HealthAsync();
            TxtRuntimes.Text = string.Join("\n", health.Runtimes.Select(r => $"• {r.Runtime}: {(r.Available ? "available" : "not available")}"));
        });
        await LoadJobsAsync();
    }

    /// <summary>Loads training jobs.</summary>
    /// <remarks>How it works: Calls the API. Purpose: Job list.</remarks>
    private async Task LoadJobsAsync()
        => await _mainWindow.RunAsync(async () => ListJobs.ItemsSource = await _mainWindow.Client.TrainingJobsAsync());

    /// <summary>Reloads training jobs.</summary>
    /// <remarks>How it works: LoadJobsAsync. Purpose: Refresh button.</remarks>
    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await LoadJobsAsync();

    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("models"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("models");
}
