namespace DAI.Emulator.Desktop;

/// <summary>A short "the drive finds no diskette" sound: a few head knocks followed by a low buzz (synthesised, played once).</summary>
internal static class DriveErrorSound
{
    public static float[] Create()
    {
        int rate = DAI.Emulator.Core.DaiSound.SampleRate;
        var data = new float[(int)(rate * 0.95)];
        var rng = new Random(7);
        for (int k = 0; k < 5; k++)                                   // head knocks against the stop
        {
            int start = (int)(rate * 0.11 * k);
            int length = (int)(rate * 0.06);
            for (int i = 0; i < length && start + i < data.Length; i++)
            {
                double t = (double)i / rate, env = Math.Exp(-t * 70);
                double tone = Math.Sin(2 * Math.PI * 140 * t) + 0.5 * Math.Sin(2 * Math.PI * 310 * t);
                data[start + i] += (float)(0.35 * env * (tone + (rng.NextDouble() * 2 - 1) * (i < 120 ? 1.5 : 0.1)));
            }
        }
        int buzz = (int)(rate * 0.55);                                // low grinding buzz, fading out
        for (int i = 0; i < buzz; i++)
        {
            int at = (int)(rate * 0.40) + i;
            if (at >= data.Length) break;
            double t = (double)i / rate, env = Math.Min(1, t * 40) * Math.Exp(-t * 4.5);
            double saw = 2 * ((t * 95) % 1.0) - 1;
            data[at] += (float)(0.22 * env * (saw * 0.7 + Math.Sin(2 * Math.PI * 47.5 * t) * 0.5));
        }
        for (int i = 0; i < data.Length; i++) data[i] = Math.Clamp(data[i], -0.9f, 0.9f);
        return data;
    }
}
