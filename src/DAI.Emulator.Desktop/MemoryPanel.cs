using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>A small modal window that asks for one line of text.</summary>
public sealed class InputBox : Window
{
    private readonly TextBox box;
    public InputBox(string title, string prompt, string initial)
    {
        Title = title; Width = 460; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        box = new TextBox { Text = initial, Margin = new Thickness(8, 4), FontFamily = DebugStyle.Family };
        var ok = new Button { Content = DaiText.Tr("OK"), Margin = new Thickness(4), MinWidth = 70, IsDefault = true };
        var cancel = new Button { Content = DaiText.Tr("Annuleren"), Margin = new Thickness(4), MinWidth = 70, IsCancel = true };
        ok.Click += (_, _) => Close(box.Text ?? "");
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(8, 8, 8, 0), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box); panel.Children.Add(buttons);
        Content = panel;
        Opened += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    /// <summary>Shows the box and returns the text, or null when cancelled.</summary>
    public static async Task<string?> AskAsync(Window owner, string title, string prompt, string initial = "")
    {
        var dialog = new InputBox(DaiText.Tr(title), DaiText.Tr(prompt), initial);
        return await dialog.ShowDialog<string?>(owner);
    }
}

/// <summary>A memory dump with a choice of memory area, a "go to" box and a width choice; used in the debugger window and in separate memory windows.</summary>
public sealed class MemoryPanel : DockPanel
{
    private readonly DaiDebugger dbg;
    public MemoryView View { get; } = new();
    private readonly TextBox gotoBox = new() { Width = 130, Margin = new Thickness(4, 2), FontFamily = DebugStyle.Family, Watermark = "adres / label" };
    private readonly ComboBox regionBox = new() { Margin = new Thickness(4, 2), MinWidth = 190 };
    private readonly ComboBox widthBox = new() { Margin = new Thickness(4, 2), MinWidth = 70 };
    private readonly TextBlock info = new() { Margin = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center, FontFamily = DebugStyle.Family };
    /// <summary>Raised for "Disassembleer hier" in the context menu.</summary>
    public event Action<ushort>? DisassembleRequested;
    public event Action? NewWindowRequested;
    private static readonly MemoryRegion[] Regions = { MemoryRegion.Cpu, MemoryRegion.Ram, MemoryRegion.FixedRom, MemoryRegion.RomBank0, MemoryRegion.RomBank1, MemoryRegion.RomBank2, MemoryRegion.RomBank3, MemoryRegion.StackRam };

    public MemoryPanel(DaiDebugger debugger, bool withNewWindowButton)
    {
        dbg = debugger;
        var bar = new WrapPanel { Margin = new Thickness(2) };
        DockPanel.SetDock(bar, Dock.Top); Children.Add(bar);
        foreach (var r in Regions) regionBox.Items.Add(DaiText.Tr(DaiDebugger.RegionName(r)));
        regionBox.SelectedIndex = 0;
        regionBox.SelectionChanged += (_, _) => { if (regionBox.SelectedIndex >= 0) { View.SetRegion(Regions[regionBox.SelectedIndex]); UpdateInfo(); } };
        foreach (var w in new[] { 8, 16, 32 }) widthBox.Items.Add(w + " " + DaiText.Tr("bytes"));
        widthBox.SelectedIndex = 1;
        widthBox.SelectionChanged += (_, _) => { View.BytesPerRow = new[] { 8, 16, 32 }[Math.Max(0, widthBox.SelectedIndex)]; View.GoToOffset(View.CursorOffset); };
        gotoBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            try { View.GoToAddress((ushort)dbg.Evaluate(gotoBox.Text ?? "0")); info.Text = ""; UpdateInfo(); }
            catch (DebugExpressionException ex) { info.Text = ex.Message; }
            e.Handled = true;
        };
        bar.Children.Add(new TextBlock { Text = DaiText.Tr("Gebied:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
        bar.Children.Add(regionBox);
        bar.Children.Add(new TextBlock { Text = DaiText.Tr("Ga naar:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
        bar.Children.Add(gotoBox);
        bar.Children.Add(widthBox);
        if (withNewWindowButton)
        {
            var nw = new Button { Content = DaiText.Tr("Nieuw venster"), Margin = new Thickness(4, 2), Focusable = false };
            nw.Click += (_, _) => NewWindowRequested?.Invoke();
            bar.Children.Add(nw);
        }
        bar.Children.Add(info);
        Children.Add(View);
        View.Attach(dbg);
        View.ViewChanged += UpdateInfo;
        View.ContextMenu = BuildMenu();
        View.KeyPressedOnView += e =>
        {
            if (e.Key == Key.G && (e.KeyModifiers & KeyModifiers.Control) != 0) { gotoBox.Focus(); e.Handled = true; }
        };
        UpdateInfo();
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action a) { var i = new MenuItem { Header = DaiText.Tr(header) }; i.Click += (_, _) => a(); menu.Items.Add(i); return i; }
        Item("Watchpoint op dit adres (schrijven)", () => { dbg.AddWatchpoint((ushort)View.CursorAddress, 1, WatchKind.Write); });
        Item("Watchpoint op dit adres (lezen en schrijven)", () => { dbg.AddWatchpoint((ushort)View.CursorAddress, 1, WatchKind.ReadWrite); });
        Item("Disassembleer hier", () => DisassembleRequested?.Invoke((ushort)View.CursorAddress));
        Item("Kijk-uitdrukking toevoegen: [adres]", () => { try { dbg.AddWatchExpression("[" + View.CursorAddress.ToString("X4") + "]"); } catch (DebugExpressionException) { } });
        Item("Kopieer bytes (16)", async () => { if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(View.CursorBytesText(16)); });
        return menu;
    }

    private void UpdateInfo()
    {
        int a = View.CursorAddress; byte? v = dbg.PeekRegion(View.Region, View.CursorOffset);
        string name = dbg.Symbols.Describe((ushort)a) is { } d ? "  <" + d + ">" : "";
        info.Text = $"{a:X4}" + (v is { } b ? $" = {b:X2} ({b})" : " = --") + name;
    }

    /// <summary>Redraws (the machine may have changed the memory).</summary>
    public void RefreshView() { View.InvalidateVisual(); UpdateInfo(); }
}

/// <summary>An extra window with a memory dump; any number can be open next to the debugger.</summary>
public sealed class MemoryWindow : Window
{
    private readonly DaiDebugger dbg;
    private readonly MemoryPanel panel;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Action resumedHandler;
    private readonly Action<StopInfo> stoppedHandler;

    public MemoryWindow(DaiDebugger debugger, ushort address, Action<ushort> disassemble)
    {
        dbg = debugger;
        Title = DaiText.Tr("DAI Emulator - Geheugen"); Width = 760; Height = 420; MinWidth = 420; MinHeight = 160;
        panel = new MemoryPanel(debugger, false);
        panel.DisassembleRequested += disassemble;
        Content = panel;
        panel.View.GoToAddress(address);
        resumedHandler = () => Dispatcher.UIThread.Post(() => panel.View.TakeSnapshot());
        stoppedHandler = _ => Dispatcher.UIThread.Post(() => panel.RefreshView());
        dbg.Resumed += resumedHandler; dbg.Stopped += stoppedHandler;
        timer.Tick += (_, _) => { if (dbg.Running) panel.RefreshView(); };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); dbg.Resumed -= resumedHandler; dbg.Stopped -= stoppedHandler; };
    }
}
