using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;

public class DisassemblerTests {
    private static Instruction D(params byte[] bytes) { var m = new byte[8]; bytes.CopyTo(m, 0); return Disassembler.Decode(a => m[a & 7], 0); }
    [Fact] public void BasicMnemonics() {
        Assert.Equal("MVI  A,2Ah", D(0x3E, 0x2A).Text);
        Assert.Equal("JMP  1000h", D(0xC3, 0x00, 0x10).Text);
        Assert.Equal("LXI  B,1234h", D(0x01, 0x34, 0x12).Text);
        Assert.Equal("LXI  SP,0FFFFh", D(0x31, 0xFF, 0xFF).Text);
        Assert.Equal("ANA  L", D(0xA5).Text);
        Assert.Equal("MOV  M,A", D(0x77).Text);
        Assert.Equal("HLT", D(0x76).Text);
        Assert.Equal("RST  7", D(0xFF).Text);
        Assert.Equal("OUT  05h", D(0xD3, 0x05).Text);
        Assert.Equal("CNZ  0200h", D(0xC4, 0x00, 0x02).Text);
        Assert.Equal("PUSH PSW", D(0xF5).Text);
        Assert.Equal("RPO", D(0xE0).Text);
        Assert.Equal("DAD  SP", D(0x39).Text);
        Assert.Equal("CPI  0Ah", D(0xFE, 0x0A).Text);
    }
    [Fact] public void UndocumentedOpcodesAreMarked() {
        Assert.Equal("*NOP", D(0x08).Text); Assert.Equal("*JMP 0010h", D(0xCB, 0x10, 0x00).Text);
        Assert.Equal("*RET", D(0xD9).Text); Assert.Equal("*CALL 0010h", D(0xDD, 0x10, 0x00).Text);
        Assert.Equal("*NOP", D(0x20).Text);
        var rim = Disassembler.Decode(_ => 0x20, 0, null, HexStyle.Intel, true); Assert.Equal("RIM", rim.Text);
    }
    [Fact] public void KindAndTarget() {
        var call = D(0xCD, 0x34, 0x12); Assert.True(call.IsCall); Assert.Equal(0x1234, call.Target); Assert.Equal(3, call.Length);
        Assert.True(D(0xC9).IsReturn); Assert.True(D(0xC8).IsReturn); Assert.Equal(InstructionKind.ConditionalReturn, D(0xC8).Kind);
        Assert.True(D(0xD7).IsCall); Assert.Equal(0x10, D(0xD7).Target);
        Assert.Equal(InstructionKind.JumpHL, D(0xE9).Kind); Assert.Equal(InstructionKind.ConditionalJump, D(0xCA, 1, 0).Kind);
    }
    [Fact] public void SymbolsReplaceAddresses() {
        var i = Disassembler.Decode(a => new byte[] { 0xCD, 0x00, 0x10 }[a], 0, a => a == 0x1000 ? "START" : null);
        Assert.Equal("CALL START", i.Text);
    }
    [Fact] public void Styles() {
        Assert.Equal("MVI  A,$2A", Disassembler.Decode(a => new byte[] { 0x3E, 0x2A }[a], 0, null, HexStyle.Dollar).Text);
        Assert.Equal("MVI  A,0x2A", Disassembler.Decode(a => new byte[] { 0x3E, 0x2A }[a], 0, null, HexStyle.CStyle).Text);
    }
    [Fact] public void LengthMatchesTheCpuForEveryOpcode() {
        for (int op = 0; op < 256; op++) {
            var k = Disassembler.Decode(a => a == 0x1000 ? (byte)op : (byte)0x00, 0x1000).Kind;
            if (k != InstructionKind.Normal || op == 0xD3 || op == 0xDB) continue;       // branches, I/O: checked elsewhere
            var m = new DaiMachine(); m.Bus.Load(0x1000, new byte[] { (byte)op, 0x00, 0x20, 0, 0 });
            m.Cpu.PC = 0x1000; m.Cpu.SP = 0x3000; m.Cpu.Halted = false;
            m.Step();
            Assert.Equal(0x1000 + Disassembler.Length((byte)op), m.Cpu.PC);
        }
    }
    [Fact] public void StepBackFindsTheInstructionStart() {
        // 1000: MVI A,1 / MVI B,2 / LXI H,1234h / NOP / HLT
        var code = new byte[] { 0x3E, 1, 0x06, 2, 0x21, 0x34, 0x12, 0x00, 0x76 };
        byte Read(ushort a) => a >= 0x1000 && a < 0x1000 + code.Length ? code[a - 0x1000] : (byte)0;
        Assert.Equal(0x1002, Disassembler.StepBack(Read, 0x1004, 1));
        Assert.Equal(0x1000, Disassembler.StepBack(Read, 0x1004, 2));
        Assert.Equal(0x1004, Disassembler.StepBack(Read, 0x1007, 1));
        Assert.Equal(0x1000, Disassembler.StepBack(Read, 0x1008, 4));
    }
}

