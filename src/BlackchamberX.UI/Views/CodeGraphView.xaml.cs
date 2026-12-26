using System.Windows;
using System.Windows.Controls;

namespace BlackchamberX.UI.Views;

public sealed record SymbolRow(string Name, string Kind, string FilePath, int Line, string Clearance);

public partial class CodeGraphView : UserControl
{
    private readonly MainWindow _mainWindow;

    /// <summary>Creates the code graph view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public CodeGraphView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
    }

    /// <summary>Searches code symbols.</summary>
    /// <remarks>How it works: Calls the API and fills the list. Purpose: Code graph.</remarks>
    private async void BtnSearch_Click(object sender, RoutedEventArgs e)
    {
        var q = TxtSymbolQuery.Text.Trim();
        if (q.Length == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Type a class, method or function name to search for.", "Code graph", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await _mainWindow.RunAsync(async () =>
        {
            var rows = (await _mainWindow.Client.CodeSymbolsAsync(q))
                .Select(s => new SymbolRow(s.Name, s.Kind, $"{s.WorkspaceName}/{s.RelativePath}", s.StartLine, s.Classification))
                .ToList();
            ListSymbols.ItemsSource = rows;
            if (rows.Count == 0)
                MessageBox.Show(Window.GetWindow(this), $"No indexed symbols match '{q}' at your clearance.", "Code graph", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    /// <summary>Opens this page's tutorial.</summary>
    /// <remarks>How it works: ShowTutorial("code"). Purpose: Help.</remarks>
    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("code");
}
