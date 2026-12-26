using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>
/// The debugger: disassembly with breakpoints, registers and flags, stack, call stack, watch expressions, memory dump,
/// instruction history, labels and a command line. Works like the MAME debugger: F5 run, F10 step over, F11 step into.
/// </summary>
public sealed class DebuggerWindow : Window
{
    private static string T(string nl) => DaiText.Tr(nl);
    private readonly DaiMachine machine;
    private readonly DaiDebugger dbg;
    private readonly DebugCommands cmd;
    private readonly string sessionPath;
    private readonly Action? ensureRunning;

    private readonly CodeView code = new();
    private readonly MemoryPanel memoryPanel;
    private readonly TextBlock statusLine = new() { Margin = new Thickness(8, 3), FontFamily = DebugStyle.Family, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBox gotoBox = new() { Margin = new Thickness(4, 2), Width = 150, FontFamily = DebugStyle.Family };
    private readonly Dictionary<string, TextBox> regBoxes = new();
    private readonly Dictionary<string, CheckBox> flagBoxes = new();
    private readonly TextBlock haltedText = new() { Margin = new Thickness(6, 0), Foreground = Brushes.Red, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox stackList = Mono(), callList = Mono(), watchList = Mono(), bpList = Mono(), wpList = Mono(), historyList = Mono(), labelList = Mono();
    private readonly TextBox consoleBox = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = DebugStyle.Family, FontSize = 12,
    };
    private readonly TextBox commandBox = new() { FontFamily = DebugStyle.Family, Margin = new Thickness(4), Watermark = "g, s, n, bp 1000, wp 8000,1,w, d, m, help ..." };
    private readonly TabControl bottomTabs = new();
    private readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<Action> relabels = new();
    private CpuState previous;
    private bool updating;
    private int commandHistoryIndex = -1;
    private Button goButton = null!, breakButton = null!, stepButton = null!, overButton = null!, outButton = null!;
    private readonly TextBox bpAddress = new() { Width = 130, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "adres / label" };
    private readonly TextBox bpCondition = new() { Width = 220, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "voorwaarde (bijv. a==5)" };
    private readonly TextBox wpAddress = new() { Width = 110, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "adres / label" };
    private readonly TextBox wpLength = new() { Width = 60, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Text = "1" };
    private readonly ComboBox wpKind = new() { Margin = new Thickness(4, 2), MinWidth = 120 };
    private readonly TextBox wpCondition = new() { Width = 200, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "voorwaarde (value, old, addr)" };
    private readonly TextBox watchBox = new() { FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "uitdrukking, bijv. [8000] of hl+2" };
    private readonly TextBox labelFilter = new() { Width = 180, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "zoek label" };
    private readonly TextBox labelName = new() { Width = 140, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "naam" };
    private readonly TextBox labelAddress = new() { Width = 110, FontFamily = DebugStyle.Family, Margin = new Thickness(4, 2), Watermark = "adres" };
    private readonly CheckBox recordHistoryBox = new() { Content = "Geschiedenis bijhouden", IsChecked = true, Margin = new Thickness(6, 2) };
    private readonly CheckBox irqBox = new() { Content = "Stop bij interrupt", Margin = new Thickness(6, 2) };
    private readonly CheckBox haltBox = new() { Content = "Stop bij HLT", Margin = new Thickness(6, 2) };

    private static ListBox Mono() => new() { FontFamily = DebugStyle.Family, FontSize = 12 };

    private readonly Action<StopInfo> stoppedHandler;
    private readonly Action resumedHandler, listsHandler;
    private readonly Action<string> outputHandler;

    public DebuggerWindow(DaiMachine machine, DaiDebugger debugger, DebugCommands commands, string sessionPath, Action? ensureRunning)
    {
        this.machine = machine; dbg = debugger; cmd = commands; this.sessionPath = sessionPath; this.ensureRunning = ensureRunning;
        Title = T("DAI Emulator - Debugger");
        Width = 1180; Height = 860; MinWidth = 760; MinHeight = 480;
        memoryPanel = new MemoryPanel(dbg, true);

        // restore the breakpoints, watches and labels of the last session
        try
        {
            if (File.Exists(sessionPath) && dbg.Breakpoints.Count == 0 && dbg.Watchpoints.Count == 0 && dbg.Symbols.Count == 0)
                cmd.LoadSession(File.ReadAllText(sessionPath));
        }
        catch (IOException) { }

        var root = new DockPanel(); Content = root;
        var menu = BuildMenu(); DockPanel.SetDock(menu, Dock.Top); root.Children.Add(menu);
        var toolbar = BuildToolbar(); DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);

        var status = new Border { Child = statusLine, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Brushes.Gray };
        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        DockPanel.SetDock(commandBox, Dock.Bottom); root.Children.Add(commandBox);

        // main area: code | right column; below it the tabs
        var main = new Grid { RowDefinitions = new RowDefinitions("*,5,260") };
        root.Children.Add(main);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,330") };
        Grid.SetRow(top, 0); main.Children.Add(top);
        var split = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.LightGray };
        Grid.SetRow(split, 1); main.Children.Add(split);
        Grid.SetRow(bottomTabs, 2); main.Children.Add(bottomTabs);

