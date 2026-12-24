using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>Shows the machine's event log: what happens (green/black), warnings (orange) and errors (red).</summary>
public sealed class LogWindow : Window
{
    private readonly DaiLog log;
    private readonly ListBox list = new() { FontFamily = new FontFamily("Consolas,Menlo,DejaVu Sans Mono,monospace"), FontSize = 12 };
    private readonly CheckBox detailBox = new() { Content = DaiText.Tr("Details (elke sector/stap)"), Margin = new Thickness(8, 2), Focusable = false };
    private readonly CheckBox scrollBox = new() { Content = DaiText.Tr("Automatisch scrollen"), IsChecked = true, Margin = new Thickness(8, 2), Focusable = false };
    private readonly TextBlock summary = new() { Margin = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center };
    private TextBlock? lastBlock;
    private bool lastShown;
    private const int MaxRows = 2000;

    public LogWindow(DaiLog log)
    {
        this.log = log;
        Title = DaiText.Tr("DAI Emulator - Log");
        Width = 760; Height = 420; MinWidth = 360; MinHeight = 200;
        var root = new DockPanel(); Content = root;
        var bar = new WrapPanel { Margin = new Thickness(4) };
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        var clear = new Button { Content = DaiText.Tr("Wissen"), Margin = new Thickness(4), Focusable = false };
        clear.Click += (_, _) => { log.Clear(); Rebuild(); };
        var copy = new Button { Content = DaiText.Tr("Kopieer alles"), Margin = new Thickness(4), Focusable = false };
        copy.Click += async (_, _) =>
        {
            var text = string.Join(Environment.NewLine, log.Entries.Where(Visible).Select(Format));
            if (Clipboard is { } cb) await cb.SetTextAsync(text);
        };
        detailBox.IsCheckedChanged += (_, _) => Rebuild();
        bar.Children.Add(clear); bar.Children.Add(copy); bar.Children.Add(detailBox); bar.Children.Add(scrollBox); bar.Children.Add(summary);
        root.Children.Add(list);

        log.Added += OnAdded;
        void OnLanguage()
        {
            Title = DaiText.Tr("DAI Emulator - Log");
            clear.Content = DaiText.Tr("Wissen"); copy.Content = DaiText.Tr("Kopieer alles");
            detailBox.Content = DaiText.Tr("Details (elke sector/stap)"); scrollBox.Content = DaiText.Tr("Automatisch scrollen");
            Rebuild();
        }
        DaiText.LanguageChanged += OnLanguage;
        Closed += (_, _) => { log.Added -= OnAdded; DaiText.LanguageChanged -= OnLanguage; };
        Rebuild();
    }

    private bool Visible(DaiLogEntry e) => e.Level != DaiLogLevel.Detail || detailBox.IsChecked == true;

    private static string Format(DaiLogEntry e) =>
        $"{e.Time:HH:mm:ss.fff}  {e.Level switch { DaiLogLevel.Error => DaiText.Tr("FOUT "), DaiLogLevel.Warning => DaiText.Tr("LET OP"), DaiLogLevel.Info => "      ", _ => "      " }}  [{DaiText.Tr(e.Source)}] {DaiText.Tr(e.Message)}"
        + (e.Repeat > 1 ? $"  (x{e.Repeat})" : "");

    private static IBrush Brush(DaiLogLevel level) => level switch
    {
        DaiLogLevel.Error => Brushes.Red,
        DaiLogLevel.Warning => Brushes.DarkOrange,
        DaiLogLevel.Detail => Brushes.Gray,
        _ => Brushes.ForestGreen,
    };

    private TextBlock MakeBlock(DaiLogEntry e) => new() { Text = Format(e), Foreground = Brush(e.Level) };

    private void OnAdded(DaiLogEntry e, bool update)
    {
        if (update)
        {
            if (lastShown && lastBlock is not null) lastBlock.Text = Format(e);
        }
        else
        {
            lastShown = Visible(e);
            if (lastShown)
            {
                lastBlock = MakeBlock(e);
                list.Items.Add(lastBlock);
                if (list.Items.Count > MaxRows) list.Items.RemoveAt(0);
                if (scrollBox.IsChecked == true) list.ScrollIntoView(lastBlock);
            }
            else lastBlock = null;
        }
        UpdateSummary();
    }

    private void Rebuild()
    {
        list.Items.Clear();
        lastBlock = null; lastShown = false;
        foreach (var e in log.Entries.Where(Visible).TakeLast(MaxRows))
        {
            lastBlock = MakeBlock(e); list.Items.Add(lastBlock);
        }
        lastShown = lastBlock is not null && log.Entries.Count > 0 && Visible(log.Entries[^1]);
        if (scrollBox.IsChecked == true && lastBlock is not null) list.ScrollIntoView(lastBlock);
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        summary.Text = log.ErrorCount == 0 && log.WarningCount == 0
            ? DaiText.Tr("Alles in orde.")
            : DaiText.Tr($"{log.ErrorCount} fout(en), {log.WarningCount} waarschuwing(en)");
        summary.Foreground = log.ErrorCount > 0 ? Brushes.Red : log.WarningCount > 0 ? Brushes.DarkOrange : Brushes.ForestGreen;
    }
}
