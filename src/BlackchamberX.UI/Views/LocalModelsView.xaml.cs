using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BlackchamberX.Client;
using Microsoft.Win32;

namespace BlackchamberX.UI.Views;

public sealed record LocalModelRow(string Name, string Family, string Quantization, string Size, string State);

/// <summary>Ollama / LM Studio style model library on the in-house C++ engine.</summary>
public partial class LocalModelsView : UserControl
{
    private readonly MainWindow _w;
    private readonly DispatcherTimer _jobs = new() { Interval = TimeSpan.FromSeconds(2) };

    /// <summary>Creates the local models view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public LocalModelsView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => _jobs.Stop();
        _jobs.Tick += async (_, _) => await PollJobsAsync();
    }

    /// <summary>Formats a byte count.</summary>
    /// <remarks>How it works: GB, MB or KB. Purpose: Readable sizes.</remarks>
    internal static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.00} GB" : bytes >= 1_000_000 ? $"{bytes / 1e6:0.0} MB" : $"{bytes / 1e3:0} KB";

    private string? Selected => (ListModels.SelectedItem as LocalModelRow)?.Name;

    /// <summary>Loads engine status and models.</summary>
    /// <remarks>How it works: Calls the API and fills the list. Purpose: Local models screen.</remarks>
    private async Task LoadAsync()
    {
        await _w.RunAsync(async () =>
        {
            var s = await _w.Client.NativeStatusAsync();
            TxtStatus.Text = s.Available
                ? $"C++ engine v{s.Version} · {s.Threads} threads · {(s.EncryptAtRest ? "AES-256 at rest" : "plain at rest")} · raw model access: {s.RawModelAccess}"
                : "The C++ engine is not installed on the server: " + s.Error;
            ListModels.ItemsSource = (await _w.Client.LocalModelsAsync())
                .Select(m => new LocalModelRow(m.Name, $"{m.Family} {m.ParameterSize}", m.Quantization, Size(m.SizeBytes), m.Loaded ? "loaded" : "on disk")).ToList();
        });
    }

    /// <summary>Shows download progress.</summary>
    /// <remarks>How it works: Polls the job list; reloads when all are finished. Purpose: Pull progress.</remarks>
    private async Task PollJobsAsync()
    {
        try
        {
            var jobs = await _w.Client.PullJobsAsync();
            TxtJobs.Text = string.Join("\n", jobs.Take(4).Select(j => $"{j.Name}: {j.Status}{(j.Total > 0 ? $" {j.Percent}%" : "")}{(j.Error is null ? "" : " — " + j.Error)}"));
            if (jobs.All(j => j.Status is "success" or "error")) { _jobs.Stop(); await LoadAsync(); }
        }
        catch (StudioApiException) { _jobs.Stop(); }
    }

    /// <summary>Starts a model download.</summary>
    /// <remarks>How it works: Calls the API and starts polling. Purpose: Pull button.</remarks>
    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtSource.Text)) { MessageBox.Show("Enter hf.co/user/repo:quant or an https link to a .gguf file."); return; }
        if (await _w.RunAsync(() => _w.Client.StartPullAsync(TxtSource.Text.Trim(), string.IsNullOrWhiteSpace(TxtName.Text) ? null : TxtName.Text.Trim()))) _jobs.Start();
    }

    /// <summary>Imports a .gguf file.</summary>
    /// <remarks>How it works: Open-file dialog, then streams it to the server. Purpose: Offline model import.</remarks>
    private async void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "GGUF models (*.gguf)|*.gguf" };
        if (dlg.ShowDialog() != true) return;
        var name = string.IsNullOrWhiteSpace(TxtName.Text) ? System.IO.Path.GetFileNameWithoutExtension(dlg.FileName).ToLowerInvariant() : TxtName.Text.Trim();
        if (await _w.RunAsync(() => _w.Client.ImportModelAsync(dlg.FileName, name))) await LoadAsync();
    }

    /// <summary>Installs the tiny demo model.</summary>
    /// <remarks>How it works: Calls the API and reloads. Purpose: Try the engine without a download.</remarks>
    private async void BtnDemo_Click(object sender, RoutedEventArgs e) { if (await _w.RunAsync(() => _w.Client.InstallDemoModelAsync())) await LoadAsync(); }
    /// <summary>Reloads the list.</summary>
    /// <remarks>How it works: LoadAsync. Purpose: Refresh button.</remarks>
    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>Loads the selected model.</summary>
    /// <remarks>How it works: Calls the API and reloads. Purpose: Warm a model.</remarks>
    private async void BtnLoad_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (await _w.RunAsync(() => _w.Client.LoadModelAsync(n))) await LoadAsync();
    }

    /// <summary>Unloads the selected model.</summary>
    /// <remarks>How it works: Calls the API and reloads. Purpose: Free memory.</remarks>
    private async void BtnUnload_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (await _w.RunAsync(() => _w.Client.UnloadModelAsync(n))) await LoadAsync();
    }

    /// <summary>Opens the playground with the selected model.</summary>
    /// <remarks>How it works: NavigateTo(PlaygroundView). Purpose: Quick chat.</remarks>
    private void BtnChat_Click(object sender, RoutedEventArgs e) => _w.NavigateTo(new PlaygroundView(_w, Selected));

    /// <summary>Deletes the selected model after confirmation.</summary>
    /// <remarks>How it works: Asks, calls the API and reloads. Purpose: Remove models.</remarks>
    private async void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (MessageBox.Show($"Delete {n}?", "Blackchamber-X", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (await _w.RunAsync(() => _w.Client.DeleteLocalModelAsync(n))) await LoadAsync();
    }

    /// <summary>Quantizes the selected model.</summary>
    /// <remarks>How it works: Calls the API with the chosen format and reloads. Purpose: Smaller models.</remarks>
    private async void BtnQuantize_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        var target = (CmbQuant.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Q8_0";
        if (await _w.RunAsync(() => _w.Client.QuantizeAsync(n, target))) await LoadAsync();
    }
}
