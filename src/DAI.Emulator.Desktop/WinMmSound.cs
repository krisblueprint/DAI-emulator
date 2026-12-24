using System.Runtime.InteropServices;

namespace DAI.Emulator.Desktop;

/// <summary>Fallback for Windows when OpenAL is not available: the waveOut API.</summary>
internal sealed class WinMmSound : ICassetteSound
{
    private const int CallbackNull = 0, WaveMapper = -1, WhdrDone = 1, MaxQueued = 12;
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx { public ushort Tag, Channels; public uint SamplesPerSec, AvgBytesPerSec; public ushort BlockAlign, BitsPerSample, Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr { public IntPtr Data; public uint BufferLength, BytesRecorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr h, int device, ref WaveFormatEx fmt, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr h);

    private IntPtr device;
    private int rate;
    private bool failed;
    private readonly List<IntPtr> queue = new();
    private static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();

    public bool Enabled { get; set; } = true;
    public bool Failed => failed;

    public void Play(float[] samples, int count, int sampleRate)
    {
        if (!Enabled || failed || count <= 0 || !OperatingSystem.IsWindows()) return;
        try
        {
            if (device == IntPtr.Zero || rate != sampleRate) Open(sampleRate);
            if (device == IntPtr.Zero) return;
            Collect();
            if (queue.Count >= MaxQueued) return;                 // too far behind: drop this piece
            Submit(samples, count);
        }
        catch { failed = true; Close(); }
    }

    /// <summary>Stops the sound at once (tape stopped, sound switched off).</summary>
    public void Silence() { try { if (device != IntPtr.Zero) { waveOutReset(device); Collect(); } } catch { } }

    private void Open(int sampleRate)
    {
        Close();
        var fmt = new WaveFormatEx { Tag = 1, Channels = 1, SamplesPerSec = (uint)sampleRate, BitsPerSample = 16, BlockAlign = 2, AvgBytesPerSec = (uint)sampleRate * 2 };
        if (waveOutOpen(out device, WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, CallbackNull) != 0) { device = IntPtr.Zero; failed = true; return; }
        rate = sampleRate;
        Submit(new float[sampleRate / 20], sampleRate / 20);       // 50 ms of silence as a cushion
    }

    private void Submit(float[] samples, int count)
    {
        var bytes = count * 2;
        var data = Marshal.AllocHGlobal(bytes);
        var pcm = new short[count];
        for (int i = 0; i < count; i++) pcm[i] = (short)(Math.Clamp(samples[i], -1f, 1f) * 0.35f * short.MaxValue);   // not too loud
        Marshal.Copy(pcm, 0, data, count);
        var hdr = Marshal.AllocHGlobal(HdrSize);
        Marshal.StructureToPtr(new WaveHdr { Data = data, BufferLength = (uint)bytes }, hdr, false);
        if (waveOutPrepareHeader(device, hdr, HdrSize) != 0 || waveOutWrite(device, hdr, HdrSize) != 0) { Free(hdr, false); return; }
        queue.Add(hdr);
    }

    private void Collect()
    {
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            var h = Marshal.PtrToStructure<WaveHdr>(queue[i]);
            if ((h.Flags & WhdrDone) == 0) continue;
            Free(queue[i], true); queue.RemoveAt(i);
        }
    }

    private void Free(IntPtr hdr, bool prepared)
    {
        var h = Marshal.PtrToStructure<WaveHdr>(hdr);
        if (prepared) waveOutUnprepareHeader(device, hdr, HdrSize);
        Marshal.FreeHGlobal(h.Data); Marshal.FreeHGlobal(hdr);
    }

    private void Close()
    {
        if (device == IntPtr.Zero) return;
        waveOutReset(device);
        foreach (var h in queue) Free(h, true);
        queue.Clear();
        waveOutClose(device); device = IntPtr.Zero;
    }

    public void Dispose() { try { Close(); } catch { } }
}
