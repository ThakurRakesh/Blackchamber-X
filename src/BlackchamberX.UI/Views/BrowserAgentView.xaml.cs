using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace BlackchamberX.UI.Views;

/// <summary>Magnitude-style browser agent: plain-English web tests.</summary>
public partial class BrowserAgentView : UserControl
{
    private readonly MainWindow _w;

    /// <summary>Creates the browser agent view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public BrowserAgentView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
        TxtSuite.Text = "# Studio smoke test\nnav: http://localhost:5000/\ncheck: title contains Blackchamber\ncheck: page shows Sign in\nextract: page title";
        Loaded += async (_, _) => await _w.RunAsync(async () =>
        {
            var models = new List<string> { "(rules only)" };
            models.AddRange((await _w.Client.LocalModelsAsync()).Select(m => m.Name));
            CmbModel.ItemsSource = models;
            CmbModel.SelectedIndex = 0;
        });
    }

    /// <summary>Runs the browser test suite.</summary>
    /// <remarks>How it works: Calls the API, fills the step table, shows the summary and the final screenshot. Purpose: Browser agent screen.</remarks>
    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        var model = CmbModel.SelectedItem as string;
        TxtSummary.Text = "Running in a headless browser…";
        ListSteps.ItemsSource = null;
        ImgShot.Source = null;
        await _w.RunAsync(async () =>
        {
            var run = await _w.Client.BrowserRunAsync(TxtSuite.Text, model is null or "(rules only)" ? null : model);
            ListSteps.ItemsSource = run.Steps;
            TxtSummary.Text = $"{(run.Passed ? "PASSED" : "FAILED")} in {run.Ms:0} ms · model tokens used {run.TokensUsed} · about {run.TokensSavedEstimate} saved vs screenshot agents";
            if (!string.IsNullOrEmpty(run.ScreenshotPngBase64))
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(Convert.FromBase64String(run.ScreenshotPngBase64));
                img.EndInit();
                ImgShot.Source = img;
            }
        });
    }
}
