using System.Text;

namespace DAI.Emulator.Core;

public enum StopReason { None, UserBreak, Step, Breakpoint, Watchpoint, Target, Halt, Interrupt, Error, Reset }

/// <summary>Why the debugger stopped the machine, for the status line.</summary>
public sealed record StopInfo(StopReason Reason, string Message, ushort Pc);

/// <summary>A breakpoint on an instruction address, optionally with a condition, an ignore count, or a message instead of stopping.</summary>
public sealed class Breakpoint
{
    public int Id { get; internal set; }
    public ushort Address { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Condition { get; internal set; }
    internal DebugExpression? Expr;
    /// <summary>The breakpoint stops only after it was reached this many times (with its condition true).</summary>
    public int IgnoreCount { get; set; }
    public int HitCount { get; internal set; }
    /// <summary>Removed when it stops the machine ("run to here").</summary>
    public bool Temporary { get; set; }
    /// <summary>Instead of stopping: write this message to the debugger output (with {expression} parts) and go on.</summary>
    public string? Message { get; set; }
}

[Flags] public enum WatchKind { Read = 1, Write = 2, ReadWrite = 3 }

/// <summary>Stops the machine when the CPU reads or writes a memory range.</summary>
public sealed class Watchpoint
{
    public int Id { get; internal set; }
    public ushort Start { get; set; }
    public int Length { get; set; } = 1;
    public WatchKind Kind { get; set; } = WatchKind.Write;
    public bool Enabled { get; set; } = true;
    public string? Condition { get; internal set; }
    internal DebugExpression? Expr;
    public int HitCount { get; internal set; }
    public bool Covers(ushort a) => a >= Start && a < Start + Length;
}

/// <summary>An expression shown in the watch window.</summary>
public sealed class WatchExpression
{
    public int Id { get; internal set; }
    public string Text { get; internal set; } = "";
    internal DebugExpression? Expr;
}

/// <summary>One executed instruction in the history: where it was and the registers before it ran.</summary>
public struct TraceEntry
{
    public ushort Pc, Sp; public byte A, F, B, C, D, E, H, L; public byte Op0, Op1, Op2; public long Cycle;
    public ushort BC => (ushort)((B << 8) | C);
    public ushort DE => (ushort)((D << 8) | E);
    public ushort HL => (ushort)((H << 8) | L);
}

/// <summary>A routine that is running: where it was called from, where it returns to.</summary>
public sealed record CallFrame(ushort CallerPc, ushort Target, ushort ReturnAddress, ushort Sp, bool IsInterrupt);

public enum MemoryRegion { Cpu, Ram, FixedRom, RomBank0, RomBank1, RomBank2, RomBank3, StackRam }

public readonly record struct CpuState(byte A, byte B, byte C, byte D, byte E, byte H, byte L, ushort Pc, ushort Sp, byte Flags,
    bool Z, bool S, bool P, bool Cy, bool Ac, bool InterruptsEnabled, bool Halted, long Cycles, long Frame);

/// <summary>
/// A debugger for the emulated DAI, in the spirit of the MAME debugger: breakpoints and watchpoints (with conditions),
/// stepping (into, over, out, run to cursor), instruction history, call stack, symbols, memory access and a command line.
/// The emulator's main loop calls <see cref="Run"/> instead of running the CPU itself; with nothing to debug that costs nothing.
/// </summary>
public sealed class DaiDebugger : IBusWatch, IDebugContext
{
    private readonly DaiMachine machine;
    private Intel8080 cpu => machine.Cpu;
    public DebugSymbols Symbols { get; } = new();
    public HexStyle HexStyle { get; set; } = HexStyle.Intel;

    private readonly List<Breakpoint> breakpoints = new();
    private readonly List<Watchpoint> watchpoints = new();
    private readonly List<WatchExpression> watches = new();
    private readonly bool[] bpMap = new bool[65536];
    private readonly bool[] executed = new bool[65536];
    private int nextId = 1;

    public IReadOnlyList<Breakpoint> Breakpoints => breakpoints;
    public IReadOnlyList<Watchpoint> Watchpoints => watchpoints;
    public IReadOnlyList<WatchExpression> Watches => watches;

    public DaiDebugger(DaiMachine machine)
    {
        this.machine = machine;
        history = new TraceEntry[HistoryCapacity];
        machine.Resetted += OnMachineReset;
    }

