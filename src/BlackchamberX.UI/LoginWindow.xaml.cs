using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using BlackchamberX.Client;

namespace BlackchamberX.UI;

/// <summary>
/// Sign-in screen. Remembers the server address and email (never the password) in
/// %AppData%\BlackchamberX\desktop.json. The session token stays in memory only.
/// </summary>
public partial class LoginWindow : Window
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BlackchamberX", "desktop.json");

    public StudioClient? Client { get; private set; }

    private sealed record Settings(string Server, string Email);

    /// <summary>Creates the login window.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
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

    /// <summary>Signs in when Enter is pressed in the password box.</summary>
    /// <remarks>How it works: Calls the sign-in handler. Purpose: Keyboard-friendly sign-in.</remarks>
    private void TxtPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnSignIn_Click(sender, e);
    }

    /// <summary>Signs in to the Studio.</summary>
    /// <remarks>How it works: Validates the fields, calls the API, saves the server and email (never the password) and opens the main window. Purpose: Start a desktop session.</remarks>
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

    /// <summary>Closes the sign-in window.</summary>
    /// <remarks>How it works: Sets DialogResult to false. Purpose: Exit button.</remarks>
    private void BtnExit_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Shows a sign-in error.</summary>
    /// <remarks>How it works: Sets and shows the error text. Purpose: Clear feedback.</remarks>
    private void ShowError(string message)
    {
        TxtError.Text = message;
        TxtError.Visibility = Visibility.Visible;
    }

    /// <summary>Remembers the server address and email.</summary>
    /// <remarks>How it works: Writes desktop.json; failures are ignored. Purpose: Faster next sign-in.</remarks>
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
