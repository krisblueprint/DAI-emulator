using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>The paper of the virtual printer: shows what the DAI printed, with buttons to clear it, save it as text or print it.</summary>
public sealed class PaperWindow : Window
{
    private const int MaxShown = 100_000;
    private readonly DaiPrinter printer;
    private readonly TextBox box = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Consolas,Menlo,DejaVu Sans Mono,monospace"), FontSize = 13,
        Background = Brushes.White, Foreground = Brushes.Black, Margin = new Thickness(4),
    };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private long shownVersion = -1;
    private readonly CheckBox connectedBox;

    /// <summary>Keeps the checkbox in step when the printer is connected or disconnected from the menu.</summary>
    public void SetConnected(bool value) => connectedBox.IsChecked = value;

    public PaperWindow(DaiPrinter printer, Action<bool> setConnected, Func<Task> save, Func<Task> print)
    {
        this.printer = printer;
        Title = DaiText.Tr("DAI Emulator - Papier");
        Width = 700; Height = 480; MinWidth = 320; MinHeight = 200;
        var root = new DockPanel(); Content = root;
        var bar = new WrapPanel { Margin = new Thickness(4) };
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

        connectedBox = new CheckBox { Content = DaiText.Tr("Printer aangesloten"), IsChecked = printer.Connected, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        connectedBox.Click += (_, _) => setConnected(connectedBox.IsChecked == true);
        bar.Children.Add(connectedBox);
        var clear = new Button { Content = DaiText.Tr("Wissen"), Margin = new Thickness(4), Focusable = false };
        clear.Click += (_, _) => printer.Clear();
        var saveButton = new Button { Content = DaiText.Tr("Opslaan als tekst..."), Margin = new Thickness(4), Focusable = false };
        saveButton.Click += async (_, _) => await save();
        var printButton = new Button { Content = DaiText.Tr("Afdrukken..."), Margin = new Thickness(4), Focusable = false };
        printButton.Click += async (_, _) => await print();
        bar.Children.Add(clear); bar.Children.Add(saveButton); bar.Children.Add(printButton);
        ScrollViewer.SetHorizontalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        root.Children.Add(box);

        void OnLanguage()
        {
            Title = DaiText.Tr("DAI Emulator - Papier");
            connectedBox.Content = DaiText.Tr("Printer aangesloten");
            clear.Content = DaiText.Tr("Wissen"); saveButton.Content = DaiText.Tr("Opslaan als tekst..."); printButton.Content = DaiText.Tr("Afdrukken...");
        }
        DaiText.LanguageChanged += OnLanguage;
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Closed += (_, _) => { timer.Stop(); DaiText.LanguageChanged -= OnLanguage; };
        Refresh();
    }

    /// <summary>Redraws the paper when it changed (the emulator can print many characters per frame, so not on every character).</summary>
    private void Refresh()
    {
        if (printer.Version == shownVersion) return;
        shownVersion = printer.Version;
        string text = printer.Text;
        if (text.Length > MaxShown) text = text[^MaxShown..];
        box.Text = text.Replace("\f", "\n" + new string('\u2500', 40) + "\n");
        box.CaretIndex = box.Text.Length;
    }
}