    // ================= state =================
    private bool running = true;
    /// <summary>True while the machine runs; false while the debugger holds it.</summary>
    public bool Running => running;
    public bool Paused => !running;
    /// <summary>The debugger window is open: history, call stack and coverage are kept up to date.</summary>
    public bool Attached { get; set; }
    public StopInfo LastStop { get; private set; } = new(StopReason.None, "", 0);
    public long InstructionCount { get; private set; }
    /// <summary>Stop when an interrupt is accepted (before its first instruction).</summary>
    public bool BreakOnInterrupt { get; set; }
    /// <summary>Stop when a HLT is executed.</summary>
    public bool BreakOnHalt { get; set; }
    /// <summary>Raised each time the machine stops (on the thread that runs the machine).</summary>
    public event Action<StopInfo>? Stopped;
    /// <summary>Raised when the debugger lets the machine run again.</summary>
    public event Action? Resumed;
    /// <summary>Raised when a command wants the machine to run (the host starts its timer if the DAI was stopped).</summary>
    public event Action? RunRequested;
    /// <summary>Raised when breakpoints, watchpoints, watches or symbols change.</summary>
    public event Action? ListsChanged;

    private bool NeedsDebugLoop => Attached || breakpointsActive > 0 || watchpointsActive > 0 || goal.Kind != GoalKind.None || BreakOnInterrupt || BreakOnHalt || traceWriter is not null;
    private int breakpointsActive, watchpointsActive;

    // ================= output console =================
    private readonly List<string> output = new();
    public IReadOnlyList<string> Output => output;
    public event Action<string>? OutputAdded;
    public void Print(string line)
    {
        output.Add(line); if (output.Count > 5000) output.RemoveRange(0, 1000);
        OutputAdded?.Invoke(line);
    }
    public void ClearOutput() { output.Clear(); OutputAdded?.Invoke(""); }

    // ================= memory and registers =================
    /// <summary>What the CPU would read at an address, without side effects; null for a device register that cannot be read safely.</summary>
    public byte? Peek(ushort address) => machine.Bus.PeekByte(address);
    private byte PeekOrFf(ushort a) => machine.Bus.PeekByte(a) ?? 0xFF;
    public byte? PeekRegion(MemoryRegion region, int offset)
    {
        switch (region)
        {
            case MemoryRegion.Cpu: return Peek((ushort)offset);
            case MemoryRegion.Ram: return offset < 0xC000 ? machine.Bus.PeekRam((ushort)offset) : null;
            case MemoryRegion.FixedRom: return offset < 0x2000 ? machine.Bus.PeekFixedRom(offset) : null;
            case MemoryRegion.StackRam: return offset < 0x100 ? machine.Bus.PeekByte((ushort)(0xF800 + offset)) : null;
            default: return offset < 0x1000 ? machine.Bus.PeekRomBank(region - MemoryRegion.RomBank0, offset) : null;
        }
    }
    public static int RegionSize(MemoryRegion r) => r switch { MemoryRegion.Cpu => 0x10000, MemoryRegion.Ram => 0xC000, MemoryRegion.FixedRom => 0x2000, MemoryRegion.StackRam => 0x100, _ => 0x1000 };
    public static string RegionName(MemoryRegion r) => r switch
    {
        MemoryRegion.Cpu => "CPU-adresruimte", MemoryRegion.Ram => "RAM", MemoryRegion.FixedRom => "ROM C000-DFFF",
        MemoryRegion.StackRam => "Stack-RAM F800-F8FF", _ => "ROM-bank " + (r - MemoryRegion.RomBank0) + " (E000-EFFF)",
    };
    public static ushort RegionBase(MemoryRegion r) => r switch { MemoryRegion.FixedRom => 0xC000, MemoryRegion.StackRam => 0xF800, MemoryRegion.RomBank0 or MemoryRegion.RomBank1 or MemoryRegion.RomBank2 or MemoryRegion.RomBank3 => 0xE000, _ => 0 };

    /// <summary>Writes a byte to RAM (debugger edit). False for ROM and devices.</summary>
    public bool Poke(ushort address, byte value) => machine.Bus.PokeRam(address, value);

    public CpuState State => new(cpu.A, cpu.B, cpu.C, cpu.D, cpu.E, cpu.H, cpu.L, cpu.PC, cpu.SP, FlagsByte(),
        cpu.Z, cpu.S, cpu.P, cpu.CY, cpu.AC, cpu.InterruptsEnabled, cpu.Halted, machine.Clock.TotalCycles, machine.Clock.FrameCount);
    private byte FlagsByte() => (byte)((cpu.S ? 128 : 0) | (cpu.Z ? 64 : 0) | (cpu.AC ? 16 : 0) | (cpu.P ? 4 : 0) | 2 | (cpu.CY ? 1 : 0));

