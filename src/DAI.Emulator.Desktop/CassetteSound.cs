namespace DAI.Emulator.Desktop;

public interface ICassetteSound : IDisposable
{
    bool Enabled { get; set; }
    bool Failed { get; }
    void Play(float[] samples, int count, int sampleRate);
    void Silence();
}

/// <summary>Plays the tape signal while a cassette is loading. Uses OpenAL (Windows, Linux, macOS);
/// if that is not available on Windows it falls back to waveOut. When no sound device can be
/// opened it silently does nothing.</summary>
public sealed class CassetteSound : ICassetteSound
{
    private readonly OpenAlSound openAl = new();
    private readonly WinMmSound winMm = new();
    private bool enabled = true;

    public bool Enabled { get => enabled; set { enabled = value; openAl.Enabled = value; winMm.Enabled = value; } }
    public bool Failed => openAl.Failed && (winMm.Failed || !OperatingSystem.IsWindows());

    public void Play(float[] samples, int count, int sampleRate)
    {
        if (!openAl.Failed) { openAl.Play(samples, count, sampleRate); return; }
        if (OperatingSystem.IsWindows()) winMm.Play(samples, count, sampleRate);
    }
    public void Silence() { openAl.Silence(); winMm.Silence(); }
    public void Dispose() { openAl.Dispose(); winMm.Dispose(); }
}
