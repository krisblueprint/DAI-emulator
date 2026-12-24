namespace DAI.Emulator.Core;

/// <summary>Synthesises the data noise of a 5.25" floppy drive (generated, not recorded): a sharp, metallic tick for every
/// head step (a long seek or a restore turns into the familiar buzz), a soft 'clack' when the head loads for a read or write,
/// and a light tick for every sector that is transferred. There is no motor or background noise.</summary>
public sealed class DaiDiskSound
{
    public const int SampleRate = 44100;
    private uint rng = 12345;
    private bool wasReading;
    private const int ClickLength = 2400;

    private enum Kind { Step, Head, Sector }
    private readonly record struct Click(int Start, double Gain, Kind Kind);
    private readonly List<Click> clicks = new();   // Start: position (in samples) relative to the start of the next stretch (negative: not started yet)

    private double Noise() { rng = rng * 1664525u + 1013904223u; return ((rng >> 8) & 0xFFFF) / 32768.0 - 1.0; }

    /// <summary>Adds <paramref name="count"/> samples of drive sound to <paramref name="buffer"/> (mixed with what is in it).
    /// <paramref name="steps"/> head steps and <paramref name="sectors"/> sector transfers happened in this stretch of time;
    /// <paramref name="reading"/> is true while the controller is busy with a read or write.</summary>
    public void Mix(float[] buffer, int count, bool motorOn, int steps, float volume = 1f, bool reading = false, int sectors = 0)
    {
        for (int i = 0; i < steps; i++)
            clicks.Add(new Click(-(steps == 1 ? count / 2 : (int)((long)count * i / steps)), 0.85 + 0.3 * (Noise() * 0.5 + 0.5), Kind.Step));
        for (int i = 0; i < sectors; i++)
            clicks.Add(new Click(-(int)((long)count * i / Math.Max(1, sectors)), 0.8 + 0.4 * (Noise() * 0.5 + 0.5), Kind.Sector));
        if (reading && !wasReading && motorOn) clicks.Add(new Click(-(count / 4), 1.0, Kind.Head));      // head load
        wasReading = reading;

        for (int n = 0; n < count; n++)
        {
            double s = 0;
            foreach (var c in clicks)
            {
                int age = c.Start + n;
                if (age < 0 || age >= ClickLength) continue;
                double t = age / (double)SampleRate;
                double burst = age < 40 ? Noise() * (1.0 - age / 40.0) : 0;      // the 'snap'
                double v = c.Kind switch
                {
                    Kind.Head => 0.30 * Math.Exp(-age / 260.0) * Math.Sin(2 * Math.PI * 240.0 * t) + 0.12 * Math.Exp(-age / 90.0) * Math.Sin(2 * Math.PI * 1300.0 * t) + 0.12 * burst,
                    Kind.Sector => 0.10 * Math.Exp(-age / 70.0) * Math.Sin(2 * Math.PI * 1100.0 * t) + 0.07 * Math.Exp(-age / 40.0) * Math.Sin(2 * Math.PI * 2700.0 * t) + 0.10 * burst,
                    _ => 0.16 * Math.Exp(-age / 180.0) * Math.Sin(2 * Math.PI * 520.0 * t)       // body of the carriage
                       + 0.12 * Math.Exp(-age / 110.0) * Math.Sin(2 * Math.PI * 1480.0 * t)      // frame
                       + 0.08 * Math.Exp(-age / 55.0) * Math.Sin(2 * Math.PI * 3100.0 * t)       // tick
                       + 0.18 * burst,
                };
                s += c.Gain * v;
            }
            buffer[n] += (float)(s * volume);
        }
        for (int c = clicks.Count - 1; c >= 0; c--)
        {
            clicks[c] = clicks[c] with { Start = clicks[c].Start + count };
            if (clicks[c].Start >= ClickLength) clicks.RemoveAt(c);
        }
    }
}