    /// <summary>Sets a register or flag by name (a b c d e h l f bc de hl sp pc, z s p cy ac, ie). Only while the machine is stopped it is safe; the call works any time.</summary>
    public bool SetRegister(string name, int value)
    {
        byte b = (byte)value; ushort w = (ushort)value;
        switch (name.ToLowerInvariant())
        {
            case "a": cpu.A = b; break; case "b": cpu.B = b; break; case "c": cpu.C = b; break;
            case "d": cpu.D = b; break; case "e": cpu.E = b; break; case "h": cpu.H = b; break; case "l": cpu.L = b; break;
            case "bc": cpu.B = (byte)(w >> 8); cpu.C = (byte)w; break;
            case "de": cpu.D = (byte)(w >> 8); cpu.E = (byte)w; break;
            case "hl": cpu.HL = w; break;
            case "sp": cpu.SP = w; break;
            case "pc": cpu.PC = w; cpu.Halted = false; skipBreakpointOnce = true; break;
            case "f": cpu.S = (b & 128) != 0; cpu.Z = (b & 64) != 0; cpu.AC = (b & 16) != 0; cpu.P = (b & 4) != 0; cpu.CY = (b & 1) != 0; break;
            case "z": cpu.Z = value != 0; break; case "s": cpu.S = value != 0; break; case "p": cpu.P = value != 0; break;
            case "cy": cpu.CY = value != 0; break; case "ac": cpu.AC = value != 0; break;
            case "ie": cpu.InterruptsEnabled = value != 0; break;
            default: return false;
        }
        return true;
    }

    // ================= expressions =================
    private long evalAddr, evalValue, evalOld;
    bool IDebugContext.TryGetVariable(string name, out long value)
    {
        value = 0;
        switch (name.ToLowerInvariant())
        {
            case "a": value = cpu.A; return true; case "b": value = cpu.B; return true; case "c": value = cpu.C; return true;
            case "d": value = cpu.D; return true; case "e": value = cpu.E; return true; case "h": value = cpu.H; return true; case "l": value = cpu.L; return true;
            case "bc": value = (cpu.B << 8) | cpu.C; return true; case "de": value = (cpu.D << 8) | cpu.E; return true; case "hl": value = cpu.HL; return true;
            case "sp": value = cpu.SP; return true; case "pc": value = cpu.PC; return true;
            case "psw": value = (cpu.A << 8) | FlagsByte(); return true; case "f": value = FlagsByte(); return true;
            case "z": value = cpu.Z ? 1 : 0; return true; case "s": value = cpu.S ? 1 : 0; return true; case "p": value = cpu.P ? 1 : 0; return true;
            case "cy": value = cpu.CY ? 1 : 0; return true; case "ac": value = cpu.AC ? 1 : 0; return true;
            case "ie": value = cpu.InterruptsEnabled ? 1 : 0; return true;
            case "cycles": value = machine.Clock.TotalCycles; return true; case "frame": value = machine.Clock.FrameCount; return true;
            case "addr": value = evalAddr; return true; case "value": value = evalValue; return true; case "old": value = evalOld; return true;
            case "rom": value = machine.Bus.SelectedRomBank; return true;
        }
        return false;
    }
    byte IDebugContext.ReadByte(ushort address) => PeekOrFf(address);
    bool IDebugContext.TrySymbol(string name, out ushort address) => Symbols.TryGet(name, out address);

    /// <summary>Parses an expression with the debugger's registers and labels (see <see cref="DebugExpression"/>).</summary>
    public DebugExpression Parse(string text) => DebugExpression.Parse(text, this);
    public long Evaluate(string text) => Parse(text).Evaluate(this);

