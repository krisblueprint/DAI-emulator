using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>Fonts and colours shared by the debugger views (monospace text on a light background).</summary>
internal static class DebugStyle
{
    public static readonly FontFamily Family = new("Consolas,Menlo,DejaVu Sans Mono,monospace");
    public static readonly Typeface Face = new(Family);
    public static readonly Typeface Bold = new(Family, FontStyle.Normal, FontWeight.Bold);
    public const double Size = 13;
    public static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(255, 255, 255));
    public static readonly IBrush Text = new SolidColorBrush(Color.FromRgb(32, 32, 32));
    public static readonly IBrush Gray = new SolidColorBrush(Color.FromRgb(120, 120, 120));
    public static readonly IBrush Address = new SolidColorBrush(Color.FromRgb(90, 90, 110));
    public static readonly IBrush Label = new SolidColorBrush(Color.FromRgb(0, 90, 170));
    public static readonly IBrush Call = new SolidColorBrush(Color.FromRgb(120, 40, 150));
    public static readonly IBrush Jump = new SolidColorBrush(Color.FromRgb(0, 110, 60));
    public static readonly IBrush Return = new SolidColorBrush(Color.FromRgb(170, 70, 0));
    public static readonly IBrush Comment = new SolidColorBrush(Color.FromRgb(70, 130, 70));
    public static readonly IBrush PcRow = new SolidColorBrush(Color.FromRgb(255, 240, 150));
    public static readonly IBrush CursorRow = new SolidColorBrush(Color.FromRgb(205, 225, 255));
    public static readonly IBrush Red = new SolidColorBrush(Color.FromRgb(215, 30, 30));
    public static readonly IBrush Changed = new SolidColorBrush(Color.FromRgb(210, 0, 0));
    public static readonly IBrush WatchRange = new SolidColorBrush(Color.FromRgb(255, 215, 170));
    public static readonly IBrush Grid = new SolidColorBrush(Color.FromRgb(235, 235, 235));

    public static FormattedText Make(string text, IBrush brush, bool bold = false) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Bold : Face, Size, brush);

    /// <summary>Width of one character and the height of a line (of the monospace font).</summary>
    public static (double Width, double Height) Metrics()
    {
        var ft = Make("0000000000", Text);
        return (ft.Width / 10.0, Math.Ceiling(ft.Height) + 1);
    }
}

/// <summary>The disassembly: address, bytes, label, instruction and comment for each line, with the current instruction (PC),
/// breakpoints in the left margin and a cursor line. Scrolls with the wheel and the arrow keys; code has no fixed line starts, so going
/// up uses the instruction history to find a sensible start.</summary>
public sealed class CodeView : Control
{
    private DaiDebugger? dbg;
    private readonly (double W, double H) metrics = DebugStyle.Metrics();
    private readonly List<ushort> backStack = new();
    private List<Instruction> rows = new();
    public ushort TopAddress { get; private set; }
    public ushort CursorAddress { get; private set; }
    /// <summary>Raised when the user moves the cursor or scrolls.</summary>
    public event Action? ViewChanged;
    /// <summary>Raised on a double click on a line (the window toggles a breakpoint).</summary>
    public event Action<ushort>? LineDoubleClicked;
    /// <summary>Raised when the user presses Enter on a jump or call, or F9 and so on; the window handles it.</summary>
    public event Action<KeyEventArgs>? KeyPressedOnView;

    public CodeView()
    {
        Focusable = true; ClipToBounds = true; MinHeight = 120; MinWidth = 380;
    }

    public void Attach(DaiDebugger debugger) { dbg = debugger; GoTo(debugger.State.Pc, false); }

    public int VisibleRows => Math.Max(1, (int)(Bounds.Height / metrics.H));

    /// <summary>Shows the address (near the top) and puts the cursor on it.</summary>
    public void GoTo(ushort address, bool remember = true)
    {
        if (dbg is null) return;
        if (remember && CursorAddress != address) { backStack.Add(CursorAddress); if (backStack.Count > 100) backStack.RemoveAt(0); }
        CursorAddress = address;
        TopAddress = dbg.StepBack(address, Math.Min(5, VisibleRows / 3));
        Changed();
    }

