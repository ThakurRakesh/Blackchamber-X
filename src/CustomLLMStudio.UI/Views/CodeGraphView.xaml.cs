using System.Windows;
using System.Windows.Controls;

namespace CustomLLMStudio.UI.Views;

public sealed record SymbolRow(string Name, string Kind, string FilePath, int Line, string Clearance);

public partial class CodeGraphView : UserControl
{
    private readonly MainWindow _mainWindow;

    public CodeGraphView(MainWindow mainWindow)
    {
        InitializeComponent();
        _mainWindow = mainWindow;
    }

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

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("code");
}
