using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using CustomLLMStudio.Client;

namespace CustomLLMStudio.UI;

/// <summary>
/// Sign-in screen. Remembers the server address and email (never the password) in
/// %AppData%\CustomLLMStudio\desktop.json. The session token stays in memory only.
/// </summary>
public partial class LoginWindow : Window
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CustomLLMStudio", "desktop.json");

    public StudioClient? Client { get; private set; }

    private sealed record Settings(string Server, string Email);

    public LoginWindow()
    {
        InitializeComponent();
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) is { } s)
            {
                TxtServer.Text = s.Server;
                TxtEmail.Text = s.Email;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { /* first run or unreadable: keep defaults */ }
        Loaded += (_, _) => (string.IsNullOrWhiteSpace(TxtEmail.Text) ? (UIElement)TxtEmail : TxtPassword).Focus();
    }

    private void TxtPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnSignIn_Click(sender, e);
    }

    private async void BtnSignIn_Click(object sender, RoutedEventArgs e)
    {
        TxtError.Visibility = Visibility.Collapsed;
        if (!Uri.TryCreate(TxtServer.Text.Trim(), UriKind.Absolute, out var server) || server.Scheme is not ("http" or "https"))
        {
            ShowError("Enter the server address, for example http://127.0.0.1:11435");
            return;
        }
        if (string.IsNullOrWhiteSpace(TxtEmail.Text) || TxtPassword.Password.Length == 0)
        {
            ShowError("Enter your email and password.");
            return;
        }

        BtnSignIn.IsEnabled = false;
        TxtSignIn.Text = "Signing in…";
        var client = new StudioClient(server);
        try
        {
            await client.SignInAsync(TxtEmail.Text.Trim(), TxtPassword.Password);
            SaveSettings(server.ToString().TrimEnd('/'), TxtEmail.Text.Trim());
            Client = client;
            DialogResult = true;
        }
        catch (StudioApiException ex)
        {
            client.Dispose();
            ShowError(ex.Message);
        }
        finally
        {
            TxtPassword.Clear();
            BtnSignIn.IsEnabled = true;
            TxtSignIn.Text = "Sign in";
        }
    }

    private void BtnExit_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }

    private static void SaveSettings(string server, string email)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings(server, email)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* remembering is best-effort */ }
    }
}