    /// <summary>Puts the cursor on the PC and scrolls only when the PC is outside the view (so stepping does not make the view jump).</summary>
    public void FollowPc(ushort pc)
    {
        CursorAddress = pc; EnsureVisible(pc); InvalidateVisual(); ViewChanged?.Invoke();
    }

    /// <summary>Back to where "follow" came from.</summary>
    public bool GoBack()
    {
        if (backStack.Count == 0 || dbg is null) return false;
        var a = backStack[^1]; backStack.RemoveAt(backStack.Count - 1);
        CursorAddress = a; TopAddress = dbg.StepBack(a, Math.Min(5, VisibleRows / 3)); Changed(); return true;
    }

    /// <summary>Makes sure the address is visible, without moving the cursor.</summary>
    public void EnsureVisible(ushort address)
    {
        if (dbg is null) return;
        var lines = dbg.DisassembleLines(TopAddress, VisibleRows);
        if (lines.Count > 0 && lines.Any(l => l.Address == address) && address >= TopAddress) return;
        TopAddress = dbg.StepBack(address, Math.Min(5, VisibleRows / 3)); InvalidateVisual();
    }

    private void Changed() { InvalidateVisual(); ViewChanged?.Invoke(); }

    public void Scroll(int lines)
    {
        if (dbg is null || lines == 0) return;
        if (lines > 0) { for (int i = 0; i < lines; i++) TopAddress = (ushort)(TopAddress + dbg.Disassemble(TopAddress).Length); }
        else TopAddress = dbg.StepBack(TopAddress, -lines);
        InvalidateVisual(); ViewChanged?.Invoke();
    }

