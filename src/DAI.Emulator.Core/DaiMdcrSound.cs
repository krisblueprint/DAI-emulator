namespace DAI.Emulator.Core;

/// <summary>Synthesises the sound of a Memocom mini cassette recorder (generated, not recorded): a soft motor hum while the tape
/// runs (higher in reverse, as when rewinding) and a rasping data noise while recorded data passes the head.</summary>
public sealed class DaiMdcrSound
{
    public const int SampleRate = 44100;
    private uint rng = 987654321;
    private double level;                  // 0..1, follows the motor (spin-up and spin-down)
    private double humPhase, dataPhase, lowpass;
    private int bitCountdown;
    private double bitGain = 1;

    private double Noise() { rng = rng * 1664525u + 1013904223u; return ((rng >> 8) & 0xFFFF) / 32768.0 - 1.0; }

    /// <summary>True while there is still something to hear (motor running or spinning down).</summary>
    public bool Audible => level > 0.002;

    /// <summary>Adds <paramref name="count"/> samples to <paramref name="buffer"/>. <paramref name="moving"/>: the tape runs;
    /// <paramref name="reverse"/>: it runs backwards; <paramref name="data"/>: recorded data passes the head;
    /// <paramref name="writing"/>: the recorder is writing.</summary>
    public void Mix(float[] buffer, int count, bool moving, bool reverse, bool data, bool writing, float volume = 1f)
    {
        double hum = reverse ? 165.0 : 118.0;
        double target = moving ? 1.0 : 0.0;
        for (int n = 0; n < count; n++)
        {
            level += (target - level) * (moving ? 0.0009 : 0.0004);      // about 25 ms spin-up, 60 ms spin-down
            if (level < 0.0005 && !moving) { level = 0; continue; }
            humPhase += 2 * Math.PI * hum / SampleRate;
            if (humPhase > 2 * Math.PI) humPhase -= 2 * Math.PI;
            lowpass += (Noise() - lowpass) * 0.15;
            double s = 0.050 * Math.Sin(humPhase) + 0.022 * Math.Sin(2 * humPhase + 0.7) + 0.012 * Math.Sin(3 * humPhase + 1.9)
                     + 0.030 * lowpass * (reverse ? 1.4 : 1.0);
            double v = s * level;
            if (data && moving)
            {
                if (--bitCountdown <= 0) { bitCountdown = 7; bitGain = Noise() > 0 ? 1.0 : 0.45; }      // one bit lasts about 7 samples
                dataPhase += 2 * Math.PI * (bitGain > 0.9 ? 3000.0 : 1500.0) / SampleRate;
                if (dataPhase > 2 * Math.PI) dataPhase -= 2 * Math.PI;
                double square = Math.Sin(dataPhase) >= 0 ? 1.0 : -1.0;
                v += (writing ? 0.075 : 0.055) * square * bitGain * level;
            }
            buffer[n] += (float)(v * volume);
        }
    }
}
