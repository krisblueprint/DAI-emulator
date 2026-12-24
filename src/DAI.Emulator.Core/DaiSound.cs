namespace DAI.Emulator.Core;

/// <summary>The DAI sound circuit: the three 8253 outputs are mixed, each through a 4-bit volume
/// (FD04: channel 0 in the low and channel 1 in the high nibble; FD05: channel 2 in the low nibble, noise in the
/// high nibble). The noise generator is not modelled. The signal is integrated over time (box filter) and
/// delivered at <see cref="SampleRate"/>.</summary>
public sealed class DaiSound
{
    public const int SampleRate = 44100;
    private const double CyclesPerSample = 2_000_000.0 / SampleRate;
    private readonly bool[] level = { true, true, true };
    private readonly int[] volume = new int[3];
    private static readonly float[] Amp = BuildAmp();
    private double acc;                             // integral of the current output over the current sample
    private readonly List<float> output = new();

    private static float[] BuildAmp()
    {
        var a = new float[16];
        for (int v = 1; v < 16; v++) a[v] = (float)Math.Pow(10, (v - 15) * 2.0 / 20.0) / 3f;   // about 2 dB per step
        return a;
    }

    private float Current()
    {
        float s = 0;
        for (int i = 0; i < 3; i++) s += (level[i] ? 1f : -1f) * Amp[volume[i]];
        return s;
    }

    public void SetVolumes(byte fd04, byte fd05)
    {
        volume[0] = fd04 & 15; volume[1] = fd04 >> 4; volume[2] = fd05 & 15;
    }
    public void SetLevel(int channel, bool high) => level[channel] = high;

    private double timeInSample;
    /// <summary>Advances time by <paramref name="cycles"/> with the output staying as it is.</summary>
    public void Run(double cycles)
    {
        float s = Current();
        while (cycles > 0)
        {
            double room = CyclesPerSample - timeInSample;
            double step = Math.Min(room, cycles);
            acc += s * step; timeInSample += step; cycles -= step;
            if (timeInSample >= CyclesPerSample - 1e-9)
            {
                output.Add((float)(acc / CyclesPerSample)); acc = 0; timeInSample = 0;
                if (output.Count > 65536) output.RemoveRange(0, output.Count - 32768);
            }
        }
    }

    public void Reset() { for (int i = 0; i < 3; i++) { level[i] = true; volume[i] = 0; } acc = 0; timeInSample = 0; output.Clear(); }

    /// <summary>Copies the samples produced since the last call; if the caller lags, the oldest are dropped.</summary>
    public int TakeAudio(float[] buffer)
    {
        int n = Math.Min(buffer.Length, output.Count);
        int skip = output.Count - n;
        output.CopyTo(skip, buffer, 0, n);
        output.Clear();
        return n;
    }
}