    private void MoveCursor(int lines)
    {
        if (dbg is null) return;
        ushort a = CursorAddress;
        if (lines > 0) for (int i = 0; i < lines; i++) a = (ushort)(a + dbg.Disassemble(a).Length);
        else a = dbg.StepBack(a, -lines);
        CursorAddress = a;
        var shown = dbg.DisassembleLines(TopAddress, VisibleRows);
        if (shown.Count == 0 || a < TopAddress || a > shown[^1].Address) TopAddress = dbg.StepBack(a, lines < 0 ? 1 : Math.Max(1, VisibleRows - 2));
        else if (shown.Count >= 2 && a >= shown[^1].Address && lines > 0) Scroll(1);
        Changed();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        Scroll(e.Delta.Y > 0 ? -3 : 3);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (dbg is null) return;
        int row = (int)(e.GetPosition(this).Y / metrics.H);
        if (row >= 0 && row < rows.Count)
        {
            CursorAddress = rows[row].Address; Changed();
            if (e.ClickCount == 2 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) LineDoubleClicked?.Invoke(CursorAddress);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: MoveCursor(1); e.Handled = true; return;
            case Key.Up: MoveCursor(-1); e.Handled = true; return;
            case Key.PageDown: MoveCursor(Math.Max(1, VisibleRows - 2)); e.Handled = true; return;
            case Key.PageUp: MoveCursor(-Math.Max(1, VisibleRows - 2)); e.Handled = true; return;
            case Key.Back: GoBack(); e.Handled = true; return;
            case Key.Home: if (dbg is not null) GoTo(dbg.State.Pc, true); e.Handled = true; return;
        }
        KeyPressedOnView?.Invoke(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(DebugStyle.Back, null, new Rect(Bounds.Size));
        if (dbg is null) return;
        int count = VisibleRows + 1;
        rows = dbg.DisassembleLines(TopAddress, count);
        var state = dbg.State;
        double cw = metrics.W, lh = metrics.H, x0 = 20;
        for (int i = 0; i < rows.Count; i++)
        {
            var ins = rows[i]; double y = i * lh;
            bool isPc = ins.Address == state.Pc, isCursor = ins.Address == CursorAddress;
            if (isPc) context.DrawRectangle(DebugStyle.PcRow, null, new Rect(0, y, Bounds.Width, lh));
            else if (isCursor) context.DrawRectangle(DebugStyle.CursorRow, null, new Rect(0, y, Bounds.Width, lh));
            if (isPc && isCursor) context.DrawRectangle(null, new Pen(DebugStyle.Label, 1), new Rect(0.5, y + 0.5, Bounds.Width - 1, lh - 1));
            // margin: breakpoint dot (filled = on, hollow = off) and an arrow at the PC
            var bp = dbg.BreakpointAt(ins.Address);
            if (bp is not null)
            {
                var c = new Point(8, y + lh / 2);
                if (bp.Enabled) context.DrawEllipse(bp.Condition is null && bp.Message is null ? DebugStyle.Red : new SolidColorBrush(Color.FromRgb(230, 130, 0)), null, c, 5, 5);
                else context.DrawEllipse(null, new Pen(DebugStyle.Red, 1.2), c, 4.5, 4.5);
            }
            if (isPc) context.DrawText(DebugStyle.Make("\u25B6", DebugStyle.Text), new Point(2 + (bp is null ? 0 : 6), y));
            // text columns
            double x = x0;
            void Put(string s, IBrush brush, bool bold = false) { if (s.Length == 0) return; context.DrawText(DebugStyle.Make(s, brush, bold), new Point(x, y)); x += s.Length * cw; }
            Put(ins.Address.ToString("X4") + "  ", DebugStyle.Address);
            Put(dbg.HexBytes(ins).PadRight(9), DebugStyle.Gray);
            string label = dbg.Symbols.NameAt(ins.Address) is { } n ? n + ":" : "";
            Put(label.PadRight(Math.Max(11, label.Length + 1)), DebugStyle.Label);
            var kindBrush = ins.Kind switch
            {
                InstructionKind.Call or InstructionKind.ConditionalCall or InstructionKind.Restart => DebugStyle.Call,
                InstructionKind.Jump or InstructionKind.ConditionalJump or InstructionKind.JumpHL => DebugStyle.Jump,
                InstructionKind.Return or InstructionKind.ConditionalReturn => DebugStyle.Return,
                InstructionKind.Halt => DebugStyle.Red,
                _ => DebugStyle.Text,
            };
            Put(ins.Mnemonic.PadRight(Math.Max(5, ins.Mnemonic.Length + 1)), kindBrush, true);
            Put(ins.Operands, DebugStyle.Text);
            if (dbg.Symbols.CommentAt(ins.Address) is { } comment) { x += cw * 2; Put("; " + comment, DebugStyle.Comment); }
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 520 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height);
}

/// <summary>A hexadecimal dump of memory with the ASCII at the right; bytes that changed since the machine last ran are red, and
/// the ranges of watchpoints are orange. Click a byte and type hexadecimal digits to change RAM (while the machine is stopped).</summary>
public sealed class MemoryView : Control
{
    private DaiDebugger? dbg;
    private readonly (double W, double H) metrics = DebugStyle.Metrics();
    private byte[]? snapshot; private int snapshotSize;
    private int pendingNibble = -1;
    public MemoryRegion Region { get; private set; } = MemoryRegion.Cpu;
    /// <summary>First address (offset in the region) of the top row.</summary>
    public int TopOffset { get; private set; }
    public int CursorOffset { get; private set; }
    public int BytesPerRow { get; set; } = 16;
    public event Action? ViewChanged;
    public event Action<KeyEventArgs>? KeyPressedOnView;

    public MemoryView() { Focusable = true; ClipToBounds = true; MinHeight = 80; MinWidth = 300; }

    public void Attach(DaiDebugger debugger) { dbg = debugger; TakeSnapshot(); }
    public int VisibleRows => Math.Max(1, (int)(Bounds.Height / metrics.H));
    private int Size => DaiDebugger.RegionSize(Region);
    /// <summary>The CPU address of the cursor (for the status text).</summary>
    public int CursorAddress => (DaiDebugger.RegionBase(Region) + CursorOffset) & 0xFFFF;

    public void SetRegion(MemoryRegion region)
    {
        Region = region; TakeSnapshot(); TopOffset = 0; CursorOffset = 0; pendingNibble = -1; InvalidateVisual(); ViewChanged?.Invoke();
    }

    /// <summary>Remembers the memory as it is now, to show later which bytes changed.</summary>
    public void TakeSnapshot()
    {
        if (dbg is null) return;
        int size = Size; snapshotSize = size; snapshot = new byte[size];
        for (int i = 0; i < size; i++) snapshot[i] = dbg.PeekRegion(Region, i) ?? 0xFF;
    }

    /// <summary>Shows a CPU address (switches to the CPU address space when another region is shown).</summary>
    public void GoToAddress(ushort address)
    {
        if (Region != MemoryRegion.Cpu) SetRegion(MemoryRegion.Cpu);
        GoToOffset(address);
    }
    public void GoToOffset(int offset)
    {
        offset = Math.Clamp(offset, 0, Size - 1);
        CursorOffset = offset; pendingNibble = -1;
        TopOffset = Math.Max(0, offset / BytesPerRow * BytesPerRow - Math.Min(2, VisibleRows - 1) * BytesPerRow);
        InvalidateVisual(); ViewChanged?.Invoke();
    }

    private void ScrollRows(int rows)
    {
        TopOffset = Math.Clamp(TopOffset + rows * BytesPerRow, 0, Math.Max(0, (Size - 1) / BytesPerRow * BytesPerRow));
        InvalidateVisual(); ViewChanged?.Invoke();
    }

    private void MoveCursor(int delta)
    {
        CursorOffset = Math.Clamp(CursorOffset + delta, 0, Size - 1); pendingNibble = -1;
        int row = CursorOffset / BytesPerRow * BytesPerRow;
        if (row < TopOffset) TopOffset = row;
        else if (row >= TopOffset + VisibleRows * BytesPerRow) TopOffset = row - (VisibleRows - 1) * BytesPerRow;
        InvalidateVisual(); ViewChanged?.Invoke();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { ScrollRows(e.Delta.Y > 0 ? -3 : 3); e.Handled = true; }

    private double HexX(int col) => AddressWidth + col * 3 * metrics.W + (col >= 8 ? metrics.W : 0) + (col >= 16 ? metrics.W * (col / 8 - 1) * 0 : 0);
    private double AddressWidth => 7 * metrics.W;
    private double AsciiX => HexX(BytesPerRow) + metrics.W * 2;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e); Focus();
        var p = e.GetPosition(this);
        int row = (int)(p.Y / metrics.H);
        int col = -1;
        for (int c = 0; c < BytesPerRow; c++) if (p.X >= HexX(c) - metrics.W * 0.5 && p.X < HexX(c) + metrics.W * 2.5) { col = c; break; }
        if (col < 0 && p.X >= AsciiX) col = (int)((p.X - AsciiX) / metrics.W);
        if (col >= 0 && col < BytesPerRow) { int off = TopOffset + row * BytesPerRow + col; if (off < Size) { CursorOffset = off; pendingNibble = -1; InvalidateVisual(); ViewChanged?.Invoke(); } }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right: MoveCursor(1); e.Handled = true; return;
            case Key.Left: MoveCursor(-1); e.Handled = true; return;
            case Key.Down: MoveCursor(BytesPerRow); e.Handled = true; return;
            case Key.Up: MoveCursor(-BytesPerRow); e.Handled = true; return;
            case Key.PageDown: MoveCursor(BytesPerRow * Math.Max(1, VisibleRows - 1)); e.Handled = true; return;
            case Key.PageUp: MoveCursor(-BytesPerRow * Math.Max(1, VisibleRows - 1)); e.Handled = true; return;
            case Key.Escape: pendingNibble = -1; InvalidateVisual(); e.Handled = true; return;
        }
        if (dbg is not null && dbg.Paused && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0)
        {
            int digit = HexDigit(e.Key);
            if (digit >= 0)
            {
                ushort address = (ushort)CursorAddress;
                byte old = dbg.PeekRegion(Region, CursorOffset) ?? 0;
                byte value = pendingNibble < 0 ? (byte)((digit << 4) | (old & 0x0F)) : (byte)((pendingNibble << 4) | digit);
                bool ok = Region is MemoryRegion.Cpu or MemoryRegion.Ram or MemoryRegion.StackRam ? dbg.Poke(address, value) : false;
                if (ok)
                {
                    if (pendingNibble < 0) pendingNibble = digit; else { pendingNibble = -1; MoveCursor(1); }
                    InvalidateVisual(); ViewChanged?.Invoke();
                }
                e.Handled = true; return;
            }
        }
        KeyPressedOnView?.Invoke(e);
    }

