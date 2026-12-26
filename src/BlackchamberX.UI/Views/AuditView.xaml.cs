using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BlackchamberX.UI.Views;

public sealed record AuditRow(long Seq, string Timestamp, string Category, string Action, string Outcome, string Detail, string HashPrefix);

public partial class AuditView : UserControl
{
    private readonly MainWindow _mainWindow;

    /// <summary>Creates the audit view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public AuditView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Loads the audit log.</summary>
    /// <remarks>How it works: Admins only; calls the API and fills the list. Purpose: Audit screen.</remarks>
    private async Task LoadAsync()
    {
        if (_mainWindow.Client.Account?.IsPrivileged != true)
        {
            TxtBannerTitle.Text = "🔒 AUDIT LOG: ADMINISTRATORS ONLY";
            TxtBannerDetail.Text = "Your account can't read the audit log. Ask an administrator.";
            return;
        }
        await _mainWindow.RunAsync(async () =>
        {
            ListAudit.ItemsSource = (await _mainWindow.Client.AuditAsync(500))
                .Select(e => new AuditRow(e.Sequence, e.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), e.Category, e.Action, e.Outcome, e.Detail ?? "", e.Hash + "…"))
                .ToList();
        });
        await VerifyAsync(quiet: true);
    }

    /// <summary>Verifies the audit hash chain.</summary>
    /// <remarks>How it works: Calls the API and shows the result. Purpose: Tamper check.</remarks>
    private async Task VerifyAsync(bool quiet)
    {
        await _mainWindow.RunAsync(async () =>
        {
            var r = await _mainWindow.Client.VerifyAuditAsync();
            TxtBannerTitle.Text = r.Intact ? "🔒 AUDIT CHAIN INTACT" : $"⚠ AUDIT CHAIN BROKEN AT EVENT {r.FirstBrokenSequence}";
            TxtBannerDetail.Text = $"{r.EventsChecked:N0} events checked. {r.Message}";
            BannerAudit.Background = new SolidColorBrush(r.Intact ? Color.FromRgb(6, 78, 59) : Color.FromRgb(127, 29, 29));
            BannerAudit.BorderBrush = new SolidColorBrush(r.Intact ? Color.FromRgb(5, 150, 105) : Color.FromRgb(239, 68, 68));
            if (!quiet)
                MessageBox.Show(Window.GetWindow(this), $"{r.EventsChecked:N0} events checked.\n{r.Message}", r.Intact ? "Audit chain intact" : "Audit chain broken",
                    MessageBoxButton.OK, r.Intact ? MessageBoxImage.Information : MessageBoxImage.Warning);
        });
    }

    /// <summary>Verifies the chain on request.</summary>
    /// <remarks>How it works: VerifyAsync(false). Purpose: Verify button.</remarks>
    private async void BtnVerify_Click(object sender, RoutedEventArgs e) => await VerifyAsync(quiet: false);

    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("audit"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("audit");
}