public class ExpressionTests {
    private sealed class Ctx : IDebugContext {
        public Dictionary<string, long> Vars = new() { ["a"] = 0x12, ["hl"] = 0x4000, ["cy"] = 1, ["b"] = 3 };
        public byte[] Mem = new byte[65536]; public Dictionary<string, ushort> Syms = new(StringComparer.OrdinalIgnoreCase) { ["START"] = 0x1000, ["ff"] = 0x2000 };
        public bool TryGetVariable(string n, out long v) => Vars.TryGetValue(n.ToLowerInvariant(), out v);
        public byte ReadByte(ushort a) => Mem[a];
        public bool TrySymbol(string n, out ushort a) => Syms.TryGetValue(n, out a);
    }
    private static long E(string s, Ctx? c = null) { c ??= new Ctx(); return DebugExpression.Parse(s, c).Evaluate(c); }
    [Fact] public void NumbersAreHexByDefault() {
        Assert.Equal(0x1A2B, E("1A2B")); Assert.Equal(0x1A2B, E("1A2Bh")); Assert.Equal(0x1A2B, E("$1A2B")); Assert.Equal(0x1A2B, E("0x1A2B"));
        Assert.Equal(123, E("#123")); Assert.Equal(123, E("123.")); Assert.Equal(0xBEEF, E("beef")); Assert.Equal(65, E("'A'"));
    }
    [Fact] public void RegistersLabelsAndMemory() {
        var c = new Ctx(); c.Mem[0x4000] = 0x77; c.Mem[0x4001] = 0x12;
        Assert.Equal(0x12, E("a", c)); Assert.Equal(0x77, E("[hl]", c)); Assert.Equal(0x1277, E("{hl}", c)); Assert.Equal(0x1000, E("start", c)); Assert.Equal(0x1004, E("START+4", c));
        Assert.Equal(0x2000, E("ff", c));      // a label wins over a hex number
        Assert.Equal(0x1000, E("@start", c));
    }
    [Fact] public void OperatorsAndPrecedence() {
        Assert.Equal(7, E("1+2*3")); Assert.Equal(9, E("(1+2)*3")); Assert.Equal(1, E("a==12 && b<4")); Assert.Equal(0, E("a!=12 || b>5"));
        Assert.Equal(0x10, E("1<<4")); Assert.Equal(0xF0, E("0ff&0f0")); Assert.Equal(0xFF, E("f0|0f")); Assert.Equal(0xFF, E("f0^0f")); Assert.Equal(1, E("!0")); Assert.Equal(-5, E("-5"));
        Assert.Equal(1, E("a>=12")); Assert.Equal(1, E("cy")); Assert.Equal(3, E("a%5"));
    }
    [Fact] public void Errors() {
        Assert.Throws<DebugExpressionException>(() => DebugExpression.Parse("1+"));
        Assert.Throws<DebugExpressionException>(() => DebugExpression.Parse(""));
        Assert.Throws<DebugExpressionException>(() => DebugExpression.Parse("(1"));
        Assert.Throws<DebugExpressionException>(() => E("nietbestaand"));
        Assert.Throws<DebugExpressionException>(() => E("1/0"));
    }
}

