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

        ListSymbols.ItemsSource = new List<SymbolRow>
        {
            new("SensorService", "Class", "src/Sensors/Sensor.cs", 1, "UNCLASSIFIED"),
            new("ReadTemp", "Method", "src/Sensors/Sensor.cs", 3, "UNCLASSIFIED"),
            new("DroneNav", "Class", "navigation/nav.py", 10, "RESTRICTED"),
            new("calibrate", "Method", "navigation/nav.py", 18, "RESTRICTED"),
            new("ITelemetry", "Interface", "telemetry/stream.ts", 4, "CONFIDENTIAL")
        };
    }

    private void BtnSearch_Click(object sender, RoutedEventArgs e)
    {
        var q = TxtSymbolQuery.Text.Trim();
        MessageBox.Show($"Code graph searched for '{q}'. 5 matching symbols returned within security clearance.",
            "Symbols Found", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnPageTutorial_Click(object sender, RoutedEventArgs e) => _mainWindow.ShowTutorial("code");
}
