using Silk.NET.OpenAL;

namespace DAI.Emulator.Desktop;

/// <summary>Streams mono 16-bit audio to OpenAL with a small queue of buffers.</summary>
internal sealed unsafe class OpenAlSound : ICassetteSound
{
    private const int BufferCount = 12;
    private AL? al;
    private ALContext? alc;
    private Device* device;
    private Context* context;
    private uint source;
    private readonly uint[] buffers = new uint[BufferCount];
    private readonly Stack<uint> free = new();
    private bool initialised;

    public bool Enabled { get; set; } = true;
    public bool Failed { get; private set; }

    public void Play(float[] samples, int count, int sampleRate)
    {
        if (!Enabled || Failed || count <= 0) return;
        try
        {
            if (!initialised) Init();
            if (Failed) return;
            Reclaim();
            if (free.Count == 0) return;                          // too far behind: drop this piece
            if (QueuedCount() == 0) Enqueue(new float[sampleRate / 20], sampleRate / 20, sampleRate);   // 50 ms cushion
            if (free.Count == 0) return;
            Enqueue(samples, count, sampleRate);
            al!.GetSourceProperty(source, GetSourceInteger.SourceState, out int state);
            if ((SourceState)state != SourceState.Playing) al.SourcePlay(source);
        }
        catch { Failed = true; Cleanup(); }
    }

    public void Silence()
    {
        if (!initialised || Failed) return;
        try { al!.SourceStop(source); Reclaim(); } catch { }
    }

    private void Init()
    {
        initialised = true;
        try
        {
            alc = ALContext.GetApi();
            al = AL.GetApi();
            device = alc.OpenDevice("");
            if (device == null) { Failed = true; return; }
            context = alc.CreateContext(device, null);
            alc.MakeContextCurrent(context);
            source = al.GenSource();
            for (int i = 0; i < BufferCount; i++) { buffers[i] = al.GenBuffer(); free.Push(buffers[i]); }
        }
        catch { Failed = true; Cleanup(); }
    }

    private int QueuedCount() { al!.GetSourceProperty(source, GetSourceInteger.BuffersQueued, out int n); return n; }

    /// <summary>Gives the buffers that have been played back to the free pool.</summary>
    private void Reclaim()
    {
        al!.GetSourceProperty(source, GetSourceInteger.BuffersProcessed, out int done);
        for (int i = 0; i < done; i++)
        {
            uint b = 0;
            al.SourceUnqueueBuffers(source, 1, &b);
            free.Push(b);
        }
    }

    private void Enqueue(float[] samples, int count, int rate)
    {
        var pcm = new short[count];
        for (int i = 0; i < count; i++) pcm[i] = (short)(Math.Clamp(samples[i], -1f, 1f) * 0.35f * short.MaxValue);   // not too loud
        uint b = free.Pop();
        fixed (short* p = pcm) al!.BufferData(b, BufferFormat.Mono16, p, count * 2, rate);
        al.SourceQueueBuffers(source, 1, &b);
    }

    private void Cleanup()
    {
        try
        {
            if (al != null && source != 0) { al.SourceStop(source); al.DeleteSource(source); source = 0; }
            if (al != null) foreach (var b in buffers) if (b != 0) al.DeleteBuffer(b);
            free.Clear();
            if (alc != null)
            {
                alc.MakeContextCurrent(null);
                if (context != null) alc.DestroyContext(context);
                if (device != null) alc.CloseDevice(device);
            }
            context = null; device = null;
        }
        catch { }
    }

    public void Dispose() { if (initialised && !Failed) Cleanup(); }
}
