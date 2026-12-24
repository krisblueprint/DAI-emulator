namespace DAI.Emulator.Core;

/// <summary>The disk unit: an 8085 running the original SDOS firmware, an 8255 towards the DAI (C000), a control latch (D000)
/// and a uPD372 floppy controller (E000), plus two drives. Linked to the DAI's 8255 through <see cref="DaiDceLink"/>.</summary>
public sealed class DaiDiskBoard : ICpuBus
{
    public const int ClockHz = 4_000_000;
    public static long RevCycles => ClockHz / 5;                    // 300 rpm

    private readonly byte[] rom = new byte[0x2000];
    private readonly byte[] ram = new byte[0x10000];
    public Intel8080 Cpu { get; }
    public Pio8255 Pio { get; } = new();
    public Wd1771 Fdc { get; }
    public DaiDiskDrive[] Drives { get; } = { new(), new(), new(), new() };
    public byte Latch { get; private set; }
    /// <summary>The spindle motor of the selected drive runs (latch bit 0 with a drive selected).</summary>
    public bool MotorOn => (Latch & 1) != 0 && Selected is not null;
    public long TotalSteps => Drives[0].Steps + Drives[1].Steps + Drives[2].Steps + Drives[3].Steps;
    public bool HasFirmware { get; private set; }
    /// <summary>Optional user-facing event log (shared with the machine).</summary>
    public DaiLog? Log { get; set; }

    private long nextTick;
    private bool drive0Seen;
    /// <summary>Period of the interrupt on RST7.5 (the unit's timeout clock; assumed to be the 50 Hz mains).</summary>
    /// <summary>RST 7.5 is the index pulse of the spinning disk: once per revolution (every 200 ms), at the start of the track.
    /// (A 50 Hz tick would regularly land inside a sector transfer and cost data at MFM speed, so it cannot be a free running clock.)</summary>
    public long TickCycles => RevCycles;

    public DaiDiskBoard()
    {
        Cpu = new Intel8080(this) { Is8085 = true };
        Fdc = new Wd1771(this);
        foreach (var d in Drives) d.ImageChanged += UpdateFirmwareMode;
        nextTick = TickCycles;
    }

    public long Now => Cpu.Cycles;
    /// <summary>The drive selected by bits 4-7 of the control latch (D000): one select line per drive (unit 0 = bit 6, unit 1 = bit 5, unit 2 = bit 4, unit 3 = bit 7).</summary>
    public DaiDiskDrive? Selected =>
        (Latch & 0x40) != 0 ? Drives[0] : (Latch & 0x20) != 0 ? Drives[1] : (Latch & 0x10) != 0 ? Drives[2] : (Latch & 0x80) != 0 ? Drives[3] : null;

    public void LoadFirmware(byte[] data)
    {
        Array.Clear(rom);
        Array.Copy(data, rom, Math.Min(data.Length, rom.Length));
        HasFirmware = true;
        fmSwitchable = data.Length == 4096 && data[0x0ED9] == 0xFE && (data[0x0EDA] == 0x01 || data[0x0EDA] == 0xFF);
        UpdateFirmwareMode();
        Reset();
    }

    private bool fmSwitchable;
    /// <summary>The 4 KB firmware (SDOS 80) decides between 16 x 256 byte MFM sectors and 18 x 128 byte FM sectors with the
    /// `CPI 01h` at 0ED9 (unit type); it is set to match the disk in drive 0. Takes effect at the next reset.</summary>
    public void UpdateFirmwareMode()
    {
        if (!fmSwitchable) return;
        bool fm = Drives[0].Image is { } img && !img.IsMfm;
        rom[0x0EDA] = fm ? (byte)0xFF : (byte)0x01;
    }

    public void Reset()
    {
        Cpu.Reset(); Pio.Reset(); Fdc.Reset(); Latch = 0; drive0Seen = false;
        Array.Clear(ram);
        nextTick = TickCycles;
    }

    // ---- ICpuBus ---------------------------------------------------------------------------------------------------

    public byte Read(ushort a)
    {
        switch (a >> 12)
        {
            case 0: case 1: return rom[a & 0x1FFF];
            case 0xC: return Pio.Read(a & 3);
            case 0xD: return Latch;
            case 0xE: return Fdc.Read(a & 3);
            case 0xF when a < 0xF100: WaitForData(); return Fdc.Read(3);
            default: return a >= 0x8000 ? ram[a] : (byte)0xFF;
        }
    }

    public void Write(ushort a, byte v)
    {
        switch (a >> 12)
        {
            case 0xC: Pio.Write(a & 3, v); break;
            case 0xD: Latch = v; break;
            case 0xE: Fdc.Write(a & 3, v); break;
            case 0xF when a < 0xF100: WaitForData(); Fdc.Write(3, v); break;
            default: if (a >= 0x8000) ram[a] = v; break;
        }
    }

    /// <summary>The data register window (F000-F0FF) holds the CPU with wait states until the controller has a data request.</summary>
    private void WaitForData()
    {
        int guard = 0;
        Fdc.Advance(Cpu.Cycles);
        while (!Fdc.Drq && !Fdc.Intrq && Fdc.Busy && Fdc.NextEventTime != long.MaxValue && guard++ < 100000)
        {
            Cpu.StallTo(Fdc.NextEventTime);
            Fdc.Advance(Cpu.Cycles);
        }
    }


    public byte Input(byte port) => 0xFF;
    public void Output(byte port, byte value) { }
    public void Tick(int cycles) { }

    // ---- running ----------------------------------------------------------------------------------------------------

    /// <summary>Runs the unit's CPU until it has caught up with the given number of unit cycles.</summary>
    public void RunUntil(long cycles)
    {
        while (Cpu.Cycles < cycles)
        {
            if (Cpu.Cycles >= nextTick)
            {
                // Index pulses come while a disk turns. An empty drive gets the pulse too, so that the firmware does not wait for ever
                // on the motor start (DIR 1, or DIR 0 after the diskette was ejected, then ends with an error). Only drive 0 that
                // never held a diskette since the reset (booting without a diskette) keeps the DAI waiting: retrying fills the log.
                if (Drives[0].Ready) drive0Seen = true;
                if ((Selected?.Ready ?? false) || (MotorOn && Selected is { } sel && (!ReferenceEquals(sel, Drives[0]) || drive0Seen))) Cpu.PulseRst75();
                do nextTick += TickCycles; while (nextTick <= Cpu.Cycles);   // edges during a long wait state merge into one
            }
            Fdc.Advance(Cpu.Cycles);
            Cpu.Rst55Level = Fdc.Intrq;
            Cpu.Sid = Selected?.Ready ?? false;                       // SID: the selected drive has a disk (ready)
            Cpu.Step();
            if (Cpu.Halted) { Cpu.Step(); }
        }
    }

}