    // ================= breakpoints =================
    public Breakpoint AddBreakpoint(ushort address, string? condition = null, bool temporary = false, string? message = null, int ignore = 0)
    {
        var bp = new Breakpoint { Id = nextId++, Address = address, Temporary = temporary, Message = message, IgnoreCount = ignore };
        if (!string.IsNullOrWhiteSpace(condition)) { bp.Expr = Parse(condition); bp.Condition = condition.Trim(); }
        breakpoints.Add(bp); RebuildBreakpoints(); return bp;
    }
    public Breakpoint? BreakpointAt(ushort address) => breakpoints.FirstOrDefault(b => b.Address == address);
    public bool RemoveBreakpoint(int id) { var b = breakpoints.FirstOrDefault(x => x.Id == id); if (b is null) return false; breakpoints.Remove(b); RebuildBreakpoints(); return true; }
    public void ClearBreakpoints() { breakpoints.Clear(); RebuildBreakpoints(); }
    /// <summary>F9: removes the breakpoint at the address, or sets one. Returns true when one was set.</summary>
    public bool ToggleBreakpoint(ushort address)
    {
        var old = breakpoints.Where(b => b.Address == address && !b.Temporary).ToList();
        if (old.Count > 0) { foreach (var b in old) breakpoints.Remove(b); RebuildBreakpoints(); return false; }
        AddBreakpoint(address); return true;
    }
    public void SetBreakpointEnabled(int id, bool enabled) { var b = breakpoints.FirstOrDefault(x => x.Id == id); if (b is not null) { b.Enabled = enabled; RebuildBreakpoints(); } }
    public void SetBreakpointCondition(int id, string? condition)
    {
        var b = breakpoints.FirstOrDefault(x => x.Id == id); if (b is null) return;
        if (string.IsNullOrWhiteSpace(condition)) { b.Expr = null; b.Condition = null; } else { b.Expr = Parse(condition); b.Condition = condition.Trim(); }
        ListsChanged?.Invoke();
    }
    private void RebuildBreakpoints()
    {
        Array.Clear(bpMap); breakpointsActive = 0;
        foreach (var b in breakpoints) if (b.Enabled) { bpMap[b.Address] = true; breakpointsActive++; }
        ListsChanged?.Invoke();
    }
    public bool HasBreakpointAt(ushort address) => bpMap[address];
    public bool IsBreakpointEnabledAt(ushort address) => bpMap[address];

    // ================= watchpoints =================
    public Watchpoint AddWatchpoint(ushort start, int length = 1, WatchKind kind = WatchKind.Write, string? condition = null)
    {
        var w = new Watchpoint { Id = nextId++, Start = start, Length = Math.Max(1, Math.Min(length, 0x10000 - start)), Kind = kind };
        if (!string.IsNullOrWhiteSpace(condition)) { w.Expr = Parse(condition); w.Condition = condition.Trim(); }
        watchpoints.Add(w); RebuildWatchpoints(); return w;
    }
    public bool RemoveWatchpoint(int id) { var w = watchpoints.FirstOrDefault(x => x.Id == id); if (w is null) return false; watchpoints.Remove(w); RebuildWatchpoints(); return true; }
    public void ClearWatchpoints() { watchpoints.Clear(); RebuildWatchpoints(); }
    public void SetWatchpointEnabled(int id, bool enabled) { var w = watchpoints.FirstOrDefault(x => x.Id == id); if (w is not null) { w.Enabled = enabled; RebuildWatchpoints(); } }
    private void RebuildWatchpoints()
    {
        watchpointsActive = watchpoints.Count(w => w.Enabled);
        machine.Bus.Watch = watchpointsActive > 0 ? this : null;
        ListsChanged?.Invoke();
    }

    private string? watchHit; private ushort fetchStart; private int fetchLen;
    void IBusWatch.OnRead(ushort address, byte value)
    {
        if ((ushort)(address - fetchStart) < fetchLen) return;                   // the instruction's own bytes are fetches, not data reads
        foreach (var w in watchpoints)
            if (w.Enabled && (w.Kind & WatchKind.Read) != 0 && w.Covers(address) && WatchCondition(w, address, value, value))
            { watchHit ??= $"Watchpoint {w.Id}: lezen van {address:X4} = {value:X2} (PC {fetchStart:X4})"; }
    }
    void IBusWatch.OnWrite(ushort address, byte oldValue, byte value)
    {
        foreach (var w in watchpoints)
            if (w.Enabled && (w.Kind & WatchKind.Write) != 0 && w.Covers(address) && WatchCondition(w, address, value, oldValue))
            { watchHit ??= $"Watchpoint {w.Id}: schrijven naar {address:X4}: {oldValue:X2} -> {value:X2} (PC {fetchStart:X4})"; }
    }
    private bool WatchCondition(Watchpoint w, ushort address, byte value, byte old)
    {
        evalAddr = address; evalValue = value; evalOld = old;
        try { if (w.Expr is not null && !w.Expr.EvaluateBool(this)) return false; }
        catch (DebugExpressionException ex) { watchHit ??= $"Watchpoint {w.Id}: fout in voorwaarde: {ex.Message}"; }
        w.HitCount++; return true;
    }