public class SymbolTests {
    [Fact] public void ReadsCommonFormats() {
        var s = new DebugSymbols();
        int n = s.LoadText("START 1000\nLOOP EQU 1010h\n; commentaar\nDATA: $2000\n3000 TABLE\nX = 0x4000 ; trailing\nbad line here\n");
        Assert.Equal(5, n);
        Assert.Equal("START", s.NameAt(0x1000)); Assert.Equal("LOOP", s.NameAt(0x1010)); Assert.Equal("DATA", s.NameAt(0x2000));
        Assert.Equal("TABLE", s.NameAt(0x3000)); Assert.Equal("X", s.NameAt(0x4000));
        Assert.True(s.TryGet("loop", out var a)); Assert.Equal(0x1010, a);
    }
    [Fact] public void DescribeGivesOffsets() {
        var s = new DebugSymbols(); s.Set("FOO", 0x1000);
        Assert.Equal("FOO", s.Describe(0x1000)); Assert.Equal("FOO+5", s.Describe(0x1005)); Assert.Null(s.Describe(0x2000));
    }
    [Fact] public void RoundTrip() {
        var s = new DebugSymbols(); s.Set("A1", 0x10); s.SetComment(0x10, "begin");
        var t = new DebugSymbols(); t.LoadSession(s.ToText());
        Assert.Equal("A1", t.NameAt(0x10)); Assert.Equal("begin", t.CommentAt(0x10));
    }
}

