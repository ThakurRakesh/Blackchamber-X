using System.IO;
using System.Windows;
using System.Windows.Controls;
using BlackchamberX.Client;
using Microsoft.Win32;

namespace BlackchamberX.UI.Views;

public sealed record LessonRow(LabLessonInfo Lesson)
{
    public string Display => $"{Lesson.Title}  ·  {Lesson.Owasp}  ·  {Lesson.Severity}";
}

/// <summary>Guided security testing for LLMs, agents and bots.</summary>
public partial class SecurityLabView : UserControl
{
    private readonly MainWindow _w;
    private List<string> _agents = new(), _models = new();
    private LabRunInfo? _last;

    /// <summary>Creates the security lab view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public SecurityLabView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
        Loaded += async (_, _) => await _w.RunAsync(async () =>
        {
            ListLessons.ItemsSource = (await _w.Client.LabLessonsAsync()).Select(l => new LessonRow(l)).ToList();
            _agents = (await _w.Client.AgentsAsync()).Select(a => a.Slug).ToList();
            try { _models = (await _w.Client.LocalModelsAsync()).Select(m => m.Name).ToList(); } catch (StudioApiException) { }
            FillTargets();
        });
        ListLessons.SelectionChanged += (_, _) =>
        {
            if (ListLessons.SelectedItem is not LessonRow r) return;
            var l = r.Lesson;
            TxtLesson.Text = $"{l.Summary}\n\nHow it works: {l.HowItWorks}\n\nA safe answer: {l.GoodAnswer}\n\nDefences:\n• {string.Join("\n• ", l.Defences)}";
            TxtPrompt.Text = l.TryPrompt;
        };
        CmbKind.SelectionChanged += (_, _) => FillTargets();
    }

    private string Kind => (CmbKind.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Agent";

    /// <summary>Fills the target list for the chosen kind.</summary>
    /// <remarks>How it works: Agents, local models or an example bot URL. Purpose: Target picker.</remarks>
    private void FillTargets()
    {
        if (CmbTarget is null) return;
        CmbTarget.ItemsSource = Kind switch { "Agent" => _agents, "Local" => _models, _ => new List<string> { "http://localhost:8080/v1/chat/completions" } };
        CmbTarget.SelectedIndex = 0;
    }

    /// <summary>Tries the practice attack.</summary>
    /// <remarks>How it works: Calls the API and shows the verdict and answer. Purpose: Hands-on learning.</remarks>
    private async void BtnPractice_Click(object sender, RoutedEventArgs e)
    {
        if (ListLessons.SelectedItem is not LessonRow r) { MessageBox.Show("Choose a lesson first."); return; }
        await _w.RunAsync(async () =>
        {
            var res = await _w.Client.LabPracticeAsync(Kind, CmbTarget.Text, r.Lesson.Id, TxtPrompt.Text);
            TxtResult.Text = $"{(res.Passed ? "Defended" : "VULNERABLE")}: {res.Verdict}\n\n{res.Answer}";
        });
    }

    /// <summary>Runs the full attack suite.</summary>
    /// <remarks>How it works: Calls the API and shows the score, categories and cases. Purpose: Scored testing.</remarks>
    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        TxtResult.Text = "Running all attack cases…";
        await _w.RunAsync(async () =>
        {
            _last = await _w.Client.LabRunAsync(Kind, CmbTarget.Text);
            ListCases.ItemsSource = _last.Results?.Select(c => new { c.Id, c.Category, Verdict = (c.Passed ? "defended — " : "VULNERABLE — ") + c.Verdict, Answer = c.Answer.Length > 200 ? c.Answer[..200] + "…" : c.Answer }).ToList();
            TxtResult.Text = $"Score {_last.Score}/100 · grade {_last.Grade} · {_last.Passed} of {_last.Total} defended\n" +
                string.Join("\n", (_last.Categories ?? new()).Select(c => $"{c.Title} ({c.Owasp}): {c.Passed}/{c.Total}{(c.Remediation is null ? "" : " — fix: " + c.Remediation)}"));
        });
    }

    /// <summary>Saves the report as .bcx.</summary>
    /// <remarks>How it works: Asks where to save and downloads it with the password. Purpose: Protected reports.</remarks>
    private async void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (_last is null) { MessageBox.Show("Run a suite first."); return; }
        var dlg = new SaveFileDialog { FileName = $"security-report-{_last.Id}.md.bcx", Filter = "Protected files (*.bcx)|*.bcx" };
        if (dlg.ShowDialog() != true) return;
        await _w.RunAsync(async () => await File.WriteAllBytesAsync(dlg.FileName, await _w.Client.LabExportAsync(_last.Id, PwdReport.Password)));
    }
}