    // ================= watch expressions =================
    public WatchExpression AddWatchExpression(string text) { var w = new WatchExpression { Id = nextId++, Text = text.Trim(), Expr = Parse(text) }; watches.Add(w); ListsChanged?.Invoke(); return w; }
    public bool RemoveWatchExpression(int id) { var w = watches.FirstOrDefault(x => x.Id == id); if (w is null) return false; watches.Remove(w); ListsChanged?.Invoke(); return true; }
    public void ClearWatchExpressions() { watches.Clear(); ListsChanged?.Invoke(); }
    /// <summary>The current value of a watch expression, as "1A2B (6699)", or the error.</summary>
    public string Format(WatchExpression w)
    {
        try { long v = w.Expr!.Evaluate(this); return FormatValue(v); }
        catch (DebugExpressionException ex) { return "? " + ex.Message; }
    }
    public static string FormatValue(long v) => v is >= 0 and <= 0xFF ? $"{v:X2} ({v})" : v is >= 0 and <= 0xFFFF ? $"{v:X4} ({v})" : v.ToString();

    // ================= history, coverage, call stack =================
    public const int HistoryCapacity = 100_000;
    private TraceEntry[] history;
    private int historyHead, historyCount;
    /// <summary>Keep the last <see cref="HistoryCapacity"/> instructions (turned on while the debugger window is open).</summary>
    public bool RecordHistory { get; set; } = true;
    public int HistoryLength => historyCount;
    /// <summary>The n-th most recent executed instruction (0 = the last one).</summary>
    public TraceEntry HistoryAt(int back) => history[(historyHead - 1 - back + 2 * HistoryCapacity) % HistoryCapacity];
    public void ClearHistory() { historyHead = historyCount = 0; }
    /// <summary>True when an instruction at this address has been executed since the debugger was created (helps to tell code from data).</summary>
    public bool IsKnownCode(ushort address) => executed[address];
    public void ClearCoverage() => Array.Clear(executed);

    private readonly List<CallFrame> callStack = new();
    /// <summary>The routines that are running now, outermost first. A frame whose return address has been popped off the stack (the program left the routine without RET) is dropped.</summary>
    public IReadOnlyList<CallFrame> CallStack { get { Prune(); return callStack; } }
    private void Prune() { while (callStack.Count > 0 && callStack[^1].Sp < cpu.SP) callStack.RemoveAt(callStack.Count - 1); }

    private void OnMachineReset()
    {
        callStack.Clear(); ClearHistory(); goal = default; overWait = false; skipBreakpointOnce = false;
        // The debugger keeps its pause state over a reset: the new start (0000) can then be stepped through.
        if (!running) Stopped?.Invoke(LastStop = new StopInfo(StopReason.Reset, "Machine gereset", cpu.PC));
    }

    // ================= run control =================
    private enum GoalKind { None, StepInto, StepOver, StepOut, RunTo, Frame, Cycles, Instructions, Interrupt }
    private struct Goal { public GoalKind Kind; public ushort Pc; public ushort Sp; public long Count; }
    private Goal goal;
    private bool overWait; private ushort overPc, overSp;
    private bool skipBreakpointOnce;
    private bool stepStartedNow;

    /// <summary>Lets the machine run (F5).</summary>
    public void Go() => Begin(default);
    /// <summary>Stops the machine (F6).</summary>
    public void Break() { if (running) Stop(StopReason.UserBreak, "Onderbroken door gebruiker"); }
    /// <summary>One instruction (F11). An interrupt that is waiting is accepted first and counts as the step.</summary>
    public void StepInto() => Begin(new Goal { Kind = GoalKind.StepInto });
    /// <summary>One instruction, but a CALL or RST runs to its return (F10).</summary>
    public void StepOver() => Begin(new Goal { Kind = GoalKind.StepOver });
    /// <summary>Runs until the current routine returns (Shift+F11).</summary>
    public void StepOut() => Begin(new Goal { Kind = GoalKind.StepOut, Sp = cpu.SP });
    /// <summary>Runs until the PC reaches an address (Ctrl+F10).</summary>
    public void RunTo(ushort address) => Begin(new Goal { Kind = GoalKind.RunTo, Pc = address });
    public void StepInstructions(int count) => Begin(new Goal { Kind = GoalKind.Instructions, Count = Math.Max(1, count) });
    /// <summary>Runs one video frame (20 ms of DAI time).</summary>
    public void StepFrame() => Begin(new Goal { Kind = GoalKind.Frame, Count = machine.Clock.FrameCount });
    public void RunCycles(long cycles) => Begin(new Goal { Kind = GoalKind.Cycles, Count = machine.Clock.TotalCycles + Math.Max(1, cycles) });
    /// <summary>Runs until the CPU accepts the next interrupt.</summary>
    public void RunToInterrupt() => Begin(new Goal { Kind = GoalKind.Interrupt, Count = cpu.InterruptCount });

