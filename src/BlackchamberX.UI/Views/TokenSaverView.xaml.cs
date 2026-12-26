using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BlackchamberX.Client;

namespace BlackchamberX.UI.Views;

/// <summary>Token saver (query-aware compression) and readable search with highlights.</summary>
public partial class TokenSaverView : UserControl
{
    private readonly MainWindow _w;

    /// <summary>Creates the token saver view.</summary>
    /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
    public TokenSaverView(MainWindow w)
    {
        InitializeComponent();
        _w = w;
    }

    /// <summary>Compresses the context for the question.</summary>
    /// <remarks>How it works: Calls the API and shows the text and savings. Purpose: Token saver.</remarks>
    private async void BtnCompress_Click(object sender, RoutedEventArgs e)
    {
        var budget = int.TryParse(TxtBudget.Text, out var b) ? b : 256;
        await _w.RunAsync(async () =>
        {
            var r = await _w.Client.CompressAsync(TxtQuery.Text, TxtContext.Text, budget);
            TxtOut.Text = r.Text;
            TxtStats.Text = $"{r.TokensBefore} → {r.TokensAfter} tokens (saved {r.PercentSaved}%){(r.Native ? " · C++" : "")}";
        });
    }

    /// <summary>Searches the context with highlights.</summary>
    /// <remarks>How it works: Splits paragraphs into documents, calls the API and shows the hits. Purpose: Readable search.</remarks>
    private async void BtnSearch_Click(object sender, RoutedEventArgs e)
    {
        var docs = TxtContext.Text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select((t, i) => new SearchDoc((i + 1).ToString(), t.Split('\n')[0] is var first && first.Length > 60 ? first[..60] : t.Split('\n')[0], t)).ToList();
        await _w.RunAsync(async () =>
        {
            var hits = await _w.Client.SearchAsync(TxtQuery.Text, docs);
            ListHits.ItemsSource = hits.Select(Render).ToList();
            TxtStats.Text = $"{hits.Count} result(s)";
        });
    }

    /// <summary>Shows the snippet with &lt;mark&gt; words highlighted (the HTML is server-encoded; only mark tags are used).</summary>
    private static UIElement Render(SearchHit h)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6), Foreground = Brushes.WhiteSmoke };
        tb.Inlines.Add(new Bold(new Run($"#{h.Id} {h.Title}  ")));
        var html = System.Net.WebUtility.HtmlDecode(h.SnippetHtml.Replace("<mark>", "\u0002").Replace("</mark>", "\u0003"));
        foreach (var part in html.Split('\u0002'))
        {
            var end = part.IndexOf('\u0003');
            if (end < 0) { tb.Inlines.Add(new Run(part)); continue; }
            tb.Inlines.Add(new Run(part[..end]) { Background = new SolidColorBrush(Color.FromRgb(0xE0, 0xB0, 0x7A)), Foreground = Brushes.Black });
            tb.Inlines.Add(new Run(part[(end + 1)..]));
        }
        return tb;
    }
}