public class DebuggerTests {
    private static (DaiMachine M, DaiDebugger D) Make(ushort at, params byte[] code) {
        var m = new DaiMachine(); m.Bus.Load(at, code); m.Cpu.PC = at; m.Cpu.SP = 0x3000;
        var d = new DaiDebugger(m); d.Attached = true; return (m, d);
    }
    // 1000: LXI SP,3000  1003: CALL 1010  1006: MVI A,5  1008: HLT   ...  1010: MVI B,7  1012: INR B  1013: RET
    private static readonly byte[] Prog = {
        0x31, 0x00, 0x30, 0xCD, 0x10, 0x10, 0x3E, 0x05, 0x76, 0, 0, 0, 0, 0, 0, 0,
        0x06, 0x07, 0x04, 0xC9 };
    [Fact] public void BreakpointStopsBeforeTheInstruction() {
        var (m, d) = Make(0x1000, Prog); d.AddBreakpoint(0x1006); d.Go(); d.Run(100000);
        Assert.True(d.Paused); Assert.Equal(StopReason.Breakpoint, d.LastStop.Reason); Assert.Equal(0x1006, m.Cpu.PC); Assert.Equal(0, m.Cpu.A); Assert.Equal(8, m.Cpu.B);
    }
    [Fact] public void GoSkipsTheBreakpointAtThePc() {
        var (m, d) = Make(0x1000, Prog); d.AddBreakpoint(0x1000); d.AddBreakpoint(0x1006);
        d.Run(100000); Assert.Equal(0x1000, m.Cpu.PC);      // stops at once: a breakpoint at the start
        d.Go(); d.Run(100000); Assert.Equal(0x1006, m.Cpu.PC);      // Go steps off the breakpoint at the PC
    }
    [Fact] public void ResumingFromABreakpointDoesNotStopAgainAtOnce() {
        var (m, d) = Make(0x1000, Prog); d.AddBreakpoint(0x1006); d.Run(100000); Assert.Equal(0x1006, m.Cpu.PC);
        d.Go(); d.Run(100000); Assert.Equal(StopReason.Halt, d.LastStop.Reason.Equals(StopReason.Halt) ? StopReason.Halt : d.LastStop.Reason); Assert.Equal(5, m.Cpu.A);
    }
    [Fact] public void ConditionalBreakpoint() {
        // loop: 1000 MVI B,0A  1002 DCR B  1003 JNZ 1002  1006 HLT
        var (m, d) = Make(0x1000, 0x06, 0x0A, 0x05, 0xC2, 0x02, 0x10, 0x76);
        d.AddBreakpoint(0x1003, "b==5"); d.Run(100000);
        Assert.Equal(StopReason.Breakpoint, d.LastStop.Reason); Assert.Equal(5, m.Cpu.B);
    }
    [Fact] public void IgnoreCountAndHitCount() {
        var (m, d) = Make(0x1000, 0x06, 0x0A, 0x05, 0xC2, 0x02, 0x10, 0x76);
        var bp = d.AddBreakpoint(0x1003, null, false, null, 3); d.Run(100000);
        Assert.Equal(6, m.Cpu.B); Assert.Equal(4, bp.HitCount);
    }
    [Fact] public void LogBreakpointDoesNotStop() {
        var (m, d) = Make(0x1000, 0x06, 0x03, 0x05, 0xC2, 0x02, 0x10, 0x76);
        d.AddBreakpoint(0x1003, null, false, "B={b}"); d.Run(100000);
        Assert.Equal(StopReason.Halt, d.LastStop.Reason); Assert.Contains(d.Output, l => l.Contains("B=02"));
    }
    [Fact] public void TemporaryBreakpointRemovesItself() {
        var (m, d) = Make(0x1000, Prog); d.AddBreakpoint(0x1006, null, true); d.Run(100000);
        Assert.Empty(d.Breakpoints);
    }
    [Fact] public void StepIntoAndStepOver() {
        var (m, d) = Make(0x1003, Prog[3..]); m.Bus.Load(0x1000, Prog);
        d.Break(); Assert.True(d.Paused);
        d.StepInto(); Assert.Equal(0x1010, m.Cpu.PC); Assert.Equal(StopReason.Step, d.LastStop.Reason);
        m.Cpu.PC = 0x1003; m.Cpu.SP = 0x3000;
        d.StepOver(); Assert.Equal(0x1006, m.Cpu.PC); Assert.Equal(7 + 1, m.Cpu.B); Assert.Equal(0x3000, m.Cpu.SP);
    }
    [Fact] public void StepOutLeavesTheRoutine() {
        var (m, d) = Make(0x1003, Prog[3..]); m.Bus.Load(0x1000, Prog);
        d.Break(); d.StepInto(); Assert.Equal(0x1010, m.Cpu.PC);
        d.StepInto(); d.StepOut(); Assert.Equal(0x1006, m.Cpu.PC);
    }
    [Fact] public void StepOverANonCallIsAStep() {
        var (m, d) = Make(0x1006, 0x3E, 0x05, 0x76); d.Break(); d.StepOver(); Assert.Equal(0x1008, m.Cpu.PC); Assert.Equal(5, m.Cpu.A);
    }
    [Fact] public void StepOverRunsPastBreakpointsInsideOnlyWhenTheyHit() {
        var (m, d) = Make(0x1003, Prog[3..]); m.Bus.Load(0x1000, Prog);
        d.AddBreakpoint(0x1012); d.Break(); d.StepOver();
        Assert.Equal(StopReason.Breakpoint, d.LastStop.Reason); Assert.Equal(0x1012, m.Cpu.PC);
    }
    [Fact] public void RunToAddress() {
        var (m, d) = Make(0x1000, Prog); d.Break(); d.RunTo(0x1008); Assert.Equal(0x1008, m.Cpu.PC); Assert.Equal(StopReason.Target, d.LastStop.Reason);
    }
    [Fact] public void StepInstructionsCounts() {
        var (m, d) = Make(0x1000, Prog); d.Break(); d.StepInstructions(3); Assert.Equal(0x1012, m.Cpu.PC);
    }
    [Fact] public void StepFrameRunsOneFrame() {
        var (m, d) = Make(0x1000, 0xC3, 0x00, 0x10); d.Break(); long f = m.Clock.FrameCount; d.StepFrame(); d.Run(100000); Assert.Equal(f + 1, m.Clock.FrameCount); Assert.True(d.Paused);
    }
    [Fact] public void WriteWatchpointStopsAfterTheWrite() {
        // MVI A,55 ; STA 8000 ; HLT
        var (m, d) = Make(0x1000, 0x3E, 0x55, 0x32, 0x00, 0x80, 0x76);
        d.AddWatchpoint(0x8000, 1, WatchKind.Write); d.Run(100000);
        Assert.Equal(StopReason.Watchpoint, d.LastStop.Reason); Assert.Equal(0x1005, m.Cpu.PC); Assert.Contains("8000", d.LastStop.Message); Assert.Equal((byte?)0x55, d.Peek(0x8000));
    }
    [Fact] public void WatchpointConditionUsesValue() {
        // MVI A,1 ; STA 8000 ; MVI A,2 ; STA 8000 ; HLT
        var (m, d) = Make(0x1000, 0x3E, 1, 0x32, 0, 0x80, 0x3E, 2, 0x32, 0, 0x80, 0x76);
        d.AddWatchpoint(0x8000, 1, WatchKind.Write, "value==2"); d.Run(100000); Assert.Equal(0x100A, m.Cpu.PC);
    }
    [Fact] public void ReadWatchpointIgnoresInstructionFetch() {
        // watch the address of the code itself: fetches are not data reads
        var (m, d) = Make(0x1000, 0x00, 0x00, 0x3A, 0x00, 0x80, 0x76);
        d.AddWatchpoint(0x1000, 1, WatchKind.Read); d.AddWatchpoint(0x8000, 1, WatchKind.Read); d.Run(100000);
        Assert.Equal(StopReason.Watchpoint, d.LastStop.Reason); Assert.Contains("lezen van 8000", d.LastStop.Message);
    }
    [Fact] public void WatchpointOnARange() {
        var (m, d) = Make(0x1000, 0x21, 0x05, 0x80, 0x36, 0x09, 0x76);     // LXI H,8005 ; MVI M,9
        d.AddWatchpoint(0x8000, 16, WatchKind.ReadWrite); d.Run(100000); Assert.Equal(0x1005, m.Cpu.PC);
    }
    [Fact] public void CallStackFollowsCallsAndReturns() {
        var (m, d) = Make(0x1003, Prog[3..]); m.Bus.Load(0x1000, Prog);
        d.Break(); d.StepInto(); Assert.Single(d.CallStack); Assert.Equal(0x1006, d.CallStack[0].ReturnAddress); Assert.Equal(0x1010, d.CallStack[0].Target);
        d.StepInto(); d.StepInto(); d.StepInto(); Assert.Empty(d.CallStack);
    }
    [Fact] public void HistoryRecordsExecutedInstructions() {
        var (m, d) = Make(0x1000, Prog); d.Run(100000);
        Assert.True(d.HistoryLength >= 6); var last = d.HistoryAt(0); Assert.Equal(0x1008, last.Pc); Assert.Equal(0x76, last.Op0);
        Assert.Equal(0x1006, d.HistoryAt(1).Pc); Assert.Contains("MVI", d.FormatTrace(d.HistoryAt(1)));
    }
    [Fact] public void CoverageMarksExecutedCode() { var (m, d) = Make(0x1000, Prog); d.Run(100000); Assert.True(d.IsKnownCode(0x1003)); Assert.False(d.IsKnownCode(0x1004)); }
    [Fact] public void HaltStopsWhenInterruptsAreOff() {
        var (m, d) = Make(0x1000, 0x76); d.Run(1000); Assert.Equal(StopReason.Halt, d.LastStop.Reason); Assert.True(d.Paused);
    }
    [Fact] public void BreakOnHalt() { var (m, d) = Make(0x1000, 0xFB, 0x76); d.BreakOnHalt = true; d.Run(1000); Assert.Equal(StopReason.Halt, d.LastStop.Reason); }
    [Fact] public void PausedMachineDoesNotRun() { var (m, d) = Make(0x1000, 0x3C, 0xC3, 0, 0x10); d.Break(); long c = m.Clock.TotalCycles; Assert.Equal(0, d.Run(10000)); Assert.Equal(c, m.Clock.TotalCycles); }
    [Fact] public void FastPathRunsWithoutDebugging() {
        var m = new DaiMachine(); m.Bus.Load(0x1000, new byte[] { 0x3C, 0xC3, 0x00, 0x10 }); m.Cpu.PC = 0x1000; var d = new DaiDebugger(m);
        int ran = d.Run(10000); Assert.True(ran >= 10000); Assert.True(d.Running); Assert.Equal(0, d.HistoryLength);
    }
    [Fact] public void RegistersCanBeSet() {
        var (m, d) = Make(0x1000, 0x00); Assert.True(d.SetRegister("hl", 0x1234)); Assert.Equal(0x12, m.Cpu.H); Assert.True(d.SetRegister("bc", 0xABCD)); Assert.Equal(0xAB, m.Cpu.B); Assert.Equal(0xCD, m.Cpu.C);
        Assert.True(d.SetRegister("cy", 1)); Assert.True(m.Cpu.CY); Assert.False(d.SetRegister("xyz", 1)); Assert.Equal(0x1234, (long)d.Evaluate("hl"));
    }
    [Fact] public void PeekHasNoSideEffectsAndPokeWritesRam() {
        var (m, d) = Make(0x1000, 0x00); Assert.True(d.Poke(0x5000, 0x42)); Assert.Equal((byte?)0x42, d.Peek(0x5000)); Assert.False(d.Poke(0xC000, 1));
        Assert.Equal(0x42, (long)d.Evaluate("[5000]"));
    }
    [Fact] public void BadConditionIsRejected() { var (m, d) = Make(0x1000, 0x00); Assert.Throws<DebugExpressionException>(() => d.AddBreakpoint(0x1000, "a ==")); }
    [Fact] public void ToggleBreakpoint() { var (m, d) = Make(0x1000, 0x00); Assert.True(d.ToggleBreakpoint(0x1000)); Assert.True(d.HasBreakpointAt(0x1000)); Assert.False(d.ToggleBreakpoint(0x1000)); Assert.False(d.HasBreakpointAt(0x1000)); }
    [Fact] public void ResetClearsTheCallStackAndKeepsThePause() {
        var (m, d) = Make(0x1003, Prog[3..]); m.Bus.Load(0x1000, Prog); d.Break(); d.StepInto(); Assert.Single(d.CallStack);
        m.Reset(); Assert.Empty(d.CallStack); Assert.True(d.Paused);
    }
    [Fact] public void LabelsAreUsedInDisassemblyAndExpressions() {
        var (m, d) = Make(0x1000, Prog); d.Symbols.Set("SUB1", 0x1010);
        Assert.Equal("CALL SUB1", d.Disassemble(0x1003).Text); d.AddBreakpoint(0x1010 + 2, null); Assert.Equal(0x1010, (long)d.Evaluate("sub1"));
    }
}

