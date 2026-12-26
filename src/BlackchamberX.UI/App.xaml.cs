using System.Windows;
using System.Windows.Threading;
using BlackchamberX.Client;

namespace BlackchamberX.UI;

/// <summary>
/// Startup: sign in first, then open the main window. Every unhandled error is caught and shown as a
/// message, so the app never crashes; screens never close on their own.
/// </summary>
public partial class App : System.Windows.Application
{
    /// <summary>Starts the desktop app.</summary>
    /// <remarks>How it works: Hooks global error handlers, then shows the copyright and sign-in windows. Purpose: The app opens without crashing.</remarks>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherError;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            MessageBox.Show(Describe(args.ExceptionObject as Exception), "Blackchamber-X", MessageBoxButton.OK, MessageBoxImage.Error);
        ShowSignIn();
    }

    /// <summary>Shows the sign-in window; on success opens the main window, otherwise exits.</summary>
    public void ShowSignIn()
    {
        var login = new LoginWindow();
        if (login.ShowDialog() == true && login.Client is { IsSignedIn: true } client)
        {
            var main = new MainWindow(client);
            MainWindow = main;
            main.Show();
        }
        else
        {
            Shutdown();
        }
    }

    /// <summary>Handles any unhandled UI error.</summary>
    /// <remarks>How it works: Marks it handled and shows a friendly message. Purpose: The app never crashes.</remarks>
    private void OnDispatcherError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;   // never crash
        MessageBox.Show(Describe(e.Exception), "Blackchamber-X", MessageBoxButton.OK,
            e.Exception is StudioApiException ? MessageBoxImage.Warning : MessageBoxImage.Error);
    }

    /// <summary>Turns an exception into a short message for people.</summary>
    /// <remarks>How it works: Maps API, network and other errors to plain text. Purpose: Readable error dialogs.</remarks>
    public static string Describe(Exception? ex) => ex switch
    {
        null => "An unexpected error occurred.",
        StudioApiException api => api.Message,
        _ => "Something went wrong: " + ex.Message
    };
}
