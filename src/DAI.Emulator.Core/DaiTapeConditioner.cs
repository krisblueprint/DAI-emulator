using System.Collections.Generic;
namespace DAI.Emulator.Core;

/// <summary>Cleans up a digitised tape signal before the DAI reads it: a real tape (or a recording of one) has a drifting
/// zero level, hiss and a signal that is much weaker in some places than in others. The DAI's comparator looks for a plain
/// level, so such a recording gives extra edges and the tape does not load. This takes out the slow drift, ignores
/// everything below a quarter of the local signal height (hysteresis) and returns a clean square wave of -1 and +1.
/// A signal that already is a clean square wave comes out with the same edges.</summary>
public static class DaiTapeConditioner
{
    public static float[] Clean(float[] input, int sampleRate)
    {
        int n = input.Length;
        var output = new float[n];
        if (n == 0) return output;
        int win = Math.Max(3, (int)Math.Round(sampleRate * 0.02)) | 1, half = win / 2;
        int block = Math.Max(16, sampleRate / 50);                   // 20 ms blocks for the local signal height
        int blocks = (n + block - 1) / block;
        var peak = new float[blocks];

        // pass 1: high-pass (subtract the moving average) and the peak per block
        var hp = new float[n];
        double sum = 0; int lo = 0, hi = -1;                           // window [lo, hi] around i
        for (int i = 0; i < n; i++)
        {
            int wantHi = Math.Min(n - 1, i + half), wantLo = Math.Max(0, i - half);
            while (hi < wantHi) { hi++; sum += input[hi]; }
            while (lo < wantLo) { sum -= input[lo]; lo++; }
            float v = input[i] - (float)(sum / (hi - lo + 1));
            hp[i] = v;
            float a = Math.Abs(v);
            if (a > peak[i / block]) peak[i / block] = a;
        }
        // pass 2: comparator with hysteresis at a quarter of the loudest nearby block
        bool high = input[0] > 0;
        const float floor = 0.0015f;                                   // below this it is silence, not signal
        for (int i = 0; i < n; i++)
        {
            int b = i / block;
            float p = peak[b];
            if (b > 0 && peak[b - 1] > p) p = peak[b - 1];
            if (b + 1 < blocks && peak[b + 1] > p) p = peak[b + 1];
            float th = Math.Max(floor, 0.25f * p);
            if (!high && hp[i] > th) high = true;
            else if (high && hp[i] < -th) high = false;
            output[i] = high ? 1f : -1f;
        }
        // Many digitised tapes have the opposite polarity. The DAI timing lives in one edge direction:
        // its intervals are 26 or 42 samples (at 44100 Hz). Pick the polarity that fits best.
        if (EdgeScore(output, sampleRate, falling: true) > EdgeScore(output, sampleRate, falling: false) * 1.2)
            for (int i = 0; i < n; i++) output[i] = -output[i];
        return Retime(output, sampleRate);
    }

    /// <summary>
    /// Rebuilds the cycles between rising edges with the exact lengths the DAI writes (26 or 42 samples at
    /// 44100 Hz). Real tapes jitter by a few samples, which the DAI's own loader tolerates less well in
    /// an emulator than in hardware. Long gaps and very short noise cycles are copied unchanged.
    /// </summary>
    private static float[] Retime(float[] x, int sampleRate)
    {
        var edges = new List<int>();
        for (int i = 1; i < x.Length; i++) if (x[i - 1] <= 0 && x[i] > 0) edges.Add(i);
        if (edges.Count < 2) return x;
        double scale = 44100.0 / sampleRate;
        var result = new List<float>(x.Length);
        for (int i = 0; i < edges.Count - 1; i++)
        {
            int a = edges[i], b = edges[i + 1];
            double d = (b - a) * scale;
            int len = d >= 18 && d < 34 ? 26 : d >= 34 && d < 60 ? 42 : 0;
            if (len == 0) { for (int k = a; k < b; k++) result.Add(x[k]); continue; }
            int total = (int)Math.Round(len / scale), high = total / 2;
            for (int k = 0; k < total; k++) result.Add(k < high ? 1f : -1f);
        }
        for (int k = edges[^1]; k < x.Length; k++) result.Add(x[k]);
        return result.ToArray();
    }

    private static int EdgeScore(float[] x, int sampleRate, bool falling)
    {
        int score = 0, last = -1;
        double scale = 44100.0 / sampleRate;
        for (int i = 1; i < x.Length; i++)
        {
            bool edge = falling ? (x[i - 1] > 0 && x[i] <= 0) : (x[i - 1] <= 0 && x[i] > 0);
            if (!edge) continue;
            if (last >= 0)
            {
                double d = (i - last) * scale;
                if (d >= 24 && d <= 28) score += 1;            // short cycles: the leader has them on both edges, so they hardly tell the polarity
                if (d >= 40 && d <= 44) score += 20;           // long cycles only come clean on the right edge
            }
            last = i;
        }
        return score;
    }
}
