namespace DAI.Emulator.Core;

/// <summary>The DAI paddle (hand controller) circuit of sheet 8: six 556 one-shot timers, started together by an access to FD01 and
/// selected by a 74LS251 multiplexer (PS0-PS2 = bits 0-2 of the latch FD06; bit 3 = paddle enable). The selected pulse gates counter 0
/// of the 8253, which therefore counts for as long as the pulse lasts: the pulse width is 1.1 x (15k + pot) x 1.2 nF.
/// Select 0-2 are on one paddle connector and 3-5 on the other, so a joystick uses (0,1) and (3,4).
/// The fire buttons (paddle event A and B) are bits 4 and 5 of the input port FD00 (active high).</summary>
public sealed class DaiPaddles
{
    public const int Count = 6;
    /// <summary>Potentiometer value in the paddle: 100 kohm (full scale gives a count of about 304 at 2 MHz).</summary>
    public const double PotOhms = 100_000, SeriesOhms = 15_000, Farads = 1.2e-9, ClockHz = 2_000_000;

    private readonly byte[] position = new byte[Count];
    private readonly long[] pulseEnd = new long[Count];
    private long triggerAt = long.MinValue;
    public int Select { get; private set; }
    public bool Enabled { get; private set; }
    public bool ButtonA { get; set; }
    public bool ButtonB { get; set; }
    /// <summary>Number of triggers seen (for tests and for the UI).</summary>
    public long Triggers { get; private set; }

    public DaiPaddles() { for (int i = 0; i < Count; i++) position[i] = 128; }

    /// <summary>Paddle position 0 (counter-clockwise) to 255 (clockwise) of a select line 0-5.</summary>
    public byte Get(int select) => position[select];
    public void Set(int select, byte value) { if ((uint)select < Count) position[select] = value; }
    public void Reset() { Select = 0; Enabled = false; triggerAt = long.MinValue; for (int i = 0; i < Count; i++) pulseEnd[i] = long.MinValue; }

    /// <summary>Length of the pulse in 2 MHz clocks for a paddle position.</summary>
    public static int PulseClocks(byte value) => (int)Math.Round(1.1 * (SeriesOhms + PotOhms * value / 255.0) * Farads * ClockHz);

    /// <summary>Called when the latch FD06 is written.</summary>
    public void SetControl(byte value) { Select = value & 7; Enabled = (value & 8) != 0; }

    /// <summary>An access to FD01: all timers start at the given clock.</summary>
    public void Trigger(long now)
    {
        triggerAt = now; Triggers++;
        for (int i = 0; i < Count; i++) pulseEnd[i] = now + PulseClocks(position[i]);
    }

    /// <summary>The level on the gate of counter 0 at a clock: high when the paddle circuit is off, else while the selected pulse lasts.</summary>
    public bool GateAt(long clock)
    {
        if (!Enabled) return true;
        if (Select >= Count) return false;
        return clock >= triggerAt && clock < pulseEnd[Select];
    }

    /// <summary>True when the gate cannot change between the two clocks; <paramref name="level"/> is then its level.</summary>
    public bool IsStable(long from, long to, out bool level)
    {
        level = GateAt(from);
        if (!Enabled || Select >= Count) return true;
        // the gate can only change at the start or at the end of the pulse
        if (triggerAt >= from && triggerAt <= to) return false;
        if (pulseEnd[Select] >= from && pulseEnd[Select] <= to) return false;
        return true;
    }
}
