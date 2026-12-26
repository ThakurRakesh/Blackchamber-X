using System.IO;
using System.Windows;
using System.Windows.Controls;
using BlackchamberX.Client;
using Microsoft.Win32;

namespace BlackchamberX.UI.Views;

/// <summary>Password-protected files (.bcx) and the encryption settings.</summary>
public partial class EncryptionView : UserControl
{
    private readonly MainWindow _w;

    /// <summary>Creates the encryption view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public EncryptionView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
        Loaded += async (_, _) =>
        {
            if (_w.Client.Account?.IsPrivileged != true) { TxtKey.Text = "Settings are for administrators."; return; }
            await _w.RunAsync(async () =>
            {
                var o = await _w.Client.CryptoSettingsAsync();
                TxtKey.Text = $"Master key: {o.KeyProtection} · " + string.Join(" · ", o.AtRest);
                CmbAlg.SelectedIndex = o.Settings.FileAlgorithm == "Aes256CbcHmacSha512" ? 1 : 0;
                CmbKdf.SelectedIndex = o.Settings.Kdf == "Pbkdf2Sha256" ? 0 : 1;
                TxtIter.Text = o.Settings.KdfIterations.ToString();
                TxtMin.Text = o.Settings.MinFilePasswordLength.ToString();
                ChkShare.IsChecked = o.Settings.ShareLinksRequirePassword;
            });
        };
    }

    /// <summary>Protects a chosen file.</summary>
    /// <remarks>How it works: Asks for the file and where to save, uploads with the password and saves the .bcx. Purpose: Password-protect files.</remarks>
    private async void BtnProtect_Click(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog();
        if (open.ShowDialog() != true) return;
        var save = new SaveFileDialog { FileName = Path.GetFileName(open.FileName) + ".bcx", Filter = "Protected files (*.bcx)|*.bcx" };
        if (save.ShowDialog() != true) return;
        if (await _w.RunAsync(async () => await File.WriteAllBytesAsync(save.FileName, await _w.Client.ProtectFileAsync(open.FileName, PwdFile.Password))))
            TxtFileResult.Text = "Saved " + save.FileName;
    }

    /// <summary>Opens a .bcx file.</summary>
    /// <remarks>How it works: Asks for the file and where to save, uploads with the password and saves the original. Purpose: Read protected files.</remarks>
    private async void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog { Filter = "Protected files (*.bcx)|*.bcx" };
        if (open.ShowDialog() != true) return;
        var save = new SaveFileDialog { FileName = Path.GetFileNameWithoutExtension(open.FileName) };
        if (save.ShowDialog() != true) return;
        if (await _w.RunAsync(async () => await File.WriteAllBytesAsync(save.FileName, await _w.Client.UnprotectFileAsync(open.FileName, PwdFile.Password))))
            TxtFileResult.Text = "Saved " + save.FileName;
    }

    /// <summary>Saves encryption settings.</summary>
    /// <remarks>How it works: Validates the numbers and calls the API. Purpose: Admins tune file protection.</remarks>
    private async void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TxtIter.Text, out var iter) || !int.TryParse(TxtMin.Text, out var min)) { MessageBox.Show("Iterations and minimum length must be numbers."); return; }
        var s = new CryptoSettingsInfo(CmbAlg.SelectedIndex == 1 ? "Aes256CbcHmacSha512" : "Aes256Gcm", CmbKdf.SelectedIndex == 0 ? "Pbkdf2Sha256" : "Pbkdf2Sha512", iter, min, ChkShare.IsChecked == true);
        if (await _w.RunAsync(() => _w.Client.SaveCryptoSettingsAsync(s))) MessageBox.Show("Settings saved.");
    }

    /// <summary>Exports the audit log as .bcx.</summary>
    /// <remarks>How it works: Asks where to save and calls the API. Purpose: Protected audit exports.</remarks>
    private async void BtnAudit_Click(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog { FileName = $"audit-{DateTime.Now:yyyyMMdd}.json.bcx", Filter = "Protected files (*.bcx)|*.bcx" };
        if (save.ShowDialog() != true) return;
        await _w.RunAsync(async () => await File.WriteAllBytesAsync(save.FileName, await _w.Client.ExportAuditAsync(PwdFile.Password)));
    }
}