    private void Begin(Goal g)
    {
        goal = g; overWait = false; stepStartedNow = true;
        if (!running) { running = true; skipBreakpointOnce = true; Resumed?.Invoke(); }
        else skipBreakpointOnce = true;
        RunRequested?.Invoke();
        // A step is executed at once, so the window shows the result immediately; a longer goal goes on with the host's timer.
        if (g.Kind != GoalKind.None) Pump(20000);
    }

    private void Stop(StopReason reason, string message)
    {
        running = false; goal = default; overWait = false;
        LastStop = new StopInfo(reason, message, cpu.PC);
        Stopped?.Invoke(LastStop);
    }

    /// <summary>Runs the machine for (about) the given number of CPU cycles; the host calls this once per video frame.
    /// Returns the cycles that were run (0 while the machine is stopped).</summary>
    public int Run(int cycles)
    {
        if (!running) return 0;
        long start = machine.Clock.TotalCycles, end = start + cycles;
        if (!NeedsDebugLoop)
        {
            while (machine.Clock.TotalCycles < end) if (machine.Step() == 0) break;      // HLT with interrupts off: nothing more happens
            return (int)(machine.Clock.TotalCycles - start);
        }
        Pump(cycles);
        return (int)(machine.Clock.TotalCycles - start);
    }

    private void Pump(int cycles)
    {
        long end = machine.Clock.TotalCycles + cycles;
        while (running && machine.Clock.TotalCycles < end) if (!DebugStep()) break;
    }

    private static InstructionKind Classify(byte op)
    {
        if ((op & 0xC7) == 0xC7) return InstructionKind.Restart;
        if ((op & 0xC7) == 0xC0) return InstructionKind.ConditionalReturn;
        if ((op & 0xC7) == 0xC2) return InstructionKind.ConditionalJump;
        if ((op & 0xC7) == 0xC4) return InstructionKind.ConditionalCall;
        switch (op)
        {
            case 0xC3: case 0xCB: return InstructionKind.Jump;
            case 0xC9: case 0xD9: return InstructionKind.Return;
            case 0xCD: case 0xDD: case 0xED: case 0xFD: return InstructionKind.Call;
            case 0xE9: return InstructionKind.JumpHL;
            case 0x76: return InstructionKind.Halt;
        }
        return InstructionKind.Normal;
    }