    private static int HexDigit(Key k)
    {
        if (k >= Key.D0 && k <= Key.D9) return k - Key.D0;
        if (k >= Key.NumPad0 && k <= Key.NumPad9) return k - Key.NumPad0;
        if (k >= Key.A && k <= Key.F) return 10 + (k - Key.A);
        return -1;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(DebugStyle.Back, null, new Rect(Bounds.Size));
        if (dbg is null) return;
        double cw = metrics.W, lh = metrics.H;
        int size = Size; ushort baseAddr = DaiDebugger.RegionBase(Region);
        var state = dbg.State;
        for (int r = 0; r < VisibleRows + 1; r++)
        {
            int rowOff = TopOffset + r * BytesPerRow;
            if (rowOff >= size) break;
            double y = r * lh;
            context.DrawText(DebugStyle.Make(((baseAddr + rowOff) & 0xFFFF).ToString("X4") + ":", DebugStyle.Address), new Point(0, y));
            for (int c = 0; c < BytesPerRow; c++)
            {
                int off = rowOff + c; if (off >= size) break;
                ushort addr = (ushort)(baseAddr + off);
                byte? v = dbg.PeekRegion(Region, off);
                bool changed = snapshot is not null && off < snapshotSize && v is { } vv && snapshot[off] != vv;
                double x = HexX(c);
                if (Region == MemoryRegion.Cpu && dbg.Watchpoints.Any(w => w.Enabled && w.Covers(addr)))
                    context.DrawRectangle(DebugStyle.WatchRange, null, new Rect(x - 1, y, cw * 2 + 2, lh));
                if (off == CursorOffset)
                {
                    context.DrawRectangle(DebugStyle.CursorRow, new Pen(DebugStyle.Label, 1), new Rect(x - 1, y, cw * 2 + 2, lh));
                    context.DrawRectangle(DebugStyle.CursorRow, null, new Rect(AsciiX + c * cw, y, cw, lh));
                }
                if (Region == MemoryRegion.Cpu && (addr == state.Pc)) context.DrawRectangle(null, new Pen(DebugStyle.Return, 1.2), new Rect(x - 1, y + 1, cw * 2 + 2, lh - 2));
                string hex = v is { } b ? b.ToString("X2") : "--";
                if (off == CursorOffset && pendingNibble >= 0) hex = pendingNibble.ToString("X") + "_";
                context.DrawText(DebugStyle.Make(hex, changed ? DebugStyle.Changed : DebugStyle.Text, changed), new Point(x, y));
                char ch = v is >= 32 and < 127 ? (char)v!.Value : '.';
                context.DrawText(DebugStyle.Make(ch.ToString(), changed ? DebugStyle.Changed : DebugStyle.Gray), new Point(AsciiX + c * cw, y));
            }
        }
    }

    /// <summary>The bytes at the cursor as text, for copying ("3E 2A 06 01 ...").</summary>
    public string CursorBytesText(int count = 16)
    {
        if (dbg is null) return "";
        var parts = new List<string>();
        for (int i = 0; i < count && CursorOffset + i < Size; i++) parts.Add((dbg.PeekRegion(Region, CursorOffset + i) ?? 0xFF).ToString("X2"));
        return string.Join(" ", parts);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 620 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 200 : availableSize.Height);
}
