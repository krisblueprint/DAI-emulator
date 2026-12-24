namespace DAI.Emulator.Core;

/// <summary>Intel 8253 programmable interval timer as wired in the DAI (FC00-FC03): three 16-bit counters,
/// each clocked at 2 MHz with the gate held high. Modes 0, 2, 3 and 4 are modelled cycle by cycle (the DAI uses
/// mode 3 for its tones); the output edge times are reported exactly so the sound is not quantised to instructions.</summary>
public sealed class Pit8253 : IMemoryMappedDevice
{
    private sealed class Counter
    {
        public int Mode = 3, Rw = 3;               // rw: 1 = LSB, 2 = MSB, 3 = LSB then MSB
        public int Reload;                         // 1..65536 (0 means 65536)
        public bool Running, Out = true;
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

    public void Reset()
    {
        for (int i = 0; i < 3; i++) { counters[i] = new Counter { Running = false, Out = true }; reported[i] = true; }
    }

    public byte Read(ushort address)
    {
        int reg = address & 3;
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
        int reg = address & 3;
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
    public void Advance(int cycles)
    {
        for (int t = 0; t < cycles; t++)
            for (int i = 0; i < 3; i++)
                if (counters[i].Running && counters[i].Clock()) { reported[i] = counters[i].Out; OutputChanged?.Invoke(i, reported[i], t + 1); }
    }
}
