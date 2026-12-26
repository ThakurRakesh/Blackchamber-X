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

    public LocalModelsView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => _jobs.Stop();
        _jobs.Tick += async (_, _) => await PollJobsAsync();
    }

    internal static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.00} GB" : bytes >= 1_000_000 ? $"{bytes / 1e6:0.0} MB" : $"{bytes / 1e3:0} KB";

    private string? Selected => (ListModels.SelectedItem as LocalModelRow)?.Name;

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

    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtSource.Text)) { MessageBox.Show("Enter hf.co/user/repo:quant or an https link to a .gguf file."); return; }
        if (await _w.RunAsync(() => _w.Client.StartPullAsync(TxtSource.Text.Trim(), string.IsNullOrWhiteSpace(TxtName.Text) ? null : TxtName.Text.Trim()))) _jobs.Start();
    }

    private async void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "GGUF models (*.gguf)|*.gguf" };
        if (dlg.ShowDialog() != true) return;
        var name = string.IsNullOrWhiteSpace(TxtName.Text) ? System.IO.Path.GetFileNameWithoutExtension(dlg.FileName).ToLowerInvariant() : TxtName.Text.Trim();
        if (await _w.RunAsync(() => _w.Client.ImportModelAsync(dlg.FileName, name))) await LoadAsync();
    }

    private async void BtnDemo_Click(object sender, RoutedEventArgs e) { if (await _w.RunAsync(() => _w.Client.InstallDemoModelAsync())) await LoadAsync(); }
    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void BtnLoad_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (await _w.RunAsync(() => _w.Client.LoadModelAsync(n))) await LoadAsync();
    }

    private async void BtnUnload_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (await _w.RunAsync(() => _w.Client.UnloadModelAsync(n))) await LoadAsync();
    }

    private void BtnChat_Click(object sender, RoutedEventArgs e) => _w.NavigateTo(new PlaygroundView(_w, Selected));

    private async void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        if (MessageBox.Show($"Delete {n}?", "Blackchamber-X", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (await _w.RunAsync(() => _w.Client.DeleteLocalModelAsync(n))) await LoadAsync();
    }

    private async void BtnQuantize_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } n) return;
        var target = (CmbQuant.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Q8_0";
        if (await _w.RunAsync(() => _w.Client.QuantizeAsync(n, target))) await LoadAsync();
    }
}