        var left = new DockPanel();
        var gotoBar = new StackPanel { Orientation = Orientation.Horizontal };
        gotoBar.Children.Add(new TextBlock { Text = T("Ga naar:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) });
        gotoBar.Children.Add(gotoBox);
        var follow = new Button { Content = "PC", Margin = new Thickness(2), Focusable = false };
        ToolTip.SetTip(follow, T("Ga naar de huidige instructie (Home)"));
        follow.Click += (_, _) => { code.GoTo(dbg.State.Pc); code.Focus(); };
        gotoBar.Children.Add(follow);
        var back = new Button { Content = "\u2190", Margin = new Thickness(2), Focusable = false };
        ToolTip.SetTip(back, T("Terug (Backspace)"));
        back.Click += (_, _) => code.GoBack();
        gotoBar.Children.Add(back);
        DockPanel.SetDock(gotoBar, Dock.Top); left.Children.Add(gotoBar);
        left.Children.Add(new Border { Child = code, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
        Grid.SetColumn(left, 0); top.Children.Add(left);
        var vsplit = new GridSplitter { Width = 5, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.LightGray };
        Grid.SetColumn(vsplit, 1); top.Children.Add(vsplit);
        var right = BuildRightColumn(); Grid.SetColumn(right, 2); top.Children.Add(right);

        BuildBottomTabs();
        code.Attach(dbg);
        code.ContextMenu = BuildCodeMenu();
        code.LineDoubleClicked += a => { dbg.ToggleBreakpoint(a); };
        code.KeyPressedOnView += OnCodeKey;
        code.ViewChanged += () => UpdateStatus();
        gotoBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            try { code.GoTo((ushort)dbg.Evaluate(gotoBox.Text ?? "0")); code.Focus(); }
            catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
            e.Handled = true; await Task.CompletedTask;
        };
        commandBox.KeyDown += OnCommandKey;
        memoryPanel.DisassembleRequested += a => { code.GoTo(a); code.Focus(); };
        memoryPanel.NewWindowRequested += () => OpenMemoryWindow((ushort)memoryPanel.View.CursorAddress);

        AddHandler(KeyDownEvent, OnWindowKey, RoutingStrategies.Tunnel);
        stoppedHandler = _ => Dispatcher.UIThread.Post(() => RefreshAll(true));
        resumedHandler = () => Dispatcher.UIThread.Post(() => { memoryPanel.View.TakeSnapshot(); RefreshAll(false); });
        listsHandler = () => Dispatcher.UIThread.Post(RefreshLists);
        outputHandler = _ => Dispatcher.UIThread.Post(RefreshConsole);
        dbg.Stopped += stoppedHandler; dbg.Resumed += resumedHandler; dbg.ListsChanged += listsHandler; dbg.OutputAdded += outputHandler;
        cmd.ShowDisassemblyAt += OnShowDisassembly; cmd.ShowMemoryAt += OnShowMemory;
        DaiText.LanguageChanged += OnLanguage;
        dbg.Attached = true;
        irqBox.IsCheckedChanged += (_, _) => dbg.BreakOnInterrupt = irqBox.IsChecked == true;
        haltBox.IsCheckedChanged += (_, _) => dbg.BreakOnHalt = haltBox.IsChecked == true;
        recordHistoryBox.IsCheckedChanged += (_, _) => dbg.RecordHistory = recordHistoryBox.IsChecked == true;
        irqBox.IsChecked = dbg.BreakOnInterrupt; haltBox.IsChecked = dbg.BreakOnHalt; recordHistoryBox.IsChecked = dbg.RecordHistory;

        liveTimer.Tick += (_, _) => LiveTick();
        liveTimer.Start();
        Opened += (_, _) => { RefreshAll(true); code.Focus(); if (dbg.Output.Count == 0) dbg.Print(T("Typ 'help' voor de commando's. F5 = start, F10 = stap over, F11 = stap in, F9 = breakpoint.")); };
        Closed += OnClosed;
        PrintToolTips();
    }

    // ---------------------------------------------------------------- building the window

    private Menu BuildMenu()
    {
        var menu = new Menu { Focusable = false };
        MenuItem Top(string header) { var m = new MenuItem { Header = T(header), Focusable = false }; relabels.Add(() => m.Header = T(header)); menu.Items.Add(m); return m; }
        MenuItem Item(MenuItem parent, string header, Action a, Key key = Key.None, KeyModifiers mod = KeyModifiers.None)
        {
            var i = new MenuItem { Header = T(header), Focusable = false };
            if (key != Key.None) i.InputGesture = new KeyGesture(key, mod);
            i.Click += (_, _) => a();
            relabels.Add(() => i.Header = T(header));
            parent.Items.Add(i); return i;
        }
        var file = Top("Bestand");
        Item(file, "Labels laden (.sym)...", async () => await LoadSymbolsAsync());
        Item(file, "Labels opslaan...", async () => await SaveTextAsync("labels.sym", dbg.Symbols.ToText(), "sym"));
        file.Items.Add(new Separator());
        Item(file, "Sessie laden...", async () => await LoadSessionAsync());
        Item(file, "Sessie opslaan...", async () => await SaveTextAsync("debugger-sessie.txt", dbg.SaveSession(), "txt"));
        file.Items.Add(new Separator());
        Item(file, "Geheugen laden in RAM...", async () => await LoadMemoryAsync());
        Item(file, "Geheugen opslaan...", async () => await SaveMemoryAsync());
        Item(file, "Instructie-trace naar bestand...", async () => await ToggleTraceAsync());
        file.Items.Add(new Separator());
        Item(file, "Sluiten", Close);

        var run = Top("Uitvoeren");
        Item(run, "Start (loopt)", DoGo, Key.F5);
        Item(run, "Stop (pauze)", DoBreak, Key.F6);
        run.Items.Add(new Separator());
        Item(run, "Stap in", () => dbg.StepInto(), Key.F11);
        Item(run, "Stap over", () => dbg.StepOver(), Key.F10);
        Item(run, "Stap uit", () => dbg.StepOut(), Key.F11, KeyModifiers.Shift);
        Item(run, "Uitvoeren tot cursor", () => dbg.RunTo(code.CursorAddress), Key.F10, KeyModifiers.Control);
        Item(run, "Een beeld (20 ms)", () => dbg.StepFrame(), Key.F8);
        Item(run, "Tot de volgende interrupt", () => dbg.RunToInterrupt());
        run.Items.Add(new Separator());
        Item(run, "Volgende instructie hier zetten (PC = cursor)", () => { dbg.SetPc(code.CursorAddress); RefreshAll(true); });
        Item(run, "Breakpoint aan/uit op cursor", () => dbg.ToggleBreakpoint(code.CursorAddress), Key.F9);

        var view = Top("Weergave");
        Item(view, "Nieuw geheugenvenster", () => OpenMemoryWindow((ushort)memoryPanel.View.CursorAddress));
        Item(view, "Hex-stijl: 12h (Intel)", () => { dbg.HexStyle = HexStyle.Intel; code.InvalidateVisual(); });
        Item(view, "Hex-stijl: $12", () => { dbg.HexStyle = HexStyle.Dollar; code.InvalidateVisual(); });
        Item(view, "Hex-stijl: 0x12", () => { dbg.HexStyle = HexStyle.CStyle; code.InvalidateVisual(); });
        Item(view, "Uitgevoerde code wissen", () => { dbg.ClearCoverage(); code.InvalidateVisual(); });
        Item(view, "Geschiedenis wissen", () => { dbg.ClearHistory(); RefreshHistory(); });
        Item(view, "Console wissen", () => dbg.ClearOutput());

        var help = Top("Hulp");
        Item(help, "Commando's", () => { cmd.Execute("help"); bottomTabs.SelectedIndex = ConsoleTab; commandBox.Focus(); });
        return menu;
    }

    private const int ConsoleTab = 5;

    private Control BuildToolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(4, 2) };
        Button Btn(string text, string tip, Action a)
        {
            var b = new Button { Content = T(text), Margin = new Thickness(2), Focusable = false, MinWidth = 64 };
            ToolTip.SetTip(b, T(tip)); b.Click += (_, _) => a();
            relabels.Add(() => { b.Content = T(text); ToolTip.SetTip(b, T(tip)); });
            bar.Children.Add(b); return b;
        }
        goButton = Btn("Start", "Laat de DAI lopen (F5)", DoGo);
        breakButton = Btn("Stop", "Pauzeer de DAI (F6)", DoBreak);
        bar.Children.Add(new Border { Width = 1, Background = Brushes.Gray, Margin = new Thickness(6, 2) });
        stepButton = Btn("Stap in", "Eén instructie (F11)", () => dbg.StepInto());
        overButton = Btn("Stap over", "Eén instructie; een CALL of RST wordt in één keer uitgevoerd (F10)", () => dbg.StepOver());
        outButton = Btn("Stap uit", "Loop tot de routine terugkeert (Shift+F11)", () => dbg.StepOut());
        Btn("Tot cursor", "Loop tot de instructie onder de cursor (Ctrl+F10)", () => dbg.RunTo(code.CursorAddress));
        Btn("Beeld", "Loop één beeld van 20 ms en stop (F8)", () => dbg.StepFrame());
        bar.Children.Add(new Border { Width = 1, Background = Brushes.Gray, Margin = new Thickness(6, 2) });
        bar.Children.Add(irqBox); bar.Children.Add(haltBox); bar.Children.Add(recordHistoryBox);
        irqBox.Content = T("Stop bij interrupt"); haltBox.Content = T("Stop bij HLT"); recordHistoryBox.Content = T("Geschiedenis bijhouden");
        relabels.Add(() => { irqBox.Content = T("Stop bij interrupt"); haltBox.Content = T("Stop bij HLT"); recordHistoryBox.Content = T("Geschiedenis bijhouden"); });
        return bar;
    }

    private Control BuildRightColumn()
    {
        var panel = new DockPanel();
        // registers
        var regs = new WrapPanel { Margin = new Thickness(4) };
        void Reg(string name, int digits)
        {
            var box = new TextBox { Width = digits == 2 ? 52 : 70, MaxLength = 8, FontFamily = DebugStyle.Family, Margin = new Thickness(0, 0, 6, 2), Padding = new Thickness(4, 2) };
            regBoxes[name] = box;
            void Commit()
            {
                if (updating || !dbg.Paused) return;
                try { dbg.SetRegister(name, (int)dbg.Evaluate(box.Text ?? "0")); if (name == "PC") code.GoTo(dbg.State.Pc, false); RefreshAll(false); }
                catch (DebugExpressionException ex) { statusLine.Text = ex.Message; RefreshRegisters(); }
            }
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
            box.LostFocus += (_, _) => Commit();
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = name.PadRight(2), Width = 22, VerticalAlignment = VerticalAlignment.Center, FontFamily = DebugStyle.Family, FontWeight = FontWeight.Bold });
            sp.Children.Add(box);
            regs.Children.Add(sp);
        }
        foreach (var n in new[] { "A", "B", "C", "D", "E", "H", "L" }) Reg(n, 2);
        foreach (var n in new[] { "BC", "DE", "HL", "SP", "PC" }) Reg(n, 4);
        var flags = new WrapPanel { Margin = new Thickness(4, 0) };
        foreach (var f in new[] { "S", "Z", "AC", "P", "CY", "IE" })
        {
            var cb = new CheckBox { Content = f, Margin = new Thickness(2, 0), Focusable = false };
            flagBoxes[f] = cb;
            cb.Click += (_, _) => { if (updating) return; if (dbg.Paused) dbg.SetRegister(f, cb.IsChecked == true ? 1 : 0); RefreshAll(false); };
            flags.Children.Add(cb);
        }
        flags.Children.Add(haltedText);
        var regPanel = new StackPanel(); regPanel.Children.Add(regs); regPanel.Children.Add(flags);
        DockPanel.SetDock(regPanel, Dock.Top); panel.Children.Add(regPanel);