public class DebugCommandTests {
    private static (DaiMachine M, DaiDebugger D, DebugCommands C) Make() {
        var m = new DaiMachine(); m.Bus.Load(0x1000, new byte[] { 0x3E, 0x2A, 0x06, 0x01, 0x80, 0x32, 0x00, 0x80, 0x76 }); m.Cpu.PC = 0x1000; m.Cpu.SP = 0x3000;
        var d = new DaiDebugger(m); d.Attached = true; d.Break(); return (m, d, new DebugCommands(d));
    }
    private static string Out(DaiDebugger d) => string.Join("\n", d.Output);
    [Fact] public void StepAndRegisters() {
        var (m, d, c) = Make(); c.Execute("s"); Assert.Equal(0x2A, m.Cpu.A); c.Execute("s 2"); Assert.Equal(0x8000, m.Cpu.PC == 0x1005 ? 0x8000 : 0); c.Execute("r"); Assert.Contains("A=2B", Out(d));
    }
    [Fact] public void BreakpointCommands() {
        var (m, d, c) = Make(); c.Execute("bp 1005 if a==2b"); Assert.Single(d.Breakpoints); Assert.Equal("a==2b", d.Breakpoints[0].Condition);
        c.Execute("g"); d.Run(100000); Assert.Equal(0x1005, m.Cpu.PC); c.Execute("bpl"); Assert.Contains("1005", Out(d)); c.Execute("bpclear"); Assert.Empty(d.Breakpoints);
    }
    [Fact] public void WatchpointCommand() {
        var (m, d, c) = Make(); c.Execute("wp 8000,1,w"); Assert.Single(d.Watchpoints); c.Execute("g"); d.Run(100000); Assert.Equal(StopReason.Watchpoint, d.LastStop.Reason);
    }
    [Fact] public void DisassembleAndDump() {
        var (m, d, c) = Make(); c.Execute("d 1000 3"); Assert.Contains("MVI  A,2Ah", Out(d)); Assert.Contains(">", Out(d));
        c.Execute("m 1000 4"); Assert.Contains("3E 2A 06 01", Out(d));
    }
    [Fact] public void EditFillFind() {
        var (m, d, c) = Make(); c.Execute("e 8000 41 42 43"); Assert.Equal((byte?)0x42, d.Peek(0x8001)); c.Execute("fill 8010 4 ff"); Assert.Equal((byte?)0xFF, d.Peek(0x8013));
        c.Execute("find 8000 20 'BC'"); Assert.Contains("8001", Out(d)); c.Execute("find 8000 20 41 42"); Assert.Contains("8000", Out(d));
    }
    [Fact] public void LabelsAndEval() {
        var (m, d, c) = Make(); c.Execute("label START 1000"); c.Execute("d start 1"); Assert.Contains("START:", Out(d)); c.Execute("eval start+5"); Assert.Contains("1005", Out(d)); c.Execute("p #255"); Assert.Contains("FF", Out(d));
    }
    [Fact] public void SetRegisterByCommand() { var (m, d, c) = Make(); c.Execute("r hl=4000"); Assert.Equal(0x4000, m.Cpu.HL); c.Execute("set a 12"); Assert.Equal(0x12, m.Cpu.A); }
    [Fact] public void ErrorsArePrintedNotThrown() { var (m, d, c) = Make(); c.Execute("bp 1000 if a=="); Assert.Contains("ERROR", Out(d)); c.Execute("bogus"); Assert.Contains("Unknown command", Out(d)); }
    [Fact] public void SessionRoundTrip() {
        var (m, d, c) = Make(); c.Execute("bp 1005 if a==2b"); c.Execute("wp 8000,4,rw"); c.Execute("watch [8000]"); c.Execute("label FOO 1005"); c.Execute("bp 1003"); c.Execute("bpoff 1003");
        string text = d.SaveSession();
        var (m2, d2, c2) = Make(); c2.LoadSession(text);
        Assert.Equal(2, d2.Breakpoints.Count); Assert.Single(d2.Watchpoints); Assert.Single(d2.Watches); Assert.Equal("FOO", d2.Symbols.NameAt(0x1005));
        Assert.False(d2.Breakpoints.First(b => b.Address == 0x1003).Enabled);
    }
    [Fact] public void HistoryAndCalls() { var (m, d, c) = Make(); c.Execute("s 3"); c.Execute("hist 2"); Assert.Contains("MVI", Out(d)); c.Execute("calls"); Assert.Contains("empty", Out(d)); }
    [Fact] public void RunToAddressCommand() { var (m, d, c) = Make(); c.Execute("gt 1005"); d.Run(100000); Assert.Equal(0x1005, m.Cpu.PC); }
    [Fact] public void CommandOutputFollowsTheLanguage()
    {
        var old = DaiText.Language;
        try
        {
            foreach (var (lang, help, none, err) in new[] { (DaiLanguage.Dutch, "bp adres", "Geen breakpoints.", "FOUT"), (DaiLanguage.English, "bp address", "No breakpoints.", "ERROR"), (DaiLanguage.French, "bp adresse", "Aucun point d'arrêt.", "ERREUR") })
            {
                DaiText.Language = lang;
                var (m, d, c) = Make();
                c.Execute("help"); Assert.Contains(help, Out(d));
                c.Execute("bpl"); Assert.Contains(none, Out(d));
                c.Execute("bp 1000 if a=="); Assert.Contains(err, Out(d));
            }
        }
        finally { DaiText.Language = old; }
    }
    [Fact] public void HelpPrints() { var (m, d, c) = Make(); c.Execute("help"); Assert.Contains("bp address", Out(d)); }
}