    /// <summary>Runs one instruction with all the debugger's checks. False when the machine stopped or cannot go on.</summary>
    private bool DebugStep()
    {
        // 1. an interrupt that is accepted now: the handler's first instruction has not run yet
        long irqs = cpu.InterruptCount; ushort pcBefore = cpu.PC;
        machine.PollInterrupts();
        if (cpu.InterruptCount != irqs)
        {
            PushFrame(new CallFrame(pcBefore, cpu.PC, pcBefore, cpu.SP, true));
            if (BreakOnInterrupt || goal.Kind is GoalKind.StepInto || (goal.Kind == GoalKind.Interrupt && cpu.InterruptCount != goal.Count))
            { Stop(StopReason.Interrupt, $"Interrupt: sprong naar {cpu.PC:X4} (teruggekeerd adres {pcBefore:X4})"); return false; }
        }
        ushort pc = cpu.PC;
        if (cpu.Halted && !cpu.InterruptsEnabled) { Stop(StopReason.Halt, $"HLT: de CPU staat stil op {pc:X4} (interrupts staan uit)"); return false; }

        // 2. goals that stop before the instruction runs
        if (overWait && pc == overPc && cpu.SP == overSp) { Stop(StopReason.Step, $"Klaar met stap over ({pc:X4})"); return false; }
        if (goal.Kind == GoalKind.RunTo && pc == goal.Pc && !stepStartedNow) { Stop(StopReason.Target, $"Doeladres {pc:X4} bereikt"); return false; }
        if (goal.Kind == GoalKind.Frame && machine.Clock.FrameCount != goal.Count) { Stop(StopReason.Step, "Frame klaar"); return false; }
        if (goal.Kind == GoalKind.Cycles && machine.Clock.TotalCycles >= goal.Count) { Stop(StopReason.Step, "Cycli klaar"); return false; }

        // 3. breakpoints
        if (bpMap[pc] && !skipBreakpointOnce && HitBreakpoint(pc)) return false;
        skipBreakpointOnce = false; stepStartedNow = false;

        // 4. run the instruction
        byte op = PeekOrFf(pc);
        var kind = Classify(op);
        int len = Disassembler.Length(op);
        if (RecordHistory || Attached || traceWriter is not null) Record(pc, op);
        executed[pc] = true;
        ushort spPre = cpu.SP;
        fetchStart = pc; fetchLen = len; watchHit = null;
        int cycles;
        try { cycles = machine.StepInstruction(); }
        catch (NotSupportedException ex) { Stop(StopReason.Error, ex.Message); return false; }
        InstructionCount++;
        if (cycles == 0) { Stop(StopReason.Halt, $"HLT op {pc:X4} met interrupts uit: de CPU staat stil"); return false; }
        if (traceWriter is not null) WriteTrace(pc, op);

        // 5. call stack
        ushort next = (ushort)(pc + len);
        bool isCallKind = kind is InstructionKind.Call or InstructionKind.ConditionalCall or InstructionKind.Restart;
        bool callTaken = isCallKind && cpu.SP == (ushort)(spPre - 2);
        if (callTaken) PushFrame(new CallFrame(pc, cpu.PC, next, cpu.SP, false));
        bool isRetKind = kind is InstructionKind.Return or InstructionKind.ConditionalReturn;
        bool returned = isRetKind && cpu.SP == (ushort)(spPre + 2);
        if (returned) PopFrame(cpu.PC);

        // 6. watchpoints and options
        if (watchHit is not null) { var m = watchHit; watchHit = null; Stop(StopReason.Watchpoint, m); return false; }
        if (BreakOnHalt && kind == InstructionKind.Halt) { Stop(StopReason.Halt, $"HLT op {pc:X4}"); return false; }

        // 7. goals that are decided after the instruction
        switch (goal.Kind)
        {
            case GoalKind.StepInto: Stop(StopReason.Step, ""); return false;
            case GoalKind.Instructions: if (--goal.Count <= 0) { Stop(StopReason.Step, ""); return false; } break;
            case GoalKind.StepOver:
                if (callTaken && !overWait) { overWait = true; overPc = next; overSp = spPre; }
                else if (!overWait) { Stop(StopReason.Step, ""); return false; }
                break;
            case GoalKind.StepOut:
                if (returned && cpu.SP > goal.Sp) { Stop(StopReason.Step, "Teruggekeerd uit de routine"); return false; }
                break;
        }
        return true;
    }

    private bool HitBreakpoint(ushort pc)
    {
        Breakpoint? stop = null;
        foreach (var b in breakpoints.ToArray())
        {
            if (!b.Enabled || b.Address != pc) continue;
            try { if (b.Expr is not null && !b.Expr.EvaluateBool(this)) continue; }
            catch (DebugExpressionException ex) { Stop(StopReason.Error, $"Breakpoint {b.Id}: fout in voorwaarde: {ex.Message}"); return true; }
            b.HitCount++;
            if (b.HitCount <= b.IgnoreCount) continue;
            if (b.Message is not null) { Print(FormatMessage(b.Message, pc)); continue; }
            stop ??= b;
        }
        if (stop is null) return false;
        if (stop.Temporary) { breakpoints.Remove(stop); RebuildBreakpoints(); }
        Stop(StopReason.Breakpoint, stop.Temporary ? $"Gestopt op {pc:X4}" : $"Breakpoint {stop.Id} op {pc:X4}" + (stop.Condition is null ? "" : " (" + stop.Condition + ")"));
        return true;
    }

    private string FormatMessage(string template, ushort pc)
    {
        var sb = new StringBuilder($"[{pc:X4}] ");
        int i = 0;
        while (i < template.Length)
        {
            if (template[i] == '{')
            {
                int j = template.IndexOf('}', i);
                if (j > i) { try { sb.Append(FormatValue(Evaluate(template[(i + 1)..j]))); } catch (DebugExpressionException ex) { sb.Append('?').Append(ex.Message); } i = j + 1; continue; }
            }
            sb.Append(template[i++]);
        }
        return sb.ToString();
    }

    private void Record(ushort pc, byte op)
    {
        ref var e = ref history[historyHead];
        e.Pc = pc; e.Sp = cpu.SP; e.A = cpu.A; e.F = FlagsByte(); e.B = cpu.B; e.C = cpu.C; e.D = cpu.D; e.E = cpu.E; e.H = cpu.H; e.L = cpu.L;
        e.Op0 = op; e.Op1 = PeekOrFf((ushort)(pc + 1)); e.Op2 = PeekOrFf((ushort)(pc + 2)); e.Cycle = machine.Clock.TotalCycles;
        historyHead = (historyHead + 1) % HistoryCapacity; if (historyCount < HistoryCapacity) historyCount++;
    }

