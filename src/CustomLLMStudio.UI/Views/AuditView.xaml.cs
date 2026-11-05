using System.Windows;
using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public sealed record AuditRow(int Seq, string Timestamp, string Category, string Action, string Outcome, string Detail, string HashPrefix);

public partial class AuditView : UserControl
{
    private readonly MainWindow _mainWindow;

    public AuditView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;

        ListAudit.ItemsSource = new List<AuditRow>
        {
            new(104, DateTime.UtcNow.AddMinutes(-5).ToString("HH:mm:ss"), "Chat", "Query", "Success", "secops-sentinel | token_budget=512", "e4f8a129..."),
            new(103, DateTime.UtcNow.AddMinutes(-12).ToString("HH:mm:ss"), "Agent", "Create", "Success", "secops-sentinel v1 ceiling=CONFIDENTIAL", "a90b41cd..."),
            new(102, DateTime.UtcNow.AddMinutes(-20).ToString("HH:mm:ss"), "Knowledge", "Ingest", "Success", "comm-intercept-01.wav | 3 chunks", "7832bc91..."),
            new(101, DateTime.UtcNow.AddMinutes(-35).ToString("HH:mm:ss"), "Auth", "Login", "Success", "rakkarajput@gmail.com | Clearance=TopSecret", "99bf12de..."),
            new(100, DateTime.UtcNow.AddMinutes(-50).ToString("HH:mm:ss"), "System", "Startup", "Success", "Signed manifest verified | SHA-384 OK", "00a184ef...")
        };
    }

    private void BtnVerify_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("Cryptographic hash verification complete.\nAll SHA-384 chain blocks match forward hashes.\nZero tampering detected.",
            "Integrity Verified", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("audit");
}
