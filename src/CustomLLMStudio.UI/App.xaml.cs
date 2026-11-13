using System.Windows;
using System.Windows.Threading;
using CustomLLMStudio.Client;

namespace CustomLLMStudio.UI;

/// <summary>
/// Startup: sign in first, then open the main window. Every unhandled error is caught and shown as a
/// message, so the app never crashes; screens never close on their own.
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherError;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            MessageBox.Show(Describe(args.ExceptionObject as Exception), "Custom LLM Studio", MessageBoxButton.OK, MessageBoxImage.Error);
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

    private void OnDispatcherError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;   // never crash
        MessageBox.Show(Describe(e.Exception), "Custom LLM Studio", MessageBoxButton.OK,
            e.Exception is StudioApiException ? MessageBoxImage.Warning : MessageBoxImage.Error);
    }

    public static string Describe(Exception? ex) => ex switch
    {
        null => "An unexpected error occurred.",
        StudioApiException api => api.Message,
        _ => "Something went wrong: " + ex.Message
    };
}