    private void PushFrame(CallFrame f) { while (callStack.Count > 0 && callStack[^1].Sp <= f.Sp) callStack.RemoveAt(callStack.Count - 1); callStack.Add(f); if (callStack.Count > 512) callStack.RemoveAt(0); }
    private void PopFrame(ushort pc)
    {
        for (int i = callStack.Count - 1; i >= 0; i--)
            if (callStack[i].ReturnAddress == pc) { callStack.RemoveRange(i, callStack.Count - i); return; }
        // A RET that does not go back to a known caller (the program plays with the stack): the stack is left alone.
    }

    // ================= trace to file =================
    private StreamWriter? traceWriter;
    public bool TracingToFile => traceWriter is not null;
    public void StartTrace(string path) { StopTrace(); traceWriter = new StreamWriter(path, false, new UTF8Encoding(false)); }
    public void StopTrace() { traceWriter?.Dispose(); traceWriter = null; }
    private void WriteTrace(ushort pc, byte op)
    {
        var e = history[(historyHead - 1 + HistoryCapacity) % HistoryCapacity];
        if (e.Pc == pc) traceWriter!.WriteLine(FormatTrace(e));
    }

    // ================= disassembly helpers for the window and the commands =================
    private string? SymbolOf(ushort a) => Symbols.NameAt(a);
    public Instruction Disassemble(ushort address) => Disassembler.Decode(PeekOrFf, address, SymbolOf, HexStyle, cpu.Is8085);
    public Instruction DisassembleRaw(Func<ushort, byte> read, ushort address) => Disassembler.Decode(read, address, SymbolOf, HexStyle, cpu.Is8085);
    public string HexBytes(Instruction i) => Disassembler.HexBytes(PeekOrFf, i.Address, i.Length);
    public ushort StepBack(ushort address, int lines) => Disassembler.StepBack(PeekOrFf, address, lines, IsKnownCode);
    /// <summary>The next lines of disassembly from an address.</summary>
    public List<Instruction> DisassembleLines(ushort address, int count)
    {
        var list = new List<Instruction>(count); int a = address;
        for (int i = 0; i < count && a <= 0xFFFF; i++) { var ins = Disassemble((ushort)a); list.Add(ins); a += ins.Length; }
        return list;
    }

    public string FormatTrace(TraceEntry e)
    {
        var ins = Disassembler.Decode(a => (ushort)(a - e.Pc) switch { 0 => e.Op0, 1 => e.Op1, _ => e.Op2 }, e.Pc, SymbolOf, HexStyle, cpu.Is8085);
        return $"{e.Pc:X4}  {ins.Text,-18} A={e.A:X2} BC={e.BC:X4} DE={e.DE:X4} HL={e.HL:X4} SP={e.Sp:X4} F={FlagString(e.F)}";
    }
    public static string FlagString(byte f) => string.Concat((f & 128) != 0 ? 'S' : '-', (f & 64) != 0 ? 'Z' : '-', (f & 16) != 0 ? 'A' : '-', (f & 4) != 0 ? 'P' : '-', (f & 1) != 0 ? 'C' : '-');

    /// <summary>"Run to cursor" and "set next instruction": the PC is moved (the machine must be stopped).</summary>
    public void SetPc(ushort address) { SetRegister("pc", address); }

    // ================= session =================
    /// <summary>Breakpoints, watchpoints, watches and labels as command lines, to save and load again.</summary>
    public string SaveSession()
    {
        var sb = new StringBuilder();
        sb.AppendLine("; DAI debugger-sessie");
        foreach (var b in breakpoints)
        {
            sb.Append("bp ").Append(b.Address.ToString("X4"));
            if (b.Condition is not null) sb.Append(" if ").Append(b.Condition);
            if (b.Message is not null) sb.Append(" log ").Append(b.Message);
            sb.AppendLine();
            if (!b.Enabled) sb.Append("bpoff ").AppendLine(b.Address.ToString("X4"));
        }
        foreach (var w in watchpoints)
        {
            sb.Append("wp ").Append(w.Start.ToString("X4")).Append(',').Append(w.Length.ToString("X")).Append(',').Append(w.Kind == WatchKind.ReadWrite ? "rw" : w.Kind == WatchKind.Read ? "r" : "w");
            if (w.Condition is not null) sb.Append(" if ").Append(w.Condition);
            sb.AppendLine();
        }
        foreach (var w in watches) sb.Append("watch ").AppendLine(w.Text);
        sb.Append(Symbols.ToText());
        return sb.ToString();
    }
}
