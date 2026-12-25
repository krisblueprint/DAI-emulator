namespace DAI.Emulator.Core;

/// <summary>
/// One Philips mini-DCR (Memocom MDCR-D) with its DCE interface: a tape that runs forwards at 6000 bit cells per second (backwards at three times that),
/// a read head that gives the data bit (RDA) and a read clock (RDC) over recorded cells, and a write head that records the phase-encoded
/// signal the DAI puts on WDA while the write command (WCD) is on. Time is in cycles of the 2 MHz DAI processor.
/// </summary>
public sealed class DaiMdcrDrive
{
    public const double CyclesPerCell = 2_000_000.0 / 6000;
    /// <summary>The tape runs backwards three times as fast as it plays (the ROM's backspace relies on that).</summary>
    public const double ReverseFactor = 1.0;
    public const int ControlRev = 1, ControlFwd = 2, ControlWda = 4, ControlWcd = 8;

    public DaiMdcrDrive(int number) { Number = number; }
    /// <summary>The address switch of the drive interface (0-3).</summary>
    public int Number { get; }
    public DaiMdcrTape? Tape { get; private set; }
    /// <summary>Position of the head on the tape, in cells from the beginning.</summary>
    public double Position { get; private set; }
    /// <summary>The control lines as the DAI drives them (REV, FWD, WDA, WCD), only while this drive is selected.</summary>
    public int Control { get; private set; }
    public long BitsWritten { get; private set; }
    public event Action? TapeChanged;

    private long last;
    private int writeCell;
    // phase decoder for the signal the DAI writes on WDA
    private enum Edge { Idle, Start, Boundary, Mid }
    private Edge previous = Edge.Idle;
    private long previousTime;

    public bool Writable => Tape is { WriteProtected: false };
    public bool Moving => (Control & (ControlFwd | ControlRev)) != 0 && Tape is not null;
    public bool Forward => (Control & ControlFwd) != 0;
    public bool Writing => Writable && (Control & ControlWcd) != 0 && (Control & ControlFwd) != 0;

    public void Insert(DaiMdcrTape tape) { Tape = tape; Position = 0; previous = Edge.Idle; TapeChanged?.Invoke(); }
    public DaiMdcrTape? Eject() { var t = Tape; Tape = null; Position = 0; TapeChanged?.Invoke(); return t; }
    public void Reset(long now) { Control = 0; last = now; previous = Edge.Idle; }

    /// <summary>Lets the tape run up to the given time with the control lines as they have been.</summary>
    public void Advance(long now)
    {
        long dt = now - last;
        last = now;
        if (dt <= 0 || Tape is null) return;
        double speed = (Control & ControlFwd) != 0 ? 1.0 : (Control & ControlRev) != 0 ? -ReverseFactor : 0;
        if (speed == 0) return;
        double from = Position;
        double to = Math.Clamp(from + speed * dt / CyclesPerCell, 0, Tape.Data.Length);
        Position = to;
        if (Writing && to > from)
        {
            // cells that pass the erase head while the write command is on are erased, unless the phase decoder already recorded a bit there
            int a = Math.Max((int)from, writeCell), b = Math.Min((int)to, Tape.Data.Length);
            for (int c = a; c < b; c++) if (Tape.Data[c] != DaiMdcrTape.Gap) { Tape.Data[c] = DaiMdcrTape.Gap; Tape.Dirty = true; }
        }
    }

    /// <summary>The control lines change (the DAI wrote its 8255 or selected another drive).</summary>
    public void SetControl(long now, int control)
    {
        Advance(now);
        int old = Control;
        Control = control & 0x0F;
        bool wasWriting = Writable && (old & ControlWcd) != 0 && (old & ControlFwd) != 0;
        if (!Writing) { previous = Edge.Idle; return; }
        if (!wasWriting) { writeCell = (int)Position; previous = Edge.Idle; }
        if (((old ^ Control) & ControlWda) != 0 && wasWriting) WdaEdge(now, (Control & ControlWda) != 0);
    }

    /// <summary>
    /// The DAI writes each bit as two half cells (the bit, then its inverse). The tape signal is told apart by the time between edges:
    /// an edge half a cell after the previous one is a cell boundary, an edge a whole cell later is in the middle of a cell,
    /// where a falling edge is a 1 bit and a rising edge a 0 bit. The first edge after idle opens the first cell.
    /// </summary>
    private void WdaEdge(long now, bool high)
    {
        double cell = CyclesPerCell;
        Edge kind;
        bool fresh = previous == Edge.Idle || now - previousTime > 1.6 * cell;
        if (fresh) { kind = Edge.Start; writeCell = Math.Max(writeCell, (int)Position); }
        else if (previous == Edge.Start || previous == Edge.Boundary) kind = Edge.Mid;
        else kind = (now - previousTime) < 0.75 * cell ? Edge.Boundary : Edge.Mid;
        previous = kind; previousTime = now;
        if (kind == Edge.Mid && high == false) RecordBit(1);
        else if (kind == Edge.Mid && high) RecordBit(0);
    }

    private void RecordBit(byte bit)
    {
        if (Tape is null || writeCell >= Tape.Data.Length) return;
        Tape.Data[writeCell++] = bit; Tape.Dirty = true; BitsWritten++;
    }

    // ---- what the read head gives ----------------------------------------------------------------------------------------------------------

    private int CellUnderHead => Tape is null ? -1 : Math.Min((int)Position, Tape.Data.Length - 1);
    /// <summary>The read clock: high in the second half of every recorded cell while the tape moves, silent over a gap.</summary>
    public bool Rcd(long now)
    {
        if (!Moving || Tape is null) return false;
        int c = CellUnderHead;
        return c >= 0 && Tape.Data[c] != DaiMdcrTape.Gap && Position - c >= 0.5;
    }
    /// <summary>The read data: the recorded bit over a recorded cell, high over a gap or when the tape stands still.</summary>
    public bool Rda()
    {
        if (!Moving || Tape is null) return true;
        int c = CellUnderHead;
        return c < 0 || Tape.Data[c] == DaiMdcrTape.Gap || Tape.Data[c] == 1;
    }
    /// <summary>The tape stopped detector: low when the tape is driven against its beginning or end.</summary>
    public bool Bet => Tape is null || !((Forward && Position >= Tape.Data.Length) || ((Control & ControlRev) != 0 && Position <= 0));

    /// <summary>The status byte the DAI reads from port A: RCD, WEN, CIP, three ones, BET, RDA.</summary>
    public byte Status(long now)
    {
        Advance(now);
        int s = 0x1C;
        if (Rcd(now)) s |= 0x80;
        if (!Writable) s |= 0x40;
        if (Tape is null) s |= 0x20;
        if (Bet) s |= 0x02;
        if (Rda()) s |= 0x01;
        return (byte)s;
    }
}
