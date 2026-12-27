namespace DAI.Emulator.Core;

/// <summary>Intel 8253 programmable interval timer as wired in the DAI (FC00-FC03): three 16-bit counters,
/// each clocked at 2 MHz; the gate of counter 0 follows the paddle circuit, the other gates are high. The register select lines are A1 and A2 (FC00, FC02, FC04, FC06). Modes 0, 2, 3 and 4 are modelled cycle by cycle (the DAI uses
/// mode 3 for its tones); the output edge times are reported exactly so the sound is not quantised to instructions.</summary>
public sealed class Pit8253 : IMemoryMappedDevice
{
    private sealed class Counter
    {
        public int Mode = 3, Rw = 3;               // rw: 1 = LSB, 2 = MSB, 3 = LSB then MSB
        public int Reload;                         // 1..65536 (0 means 65536)
        public bool Running, Out = true, Gate = true;
        public int Remaining;                      // clocks until the next event
        public int Pending = -1;                   // new count waiting for the next reload (modes 2, 3)
        public bool WaitMsb; public int Lsb;       // write sequencing
        public bool ReadMsb; public int Latched = -1;
        public int HighHalf, LowHalf;
        public bool StrobeLow;                     // mode 4: the one clock low pulse

        public void Load(int value)
        {
            int n = value == 0 ? 65536 : value;
            if (Mode == 0 || Mode == 4) { Reload = n; Remaining = n; Running = true; Out = Mode == 4; StrobeLow = false; }
            else if (!Running) { Start(n); }
            else Pending = n;
        }
        public void Start(int n)
        {
            Reload = n; Running = true;
            if (Mode == 3)
            {
                if (n < 2) n = 2;
                HighHalf = (n + 1) / 2; LowHalf = n / 2; Out = true; Remaining = HighHalf;
            }
            else { Out = true; Remaining = n - 1; if (Remaining < 1) Remaining = 1; }    // mode 2
        }
        /// <summary>One 2 MHz clock. Returns true if the output changed.</summary>
        public bool Clock()
        {
            if (!Running) return false;
            if (!Gate)                                                    // gate low: counting stops (modes 2 and 3 also force the output high)
            {
                if ((Mode == 2 || Mode == 3 || Mode == 6 || Mode == 7) && !Out) { Out = true; return true; }
                return false;
            }
            switch (Mode)
            {
                case 0:
                    if (--Remaining == 0) { Remaining = 65536; if (!Out) { Out = true; return true; } }
                    return false;
                case 4:
                    if (StrobeLow) { StrobeLow = false; Out = true; return true; }
                    if (--Remaining == 0) { Remaining = 65536; if (Out) { Out = false; StrobeLow = true; return true; } }
                    return false;
                case 2:
                case 6:
                    if (--Remaining == 0)
                    {
                        if (Out) { Out = false; Remaining = 1; return true; }
                        if (Pending > 0) { Reload = Pending; Pending = -1; }
                        Out = true; Remaining = Math.Max(1, Reload - 1); return true;
                    }
                    return false;
                default:                                                  // 3, 7
                    if (--Remaining == 0)
                    {
                        if (Pending > 0)
                        {
                            int n = Math.Max(2, Pending); Pending = -1; Reload = n; HighHalf = (n + 1) / 2; LowHalf = n / 2;
                        }
                        Out = !Out; Remaining = Out ? HighHalf : LowHalf; return true;
                    }
                    return false;
            }
        }
        public int Count => !Running ? Reload : Mode == 3 ? Math.Min(65535, Remaining * 2) : Remaining;
    }

    private readonly Counter[] counters = { new(), new(), new() };

    /// <summary>Called when an output changes: counter index, new level, clock cycles after the start of the Advance call.</summary>
    public Action<int, bool, int>? OutputChanged;

    public bool Output(int counter) => counters[counter].Out;