        var tabs = new TabControl();
        stackList.DoubleTapped += (_, _) => { if (stackList.SelectedIndex >= 0) { var v = StackWord(stackList.SelectedIndex); code.GoTo(v); } };
        callList.DoubleTapped += (_, _) => { var frames = dbg.CallStack; int i = frames.Count - 1 - callList.SelectedIndex; if (i >= 0 && i < frames.Count) code.GoTo(frames[i].CallerPc); };
        tabs.Items.Add(new TabItem { Header = T("Stack"), Content = stackList });
        tabs.Items.Add(new TabItem { Header = T("Aanroepen"), Content = callList });
        var watchPanel = new DockPanel();
        var addWatch = new Button { Content = T("Toevoegen"), Margin = new Thickness(2), Focusable = false };
        var delWatch = new Button { Content = T("Wissen"), Margin = new Thickness(2), Focusable = false };
        void AddWatch() { try { if (!string.IsNullOrWhiteSpace(watchBox.Text)) { dbg.AddWatchExpression(watchBox.Text!); watchBox.Text = ""; } } catch (DebugExpressionException ex) { statusLine.Text = ex.Message; } }
        addWatch.Click += (_, _) => AddWatch();
        delWatch.Click += (_, _) => { int i = watchList.SelectedIndex; if (i >= 0 && i < dbg.Watches.Count) dbg.RemoveWatchExpression(dbg.Watches[i].Id); };
        watchBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddWatch(); e.Handled = true; } };
        var wb = new StackPanel { Orientation = Orientation.Horizontal }; wb.Children.Add(addWatch); wb.Children.Add(delWatch);
        DockPanel.SetDock(wb, Dock.Bottom); watchPanel.Children.Add(wb);
        DockPanel.SetDock(watchBox, Dock.Bottom); watchPanel.Children.Add(watchBox);
        watchPanel.Children.Add(watchList);
        tabs.Items.Add(new TabItem { Header = T("Kijk"), Content = watchPanel });
        panel.Children.Add(tabs);
        return panel;
    }

    private void BuildBottomTabs()
    {
        // 0: memory
        bottomTabs.Items.Add(new TabItem { Header = T("Geheugen"), Content = memoryPanel });

        // 1: breakpoints
        var bp = new DockPanel();
        var bpBar = new WrapPanel { Margin = new Thickness(2) };
        var addBp = new Button { Content = T("Toevoegen"), Margin = new Thickness(2), Focusable = false };
        void AddBp()
        {
            try
            {
                var a = (ushort)dbg.Evaluate(bpAddress.Text ?? "0");
                dbg.AddBreakpoint(a, string.IsNullOrWhiteSpace(bpCondition.Text) ? null : bpCondition.Text);
                bpCondition.Text = "";
            }
            catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
        }
        addBp.Click += (_, _) => AddBp();
        bpAddress.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddBp(); e.Handled = true; } };
        bpCondition.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddBp(); e.Handled = true; } };
        var toggleBp = Small("Aan/uit", () => { int i = bpList.SelectedIndex; if (i >= 0 && i < dbg.Breakpoints.Count) dbg.SetBreakpointEnabled(dbg.Breakpoints[i].Id, !dbg.Breakpoints[i].Enabled); });
        var condBp = Small("Voorwaarde instellen", () =>
        {
            int i = bpList.SelectedIndex; if (i < 0 || i >= dbg.Breakpoints.Count) return;
            try { dbg.SetBreakpointCondition(dbg.Breakpoints[i].Id, bpCondition.Text); } catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
        });
        var delBp = Small("Verwijderen", () => { int i = bpList.SelectedIndex; if (i >= 0 && i < dbg.Breakpoints.Count) dbg.RemoveBreakpoint(dbg.Breakpoints[i].Id); });
        var clrBp = Small("Alles wissen", () => dbg.ClearBreakpoints());
        foreach (var c in new Control[] { bpAddress, bpCondition, addBp, toggleBp, condBp, delBp, clrBp }) bpBar.Children.Add(c);
        DockPanel.SetDock(bpBar, Dock.Top); bp.Children.Add(bpBar); bp.Children.Add(bpList);
        bpList.DoubleTapped += (_, _) => { int i = bpList.SelectedIndex; if (i >= 0 && i < dbg.Breakpoints.Count) code.GoTo(dbg.Breakpoints[i].Address); };
        bottomTabs.Items.Add(new TabItem { Header = T("Breakpoints"), Content = bp });

        // 2: watchpoints
        var wp = new DockPanel();
        var wpBar = new WrapPanel { Margin = new Thickness(2) };
        foreach (var k in new[] { "Schrijven", "Lezen", "Lezen en schrijven" }) wpKind.Items.Add(T(k));
        wpKind.SelectedIndex = 0;
        var addWp = new Button { Content = T("Toevoegen"), Margin = new Thickness(2), Focusable = false };
        void AddWp()
        {
            try
            {
                var a = (ushort)dbg.Evaluate(wpAddress.Text ?? "0");
                int len = (int)dbg.Evaluate(string.IsNullOrWhiteSpace(wpLength.Text) ? "1" : wpLength.Text!);
                var kind = wpKind.SelectedIndex switch { 1 => WatchKind.Read, 2 => WatchKind.ReadWrite, _ => WatchKind.Write };
                dbg.AddWatchpoint(a, len, kind, string.IsNullOrWhiteSpace(wpCondition.Text) ? null : wpCondition.Text);
            }
            catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
        }
        addWp.Click += (_, _) => AddWp();
        var toggleWp = Small("Aan/uit", () => { int i = wpList.SelectedIndex; if (i >= 0 && i < dbg.Watchpoints.Count) dbg.SetWatchpointEnabled(dbg.Watchpoints[i].Id, !dbg.Watchpoints[i].Enabled); });
        var delWp = Small("Verwijderen", () => { int i = wpList.SelectedIndex; if (i >= 0 && i < dbg.Watchpoints.Count) dbg.RemoveWatchpoint(dbg.Watchpoints[i].Id); });
        var clrWp = Small("Alles wissen", () => dbg.ClearWatchpoints());
        foreach (var c in new Control[] { wpAddress, wpLength, wpKind, wpCondition, addWp, toggleWp, delWp, clrWp }) wpBar.Children.Add(c);
        DockPanel.SetDock(wpBar, Dock.Top); wp.Children.Add(wpBar); wp.Children.Add(wpList);
        wpList.DoubleTapped += (_, _) => { int i = wpList.SelectedIndex; if (i >= 0 && i < dbg.Watchpoints.Count) memoryPanel.View.GoToAddress(dbg.Watchpoints[i].Start); };
        bottomTabs.Items.Add(new TabItem { Header = T("Watchpoints"), Content = wp });

        // 3: history
        var hist = new DockPanel();
        var hBar = new WrapPanel { Margin = new Thickness(2) };
        hBar.Children.Add(Small("Vernieuwen", RefreshHistory));
        hBar.Children.Add(Small("Wissen", () => { dbg.ClearHistory(); RefreshHistory(); }));
        hBar.Children.Add(new TextBlock { Text = T("Laatste uitgevoerde instructies, de nieuwste bovenaan (dubbelklik = ga naar)"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) });
        DockPanel.SetDock(hBar, Dock.Top); hist.Children.Add(hBar); hist.Children.Add(historyList);
        historyList.DoubleTapped += (_, _) => { int i = historyList.SelectedIndex; if (i >= 0 && i < dbg.HistoryLength) code.GoTo(dbg.HistoryAt(i).Pc); };
        bottomTabs.Items.Add(new TabItem { Header = T("Geschiedenis"), Content = hist });

        // 4: labels
        var lab = new DockPanel();
        var lBar = new WrapPanel { Margin = new Thickness(2) };
        labelFilter.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) RefreshLabels(); };
        var addLabel = Small("Label toevoegen", () =>
        {
            try { dbg.Symbols.Set((labelName.Text ?? "").Trim(), (ushort)dbg.Evaluate(labelAddress.Text ?? "0")); labelName.Text = ""; }
            catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
        });
        var delLabel = Small("Verwijderen", () => { int i = labelList.SelectedIndex; var all = FilteredLabels(); if (i >= 0 && i < all.Count) dbg.Symbols.Remove(all[i].Value); });
        var loadSym = Small("Laden...", async () => await LoadSymbolsAsync());
        var saveSym = Small("Opslaan...", async () => await SaveTextAsync("labels.sym", dbg.Symbols.ToText(), "sym"));
        foreach (var c in new Control[] { labelFilter, labelName, labelAddress, addLabel, delLabel, loadSym, saveSym }) lBar.Children.Add(c);
        DockPanel.SetDock(lBar, Dock.Top); lab.Children.Add(lBar); lab.Children.Add(labelList);
        labelList.DoubleTapped += (_, _) => { int i = labelList.SelectedIndex; var all = FilteredLabels(); if (i >= 0 && i < all.Count) code.GoTo(all[i].Key); };
        dbg.Symbols.Changed += () => Dispatcher.UIThread.Post(() => { RefreshLabels(); code.InvalidateVisual(); });
        bottomTabs.Items.Add(new TabItem { Header = T("Labels"), Content = lab });

        // 5: console
        bottomTabs.Items.Add(new TabItem { Header = T("Console"), Content = consoleBox });
        wpList.ItemsSource = new List<string>();
    }

    private Button Small(string text, Action a)
    {
        var b = new Button { Content = T(text), Margin = new Thickness(2), Focusable = false };
        relabels.Add(() => b.Content = T(text));
        b.Click += (_, _) => a(); return b;
    }
    private Button Small(string text, Func<Task> a)
    {
        var b = new Button { Content = T(text), Margin = new Thickness(2), Focusable = false };
        relabels.Add(() => b.Content = T(text));
        b.Click += async (_, _) => await a(); return b;
    }

    private ContextMenu BuildCodeMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action a) { var i = new MenuItem { Header = T(header) }; i.Click += (_, _) => a(); menu.Items.Add(i); return i; }
        Item("Breakpoint aan/uit (F9)", () => dbg.ToggleBreakpoint(code.CursorAddress));
        Item("Voorwaardelijk breakpoint...", async () =>
        {
            string? cond = await InputBox.AskAsync(this, "Voorwaardelijk breakpoint", "Voorwaarde (bijv. a==5 && [8000]!=0):", "");
            if (cond is null) return;
            try { var bp = dbg.BreakpointAt(code.CursorAddress); if (bp is not null) dbg.RemoveBreakpoint(bp.Id); dbg.AddBreakpoint(code.CursorAddress, string.IsNullOrWhiteSpace(cond) ? null : cond); }
            catch (DebugExpressionException ex) { statusLine.Text = ex.Message; }
        });
        Item("Breakpoint met melding (loopt door)...", async () =>
        {
            string? msg = await InputBox.AskAsync(this, "Melding", "Tekst, met {uitdrukkingen} zoals A={a} HL={hl}:", "A={a}");
            if (!string.IsNullOrEmpty(msg)) dbg.AddBreakpoint(code.CursorAddress, null, false, msg);
        });
        menu.Items.Add(new Separator());
        Item("Uitvoeren tot hier (Ctrl+F10)", () => dbg.RunTo(code.CursorAddress));
        Item("Volgende instructie hier zetten", () => { dbg.SetPc(code.CursorAddress); RefreshAll(true); });
        Item("Ga naar sprong/aanroep-doel (Enter)", FollowTarget);
        Item("Terug (Backspace)", () => code.GoBack());
        menu.Items.Add(new Separator());
        Item("Label toevoegen...", async () =>
        {
            var current = dbg.Symbols.NameAt(code.CursorAddress) ?? "";
            string? name = await InputBox.AskAsync(this, "Label", $"Naam voor adres {code.CursorAddress:X4}:", current);
            if (name is null) return;
            if (name.Trim().Length == 0) { if (current.Length > 0) dbg.Symbols.Remove(current); } else dbg.Symbols.Set(name.Trim(), code.CursorAddress);
        });
        Item("Opmerking toevoegen...", async () =>
        {
            string? text = await InputBox.AskAsync(this, "Opmerking", $"Opmerking bij adres {code.CursorAddress:X4}:", dbg.Symbols.CommentAt(code.CursorAddress) ?? "");
            if (text is not null) { dbg.Symbols.SetComment(code.CursorAddress, text); code.InvalidateVisual(); }
        });
        menu.Items.Add(new Separator());
        Item("Toon in geheugen", () => { memoryPanel.View.GoToAddress(code.CursorAddress); bottomTabs.SelectedIndex = 0; });
        Item("Watchpoint op het operand-adres (schrijven)", () =>
        {
            var ins = dbg.Disassemble(code.CursorAddress);
            if (ins.Length == 3 && ins.Kind == InstructionKind.Normal)
            {
                int addr = dbg.Peek((ushort)(ins.Address + 1)) is { } lo && dbg.Peek((ushort)(ins.Address + 2)) is { } hi ? lo | (hi << 8) : -1;
                if (addr >= 0) dbg.AddWatchpoint((ushort)addr, 1, WatchKind.Write);
            }
        });
        Item("Kopieer regel", async () =>
        {
            var ins = dbg.Disassemble(code.CursorAddress);
            string line = $"{ins.Address:X4}  {dbg.HexBytes(ins),-9} {ins.Text}";
            if (Clipboard is { } cb) await cb.SetTextAsync(line);
        });
        return menu;
    }

    // ---------------------------------------------------------------- key handling and commands

    private void DoGo() { dbg.Go(); }
    private void DoBreak() { dbg.Break(); }

    private void OnWindowKey(object? sender, KeyEventArgs e)
    {
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        switch (e.Key)
        {
            case Key.F5: DoGo(); e.Handled = true; break;
            case Key.F6: DoBreak(); e.Handled = true; break;
            case Key.F8: dbg.StepFrame(); e.Handled = true; break;
            case Key.F9: dbg.ToggleBreakpoint(code.CursorAddress); e.Handled = true; break;
            case Key.F10: if (ctrl) dbg.RunTo(code.CursorAddress); else dbg.StepOver(); e.Handled = true; break;
            case Key.F11: if (shift) dbg.StepOut(); else dbg.StepInto(); e.Handled = true; break;
            case Key.G when ctrl: gotoBox.Focus(); gotoBox.SelectAll(); e.Handled = true; break;
            case Key.L when ctrl: commandBox.Focus(); e.Handled = true; break;
        }
    }

    private void OnCodeKey(KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { FollowTarget(); e.Handled = true; }
    }

    private void FollowTarget()
    {
        var ins = dbg.Disassemble(code.CursorAddress);
        if (ins.Target >= 0) code.GoTo((ushort)ins.Target);
        else if (ins.Kind == InstructionKind.Return || ins.Kind == InstructionKind.ConditionalReturn)
        { if (dbg.Peek(dbg.State.Sp) is { } lo && dbg.Peek((ushort)(dbg.State.Sp + 1)) is { } hi) code.GoTo((ushort)(lo | (hi << 8))); }
    }

    private void OnCommandKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            string text = commandBox.Text ?? "";
            commandBox.Text = ""; commandHistoryIndex = -1;
            bottomTabs.SelectedIndex = ConsoleTab;
            if (text.Trim().Length == 0 && cmd.History.Count > 0) text = cmd.History[^1];      // Enter alone repeats the last command (handy for stepping)
            cmd.Execute(text);
            RefreshAll(false);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && cmd.History.Count > 0)
        {
            commandHistoryIndex = Math.Min(cmd.History.Count - 1, commandHistoryIndex + 1);
            commandBox.Text = cmd.History[cmd.History.Count - 1 - commandHistoryIndex]; commandBox.CaretIndex = commandBox.Text?.Length ?? 0; e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            commandHistoryIndex = Math.Max(-1, commandHistoryIndex - 1);
            commandBox.Text = commandHistoryIndex < 0 ? "" : cmd.History[cmd.History.Count - 1 - commandHistoryIndex]; commandBox.CaretIndex = commandBox.Text?.Length ?? 0; e.Handled = true;
        }
    }

    private void OnShowDisassembly(ushort a) => Dispatcher.UIThread.Post(() => code.GoTo(a));
    private void OnShowMemory(ushort a) => Dispatcher.UIThread.Post(() => { memoryPanel.View.GoToAddress(a); bottomTabs.SelectedIndex = 0; });

    private void OpenMemoryWindow(ushort address)
    {
        var w = new MemoryWindow(dbg, address, a => { code.GoTo(a); Activate(); });
        w.Show(this);
    }

    // ---------------------------------------------------------------- refreshing

    private void RefreshAll(bool followPc)
    {
        var s = dbg.State;
        if (followPc)
        {
            code.FollowPc(s.Pc);
        }
        RefreshRegisters();
        RefreshStack(); RefreshCalls(); RefreshWatches(); RefreshLists(); RefreshHistory(); RefreshConsole();
        memoryPanel.RefreshView(); code.InvalidateVisual();
        UpdateStatus();
        if (dbg.Paused) previous = s;
        UpdateButtons();
    }

    private void RefreshRegisters()
    {
        var s = dbg.State; bool paused = dbg.Paused;
        updating = true;
        void Set(string name, int value, int digits)
        {
            var box = regBoxes[name]; box.Text = value.ToString("X" + digits); box.IsEnabled = paused;
            bool changed = paused && Changed(name, value);
            if (changed) box.Foreground = Brushes.Red; else box.ClearValue(TextBox.ForegroundProperty);
        }
        Set("A", s.A, 2); Set("B", s.B, 2); Set("C", s.C, 2); Set("D", s.D, 2); Set("E", s.E, 2); Set("H", s.H, 2); Set("L", s.L, 2);
        Set("BC", (s.B << 8) | s.C, 4); Set("DE", (s.D << 8) | s.E, 4); Set("HL", (s.H << 8) | s.L, 4); Set("SP", s.Sp, 4); Set("PC", s.Pc, 4);
        void Flag(string n, bool v) { flagBoxes[n].IsChecked = v; flagBoxes[n].IsEnabled = paused; }
        Flag("S", s.S); Flag("Z", s.Z); Flag("AC", s.Ac); Flag("P", s.P); Flag("CY", s.Cy); Flag("IE", s.InterruptsEnabled);
        haltedText.Text = s.Halted ? "HLT" : "";
        updating = false;
    }

    private bool Changed(string name, int value)
    {
        var p = previous;
        return name switch
        {
            "A" => p.A != value, "B" => p.B != value, "C" => p.C != value, "D" => p.D != value, "E" => p.E != value, "H" => p.H != value, "L" => p.L != value,
            "BC" => ((p.B << 8) | p.C) != value, "DE" => ((p.D << 8) | p.E) != value, "HL" => ((p.H << 8) | p.L) != value,
            "SP" => p.Sp != value, "PC" => p.Pc != value, _ => false,
        };
    }

    private ushort StackWord(int index)
    {
        ushort sp = (ushort)(dbg.State.Sp + 2 * index);
        return (ushort)((dbg.Peek(sp) ?? 0xFF) | ((dbg.Peek((ushort)(sp + 1)) ?? 0xFF) << 8));
    }

    private void RefreshStack()
    {
        var items = new List<string>(); ushort sp = dbg.State.Sp;
        for (int i = 0; i < 16; i++)
        {
            ushort word = StackWord(i);
            string name = dbg.Symbols.Describe(word, 32) is { } d ? "  <" + d + ">" : (dbg.IsKnownCode(word) ? "  (code)" : "");
            items.Add($"{(ushort)(sp + 2 * i):X4}: {word:X4}{name}");
        }
        Keep(stackList, items);
    }

    private void RefreshCalls()
    {
        var items = new List<string>();
        var frames = dbg.CallStack;
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            var f = frames[i];
            string Nm(ushort a) => dbg.Symbols.Describe(a, 16) is { } d ? $"{a:X4}<{d}>" : a.ToString("X4");
            items.Add($"{(f.IsInterrupt ? "IRQ " : "")}{Nm(f.Target)}  \u2190 {Nm(f.CallerPc)}");
        }
        if (items.Count == 0) items.Add(T("(geen aanroepen)"));
        Keep(callList, items);
    }

    private void RefreshWatches()
    {
        var items = dbg.Watches.Select(w => $"{w.Text,-18} = {dbg.Format(w)}").ToList();
        if (items.Count == 0) items.Add(T("(geen kijk-uitdrukkingen)"));
        Keep(watchList, items);
    }

    private void RefreshLists()
    {
        Keep(bpList, dbg.Breakpoints.Select(b =>
            $"#{b.Id,-3} {b.Address:X4} {(b.Enabled ? "\u25CF" : "\u25CB")} {T("treffers")} {b.HitCount,-5}" +
            (dbg.Symbols.NameAt(b.Address) is { } n ? " <" + n + ">" : "") +
            (b.Condition is null ? "" : "  " + T("als") + " " + b.Condition) + (b.Message is null ? "" : "  log \"" + b.Message + "\"") + (b.IgnoreCount > 0 ? $"  {T("negeer")} {b.IgnoreCount}" : "")).ToList());
        Keep(wpList, dbg.Watchpoints.Select(w =>
            $"#{w.Id,-3} {w.Start:X4}-{(w.Start + w.Length - 1) & 0xFFFF:X4} {(w.Kind == WatchKind.ReadWrite ? "r/w" : w.Kind == WatchKind.Read ? "r  " : "w  ")} {(w.Enabled ? "\u25CF" : "\u25CB")} {T("treffers")} {w.HitCount,-5}" +
            (w.Condition is null ? "" : "  " + T("als") + " " + w.Condition)).ToList());
        RefreshWatches(); RefreshLabels();
        memoryPanel.RefreshView(); code.InvalidateVisual();
    }

    private List<KeyValuePair<ushort, string>> FilteredLabels()
    {
        string f = labelFilter.Text?.Trim() ?? "";
        return dbg.Symbols.All.Where(k => f.Length == 0 || k.Value.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void RefreshLabels() => Keep(labelList, FilteredLabels().Select(k => $"{k.Key:X4}  {k.Value}" + (dbg.Symbols.CommentAt(k.Key) is { } c ? "   ; " + c : "")).ToList());

    private void RefreshHistory()
    {
        int n = Math.Min(400, dbg.HistoryLength);
        var items = new List<string>(n);
        for (int i = 0; i < n; i++) items.Add(dbg.FormatTrace(dbg.HistoryAt(i)));
        Keep(historyList, items);
    }

    private void RefreshConsole()
    {
        var lines = dbg.Output; int from = Math.Max(0, lines.Count - 600);
        consoleBox.Text = string.Join("\n", lines.Skip(from));
        consoleBox.CaretIndex = consoleBox.Text.Length;
    }

    private static void Keep(ListBox list, List<string> items)
    {
        int selected = list.SelectedIndex;
        list.ItemsSource = items;
        if (selected >= 0 && selected < items.Count) list.SelectedIndex = selected;
    }

    private void UpdateButtons()
    {
        bool paused = dbg.Paused;
        stepButton.IsEnabled = overButton.IsEnabled = outButton.IsEnabled = paused;
        goButton.IsEnabled = paused; breakButton.IsEnabled = !paused;
    }

    private void UpdateStatus()
    {
        var s = dbg.State;
        string state = dbg.Running
            ? T("Loopt") + $"  ({T("beeld")} {s.Frame})"
            : T("Gestopt") + (dbg.LastStop.Message.Length > 0 ? ": " + T(dbg.LastStop.Message) : "") + $"   PC={s.Pc:X4}  {T("cycli")} {s.Cycles}  {T("beeld")} {s.Frame}";
        statusLine.Text = state + $"   |   {T("cursor")} {code.CursorAddress:X4}" + (dbg.Symbols.Describe(code.CursorAddress) is { } d ? " <" + d + ">" : "");
    }

    private void LiveTick()
    {
        if (!dbg.Running) return;
        UpdateStatus(); RefreshWatches(); memoryPanel.RefreshView();
        var s = dbg.State; updating = true;
        foreach (var kv in regBoxes) kv.Value.IsEnabled = false;
        foreach (var kv in flagBoxes) kv.Value.IsEnabled = false;
        updating = false;
        UpdateButtons();
    }

    // ---------------------------------------------------------------- files

    private static FilePickerFileType Type(string name, params string[] ext) => new(T(name)) { Patterns = ext.SelectMany(e => new[] { "*." + e, "*." + e.ToUpperInvariant() }).ToArray() };

    private async Task LoadSymbolsAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T("Labels laden"), AllowMultiple = false,
                FileTypeFilter = new[] { Type("Symbolen (sym, lst, txt)", "sym", "lst", "txt", "map"), FilePickerFileTypes.All } });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync(); using var r = new StreamReader(s);
            int n = dbg.Symbols.LoadText(await r.ReadToEndAsync());
            dbg.Print(DaiText.Format("{0} label(s) gelezen uit {1}.", n, files[0].Name));
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private async Task LoadSessionAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T("Sessie laden"), AllowMultiple = false,
                FileTypeFilter = new[] { Type("Debugger-sessie (txt)", "txt"), FilePickerFileTypes.All } });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync(); using var r = new StreamReader(s);
            cmd.LoadSession(await r.ReadToEndAsync());
            RefreshAll(false);
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private async Task SaveTextAsync(string suggested, string text, string ext)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = T("Opslaan"), SuggestedFileName = suggested, DefaultExtension = ext,
                FileTypeChoices = new[] { Type("Tekstbestand", ext) } });
            if (file is null) return;
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(text);
            await using var o = await file.OpenWriteAsync(); o.SetLength(0); await o.WriteAsync(bytes);
            dbg.Print(DaiText.Format("Opgeslagen: {0}", file.Name));
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private async Task LoadMemoryAsync()
    {
        try
        {
            string? addr = await InputBox.AskAsync(this, "Bestand in RAM laden", "Laadadres (hex, label of uitdrukking):", memoryPanel.View.CursorAddress.ToString("X4"));
            if (addr is null) return;
            ushort a = (ushort)dbg.Evaluate(addr);
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = T("Bestand in RAM laden"), AllowMultiple = false, FileTypeFilter = new[] { FilePickerFileTypes.All } });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync(); using var ms = new MemoryStream(); await s.CopyToAsync(ms);
            var data = ms.ToArray(); int ok = 0;
            for (int i = 0; i < data.Length && a + i <= 0xFFFF; i++) if (dbg.Poke((ushort)(a + i), data[i])) ok++;
            dbg.Print(DaiText.Format("{0} van {1} byte(s) geladen op {2}.", ok, data.Length, a.ToString("X4")));
            RefreshAll(false);
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private async Task SaveMemoryAsync()
    {
        try
        {
            string? range = await InputBox.AskAsync(this, "Geheugen opslaan", "Adres en lengte (hex), bijv. 1000 4000:", memoryPanel.View.CursorAddress.ToString("X4") + " 100");
            if (range is null) return;
            var w = range.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length < 2) return;
            ushort a = (ushort)dbg.Evaluate(w[0]); int n = (int)dbg.Evaluate(w[1]);
            var data = new byte[Math.Min(n, 0x10000)]; for (int i = 0; i < data.Length; i++) data[i] = dbg.Peek((ushort)(a + i)) ?? 0xFF;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = T("Geheugen opslaan"), SuggestedFileName = $"geheugen-{a:X4}.bin", DefaultExtension = "bin" });
            if (file is null) return;
            await using var o = await file.OpenWriteAsync(); o.SetLength(0); await o.WriteAsync(data);
            dbg.Print(DaiText.Format("{0} byte(s) opgeslagen vanaf {1}.", data.Length, a.ToString("X4")));
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private async Task ToggleTraceAsync()
    {
        try
        {
            if (dbg.TracingToFile) { dbg.StopTrace(); dbg.Print(T("Tracebestand gesloten.")); return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = T("Trace opslaan"), SuggestedFileName = "dai-trace.txt", DefaultExtension = "txt" });
            var path = file?.TryGetLocalPath(); if (path is null) return;
            dbg.StartTrace(path); dbg.Print(DaiText.Format("Elke uitgevoerde instructie wordt naar {0} geschreven (opnieuw kiezen in het menu stopt het).", path));
        }
        catch (Exception ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    // ---------------------------------------------------------------- closing and language

    private void PrintToolTips()
    {
        ToolTip.SetTip(gotoBox, T("Adres, label of uitdrukking, bijv. 1000, START of hl+3 (Enter)"));
        ToolTip.SetTip(commandBox, T("Commando's, zoals in MAME: g, s, n, bp, wp, d, m, e, find ... (typ help; Enter alleen herhaalt het laatste commando)"));
        ToolTip.SetTip(bpCondition, T("Optioneel: het breakpoint stopt alleen als dit waar is, bijv. a==5 && [8000]!=0"));
        ToolTip.SetTip(irqBox, T("Stop zodra de CPU een interrupt aanneemt, vóór de eerste instructie van de handler"));
        ToolTip.SetTip(haltBox, T("Stop zodra een HLT wordt uitgevoerd"));
        ToolTip.SetTip(recordHistoryBox, T("Onthoudt de laatste 100.000 instructies (tabblad Geschiedenis)"));
    }

    private void OnLanguage()
    {
        Title = T("DAI Emulator - Debugger");
        foreach (var r in relabels) r();
        PrintToolTips();
        RefreshAll(false);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        liveTimer.Stop();
        dbg.Stopped -= stoppedHandler; dbg.Resumed -= resumedHandler; dbg.ListsChanged -= listsHandler; dbg.OutputAdded -= outputHandler;
        cmd.ShowDisassemblyAt -= OnShowDisassembly; cmd.ShowMemoryAt -= OnShowMemory;
        DaiText.LanguageChanged -= OnLanguage;
        dbg.StopTrace();
        try { Directory.CreateDirectory(Path.GetDirectoryName(sessionPath)!); File.WriteAllText(sessionPath, dbg.SaveSession()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        dbg.Attached = false;
        if (dbg.Paused) dbg.Go();           // closing the window lets the DAI run again
    }
}
