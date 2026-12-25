namespace DAI.Emulator.Core;

/// <summary>
/// The Memocom mini digital cassette recorder (MDCR-D) with its DCE interface board and the EPROM card on the X-bus (DTOS, F000-F7FF).
/// The interface is passive: the DAI's 8255 is wired to it as a bus. Port B is the address (bits 7-4 = 0, bits 3-2 = drive, bit 1 = control/status
/// mode, bit 0 = on), port A gives the status (RCD, WEN, CIP, BET, RDA) and port C the control lines (REV, FWD, WDA, WCD).
/// The tape runs in emulated time; all framing, checksums and tape handling are done by the original ROM.
/// </summary>
public sealed class DaiMemocom : IPioPins
{
    private readonly Dai8255 ppi;
    public DaiMdcrDrive[] Drives { get; } = { new(0), new(1), new(2), new(3) };
    /// <summary>The 2 KB of the Memocom EPROM (F000-F7FF).</summary>
    public byte[]? Rom { get; private set; }
    /// <summary>Source of the emulated time (cycles of the 2 MHz processor).</summary>
    public Func<long> Clock { get; set; } = () => 0;
    /// <summary>When on, the card is part of the machine (set by the machine).</summary>
    public bool Active { get; set; }
    /// <summary>Starts the ROM's initialisation at reset the way the autostart of the DCE does it (the instructions CALL F2F2 / RET).</summary>
    public bool AutoStart { get; set; } = true;
    public DaiLog? Log { get; set; }

    private enum Phase { Waiting, Byte, Release, Final, Done }
    private Phase phase = Phase.Done;
    private int index;
    private byte ans, aData;
    private bool autostartDriving, ansDriven;
    private static readonly byte[] Instructions = { 0xCD, 0xF2, 0xF2, 0xC9 };

    public DaiMemocom(Dai8255 ppi)
    {
        this.ppi = ppi;
        ppi.Changed += OnPortWritten;
    }

    public void LoadRom(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length < 0x800 || image.Length > 0x10000) throw new ArgumentException($"Een Memocom-ROM is 2 KB (of een image tot 64 KB met de code op F000); dit bestand is {image.Length} bytes.");
        foreach (int offset in new[] { image.Length - 0x1000, 0 })
        {
            if (offset < 0 || offset + 0x800 > image.Length) continue;
            if (image[offset] != 0xC3 || image[offset + 2] < 0xF0 || image[offset + 2] > 0xF7) continue;
            var rom = new byte[0x800];
            Array.Copy(image, offset, rom, 0, 0x800);
            Rom = rom;
            return;
        }
        throw new ArgumentException($"Dit is geen Memocom-ROM: de ROM moet beginnen met een sprong naar F0xx-F7xx (C3 xx Fx), dit bestand begint met {BitConverter.ToString(image, 0, Math.Min(4, image.Length))}.");
    }

    public void Reset()
    {
        long now = Clock();
        foreach (var d in Drives) d.Reset(now);
        ans = 0; aData = 0; index = 0; autostartDriving = ansDriven = false;
        phase = AutoStart && Rom is not null ? Phase.Waiting : Phase.Done;
    }

    // ---- the DAI's pins ----------------------------------------------------------------------------------------------------------------------

    private byte DaiB() { var b = ppi.DriveB; return (byte)(b.Value & b.Mask); }
    private byte DaiC() { var c = ppi.DriveC; return (byte)(c.Value & c.Mask & 0x0F); }

    /// <summary>The drive addressed by port B (bits 7-4 off, bit 0 on, bit 1 = control/status mode, bits 3-2 = drive number).</summary>
    private DaiMdcrDrive? Selected(out bool statusMode)
    {
        byte b = DaiB();
        statusMode = (b & 0x02) != 0;
        if ((b & 0xF1) != 0x01) return null;
        return Drives[(b >> 2) & 3];
    }

    /// <summary>The 8255 was written: the control lines go to the selected drive and the other drives see them go off.</summary>
    private void OnPortWritten()
    {
        if (!Active) return;
        long now = Clock();
        var selected = Selected(out bool statusMode);
        int control = statusMode && !autostartDriving ? DaiC() : 0;
        foreach (var d in Drives) d.SetControl(now, ReferenceEquals(d, selected) ? control : 0);
        Autostart();
    }

    /// <summary>How many times the ROM looked at the status of a recorder without a tape (the ROM then waits silently; the window uses this for a hint).</summary>
    public long NoTapeReads { get; private set; }

    public (byte Mask, byte Value) DriveA
    {
        get
        {
            if (!Active) return (0, 0);
            if (autostartDriving) return (0xFF, aData);
            var d = Selected(out bool statusMode);
            if (d is null) return (0, 0);
            if (statusMode && d.Tape is null) NoTapeReads++;
            return (0xFF, statusMode ? d.Status(Clock()) : (byte)0xF2);
        }
    }
    public (byte Mask, byte Value) DriveB => (0, 0);
    public (byte Mask, byte Value) DriveC => (Active && ansDriven ? (byte)0xF0 : (byte)0, (byte)(ans << 4));

    // ---- the start-up handshake with the DAI -------------------------------------------------------------------------------------------------

    private void Answer(int bit, bool high) { if (high) ans |= (byte)(1 << bit); else ans &= (byte)~(1 << bit); }

    /// <summary>
    /// The DAI's start-up routine (E00C) asks for a program from the DCE: port B bit 0 on, then it takes four bytes one at a time
    /// (order bit 2 high = give a byte, answer bit 3 = byte ready) and runs them. Here they are CALL F2F2 / RET, which starts the Memocom ROM.
    /// </summary>
    private void Autostart()
    {
        if (phase == Phase.Done) return;
        byte b = DaiB(), c = DaiC();
        switch (phase)
        {
            case Phase.Waiting:
                if ((b & 1) != 0) { autostartDriving = ansDriven = true; Answer(1, true); phase = Phase.Byte; index = 0; }
                break;
            case Phase.Byte:
                if ((c & 4) != 0) { aData = Instructions[index]; Answer(3, true); phase = Phase.Release; }
                break;
            case Phase.Release:
                if ((c & 4) == 0)
                {
                    if (index == 3) Answer(1, false);
                    Answer(3, false);
                    index++;
                    phase = index == 4 ? Phase.Final : Phase.Byte;
                }
                break;
            case Phase.Final:
                // the DAI has taken the last byte and writes its port C; now it waits for the answer to go high again and runs what it received
                Answer(1, true); aData = 0; autostartDriving = false; phase = Phase.Done;
                Log?.Info("Memocom", "Memocom: de ROM is gestart (autostart van de DCE).");
                break;
        }
    }

    public bool AutostartDone => phase == Phase.Done;
    public void Tick(int cycles) { }
}
