namespace DAI.Emulator.Core;

/// <summary>The .dai tape image: the bytes of one tape recording, as the DAI sends them. On tape this is a leader of short cycles,
/// a preamble of nine bits (101010101), the bytes most significant bit first, and a closing tone. A bit is two cycles of the
/// square wave: "1" = long then short, "0" = short then long. The numbers below are those of the tools that write .dai files
/// (checked against .wav files made with them: the edges agree to the sample).</summary>
public static class DaiTapeImage
{
    public const int Rate = 44100;
    private const int Short = 26, Long = 42, LeaderCycles = 3952, TrailerPairs = 74, StartSilence = 88, EndSilence = 22078;
    private const int TrailerHigh = 25, TrailerLow = 18;

    /// <summary>Builds the cassette signal for the bytes of a .dai file.</summary>
    public static DaiWav ToWav(ReadOnlySpan<byte> dai)
    {
        var s = new List<float>(dai.Length * 8 * (Short + Long) + 200_000);
        void Silence(int n) { for (int i = 0; i < n; i++) s.Add(-1f); }
        void Cycle(int n) { int high = (n + 1) / 2; for (int i = 0; i < high; i++) s.Add(1f); for (int i = high; i < n; i++) s.Add(-1f); }
        void Bit(bool one) { if (one) { Cycle(Long); Cycle(Short); } else { Cycle(Short); Cycle(Long); } }
        Silence(StartSilence);
        for (int i = 0; i < LeaderCycles; i++) Cycle(Short);
        foreach (bool b in new[] { true, false, true, false, true, false, true, false, true }) Bit(b);
        foreach (byte value in dai) for (int bit = 7; bit >= 0; bit--) Bit(((value >> bit) & 1) != 0);
        for (int i = 0; i < TrailerPairs; i++) { Cycle(TrailerHigh); Cycle(TrailerLow); }
        Cycle(Long);
        Silence(EndSilence);
        return new DaiWav(s.ToArray(), Rate);
    }

    /// <summary>Reads the bytes of a recording back from a cassette signal (the first recording on the tape).</summary>
    public static byte[] FromWav(DaiWav wav)
    {
        var edges = new List<int>();                                   // positions of the rising edges
        var x = wav.Samples;
        for (int i = 1; i < x.Length; i++) if (x[i - 1] <= 0 && x[i] > 0) edges.Add(i);
        double perSample = 1.0 / wav.SampleRate;
        // Cycle classes by length: short ~0.59 ms, long ~0.95 ms; the closing tone is shorter than a short cycle.
        double shortMax = 0.00077, tone = 0.00050;
        var cycles = new List<char>();
        for (int i = 1; i < edges.Count; i++)
        {
            double len = (edges[i] - edges[i - 1]) * perSample;
            cycles.Add(len < tone ? 'T' : len < shortMax ? 'S' : len < 0.0016 ? 'L' : 'X');
        }
        int k = 0;
        while (k < cycles.Count - 100 && !(cycles[k] == 'L' && Run(cycles, k - 40, k, 'S'))) k++;     // the first long cycle after a leader
        if (k >= cycles.Count - 100) throw new FormatException("Geen DAI-opname (kopstuk) gevonden in dit geluid.");
        var bits = new List<bool>();
        for (; k + 1 < cycles.Count; k += 2)
        {
            if (cycles[k] == 'L' && cycles[k + 1] == 'S') bits.Add(true);
            else if (cycles[k] == 'S' && cycles[k + 1] == 'L') bits.Add(false);
            else break;
        }
        var bytes = new List<byte>();
        for (int i = 9; i + 8 <= bits.Count; i += 8)
        {
            int v = 0;
            for (int b = 0; b < 8; b++) v = (v << 1) | (bits[i + b] ? 1 : 0);
            bytes.Add((byte)v);
        }
        return bytes.ToArray();
    }

    private static bool Run(List<char> c, int from, int to, char ch)
    {
        if (from < 0) from = 0;
        for (int i = from; i < to; i++) if (c[i] != ch) return false;
        return to - from >= 10;
    }

    /// <summary>True when a .dai file is plain text (a BASIC listing) and not a tape recording: only printable ASCII, tab, CR and LF.
    /// A real recording starts with a type byte and a 00 byte.</summary>
    public static bool IsPlainText(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return false;
        foreach (byte b in data)
            if (!(b == 0x09 || b == 0x0A || b == 0x0D || (b >= 0x20 && b <= 0x7E))) return false;
        return true;
    }

    /// <summary>Decodes the first recording of a WAV (after cleaning the signal) and returns its bytes when that is a plain-text listing; otherwise null.</summary>
    public static byte[]? TryDecodePlainText(DaiWav wav)
    {
        try
        {
            var bytes = FromWav(new DaiWav(DaiTapeConditioner.Clean(wav.Samples, wav.SampleRate), wav.SampleRate)).ToArray();
            return IsPlainText(bytes) ? bytes : null;
        }
        catch (Exception) { return null; }
    }
}
