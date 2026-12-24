namespace DAI.Emulator.Core;

/// <summary>The cassette recorder on the DAI's bit-level ports, modelled like MAME's DAI driver:
/// FD00 bit 7 is high while the tape signal is above 0.01; FD06 bit 0 is the tape output (1 records -1.0,
/// 0 records +1.0); FD06 bits 4 and 5 start recorder 1 or 2 when 0. The tape only moves while a motor runs.
/// What the firmware does with these bits (the actual tape format) is left to the firmware.</summary>
public sealed class DaiCassette
{
    public const double InputThreshold = 0.01;
    private float[] samples = Array.Empty<float>();
    private int sampleRate = 44100;
    private long playCycles;                                // tape position in CPU cycles

    private readonly List<(long Cycle, bool Bit)> edges = new();
    private long recordCycles;                              // recorded tape time in CPU cycles (only while a motor runs)
    private bool outputBit, lastRecordedBit;

    public string? TapeName { get; private set; }
    public bool HasTape => samples.Length > 0;
    public bool MotorOn { get; private set; }
    public double Position => playCycles / (double)DaiClock.CpuHz;
    public double Length => samples.Length / (double)sampleRate;
    /// <summary>True once the firmware has written at least one signal change to tape.</summary>
    public bool HasRecording => edges.Count >= 2;

    private long SampleIndex => playCycles * sampleRate / DaiClock.CpuHz;

    /// <summary>The comparator that feeds FD00 bit 7.</summary>
    public bool InputHigh
    {
        get
        {
            bool high = PeekInput;
            if (high != lastInput) { lastInput = high; if (MotorOn) InputEdges++; }
            return high;
        }
    }

    private bool PeekInput { get { long i = SampleIndex; return i < samples.Length && samples[i] > InputThreshold; } }
    private bool lastInput;

    /// <summary>Signal changes the DAI has seen on the tape input (while the motor runs) and written to the tape output.
    /// They drive the activity LED; they say nothing about the tape format.</summary>
    public long InputEdges { get; private set; }
    public long OutputEdges { get; private set; }
    /// <summary>The level of the tape signal right now, for the activity LED: the input level, or the output level when writing.</summary>
    public bool SignalLevel(bool writing) => writing ? outputBit : PeekInput;

    public void Insert(DaiWav wav, string name)
    {
        ArgumentNullException.ThrowIfNull(wav);
        samples = DaiTapeConditioner.Clean(wav.Samples, wav.SampleRate); sampleRate = wav.SampleRate; TapeName = name; playCycles = 0; audioIndex = 0;
    }
    public void Eject() { samples = Array.Empty<float>(); TapeName = null; playCycles = 0; audioIndex = 0; }
    public void Rewind() { playCycles = 0; audioIndex = 0; }
    public int SampleRate => sampleRate;

    private long audioIndex;
    /// <summary>The tape signal that passed the play head since the last call (only while the motor runs a tape).
    /// If the caller lags more than the buffer holds, the oldest part is skipped.</summary>
    public int TakeAudio(float[] buffer)
    {
        long now = Math.Min(SampleIndex, samples.Length);
        if (!MotorOn || !HasTape || audioIndex > now) { audioIndex = now; return 0; }
        long start = Math.Max(audioIndex, now - buffer.Length);
        int n = (int)(now - start);
        Array.Copy(samples, start, buffer, 0, n);
        audioIndex = now;
        return n;
    }
    /// <summary>Skips the sound for the tape that has passed (fast loading).</summary>
    public void DiscardAudio() => audioIndex = Math.Min(SampleIndex, samples.Length);

    /// <summary>The machine was reset: motors off, output idle. The tape and what was recorded stay where they are.</summary>
    public void ResetState() { MotorOn = false; outputBit = false; }

    /// <summary>Called for every write to the output latch FD06.</summary>
    public void OnControlWrite(byte value)
    {
        MotorOn = (value & 0x30) != 0x30;
        bool newBit = (value & 1) != 0;
        if (MotorOn && newBit != outputBit) OutputEdges++;
        outputBit = newBit;
        if (MotorOn && (edges.Count == 0 || outputBit != lastRecordedBit)) { edges.Add((recordCycles, outputBit)); lastRecordedBit = outputBit; }
    }

    public void Advance(int cycles)
    {
        if (!MotorOn) return;
        playCycles += cycles;
        recordCycles += cycles;
    }

    public void ClearRecording() { edges.Clear(); recordCycles = 0; lastRecordedBit = false; }

    /// <summary>The recording as a WAV file. Idle time before the first signal change is left out.</summary>
    public byte[] RenderRecording(int rate = 44100, double amplitude = 0.8)
    {
        if (!HasRecording) throw new InvalidOperationException("Er is niets opgenomen.");
        long start = edges[1].Cycle;
        long Index(long cycle) => ((cycle - start) * rate + DaiClock.CpuHz - 1) / DaiClock.CpuHz; // first sample at or after the cycle
        int count = checked((int)Index(recordCycles));
        var samples = new float[Math.Max(count, 0)];
        float high = (float)amplitude;
        for (int e = 1; e < edges.Count; e++)
        {
            int from = (int)Index(edges[e].Cycle), to = e + 1 < edges.Count ? (int)Index(edges[e + 1].Cycle) : samples.Length;
            Array.Fill(samples, edges[e].Bit ? high : -high, from, Math.Max(0, Math.Min(to, samples.Length) - from));
        }
        return new DaiWav(samples, rate).ToBytes();
    }
}