    /// <summary>The gate input of a counter (1 = counting allowed). The DAI ties counters 1 and 2 high; counter 0 follows the paddle circuit.</summary>
    public bool GetGate(int counter) => counters[counter].Gate;
    public void SetGate(int counter, bool level)
    {
        var c = counters[counter];
        if (c.Gate == level) return;
        c.Gate = level;
        if (level && c.Running && (c.Mode == 2 || c.Mode == 3)) c.Start(c.Reload);       // a rising gate restarts the count in modes 2 and 3
        if (c.Out != reported[counter]) { reported[counter] = c.Out; OutputChanged?.Invoke(counter, c.Out, 0); }
    }

    public void Reset()
    {
        for (int i = 0; i < 3; i++) { counters[i] = new Counter { Running = false, Out = true, Gate = true }; reported[i] = true; }
    }

    public byte Read(ushort address)
    {
        int reg = (address >> 1) & 3;
        if (reg == 3) return 0xFF;
        var c = counters[reg];
        int value = c.Latched >= 0 ? c.Latched : c.Count;
        byte result;
        if (c.Rw == 2) { result = (byte)(value >> 8); if (c.Latched >= 0) c.Latched = -1; return result; }
        if (c.Rw == 1 || !c.ReadMsb) result = (byte)value; else result = (byte)(value >> 8);
        if (c.Rw == 3)
        {
            if (c.ReadMsb) { c.ReadMsb = false; c.Latched = -1; } else c.ReadMsb = true;
        }
        else c.Latched = -1;
        return result;
    }

    public void Write(ushort address, byte value)
    {
        WriteCore(address, value);
        for (int i = 0; i < 3; i++)
            if (counters[i].Out != reported[i]) { reported[i] = counters[i].Out; OutputChanged?.Invoke(i, reported[i], 0); }
    }
    private readonly bool[] reported = { true, true, true };

    private void WriteCore(ushort address, byte value)
    {
        int reg = (address >> 1) & 3;
        if (reg == 3)
        {
            int sel = value >> 6;
            if (sel == 3) return;                                   // read-back is an 8254 feature
            var c = counters[sel];
            int rw = (value >> 4) & 3;
            if (rw == 0) { c.Latched = c.Count; c.ReadMsb = false; return; }
            c.Rw = rw; int mode = (value >> 1) & 7; c.Mode = mode;
            c.Running = false; c.Out = mode != 0; c.WaitMsb = false; c.Pending = -1; c.Latched = -1; c.ReadMsb = false;
            if (mode == 0) c.Out = false;
            return;
        }
        var cc = counters[reg];
        if (cc.Rw == 1) cc.Load(value);
        else if (cc.Rw == 2) cc.Load(value << 8);
        else if (!cc.WaitMsb) { cc.Lsb = value; cc.WaitMsb = true; cc.Running = cc.Running && cc.Mode != 0 && cc.Mode != 4; }
        else { cc.WaitMsb = false; cc.Load(cc.Lsb | (value << 8)); }
    }

    public void Tick(int cycles) { }

    /// <summary>Runs all three counters for the given number of 2 MHz clocks.</summary>
    public void Advance(int cycles) => Advance(cycles, null, 0);

    /// <summary>As <see cref="Advance(int)"/>, with the gate of counter 0 given per clock by a function of the absolute clock (the paddle pulse).</summary>
    public void Advance(int cycles, Func<long, bool>? gate0, long startClock)
    {
        for (int t = 0; t < cycles; t++)
        {
            if (gate0 is not null) SetGateAt(gate0(startClock + t), t);
            for (int i = 0; i < 3; i++)
                if (counters[i].Running && counters[i].Clock()) { reported[i] = counters[i].Out; OutputChanged?.Invoke(i, reported[i], t + 1); }
        }
    }

    private void SetGateAt(bool level, int t)
    {
        var c = counters[0];
        if (c.Gate == level) return;
        c.Gate = level;
        if (level && c.Running && (c.Mode == 2 || c.Mode == 3)) c.Start(c.Reload);
        if (c.Out != reported[0]) { reported[0] = c.Out; OutputChanged?.Invoke(0, c.Out, t); }
    }
}
