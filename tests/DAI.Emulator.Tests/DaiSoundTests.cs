using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiSoundTests
{
    private static int Crossings(float[] b, int n)
    {
        int c = 0;
        for (int i = 1; i < n; i++) if ((b[i - 1] < 0) != (b[i] < 0)) c++;
        return c;
    }

    [Fact]
    public void Mode3_counter_makes_a_square_wave_at_the_right_pitch()
    {
        var m = new DaiMachine();
        m.Bus.Write(0xFC03, 0x36);            // counter 0, LSB+MSB, mode 3
        m.Bus.Write(0xFC00, 0xD0);            // 2000 = 1 kHz at 2 MHz
        m.Bus.Write(0xFC00, 0x07);
        m.Bus.Write(0xFD04, 0x0F);            // channel 0 at full volume
        m.Bus.Write(0xFD05, 0x00);
        int cycles = 0;
        while (cycles < 200_000) cycles += m.StepSoundOnly();
        var buf = new float[8192];
        int n = m.Sound.TakeAudio(buf);
        Assert.True(n > 4000);
        int c = Crossings(buf, n);                         // 0.1 s: 100 periods = 200 crossings
        Assert.True(c >= 195 && c <= 205, "crossings " + c);
    }

    [Fact]
    public void Volume_zero_is_silent()
    {
        var m = new DaiMachine();
        m.Bus.Write(0xFC03, 0x36); m.Bus.Write(0xFC00, 0xD0); m.Bus.Write(0xFC00, 0x07);
        m.Bus.Write(0xFD04, 0x00); m.Bus.Write(0xFD05, 0x00);
        int cycles = 0;
        while (cycles < 100_000) cycles += m.StepSoundOnly();
        var buf = new float[8192];
        int n = m.Sound.TakeAudio(buf);
        float max = 0; for (int i = 0; i < n; i++) max = Math.Max(max, Math.Abs(buf[i]));
        Assert.True(max < 1e-6f);
    }

    [Fact]
    public void Counter_can_be_read_back_after_latch()
    {
        var m = new DaiMachine();
        m.Bus.Write(0xFC03, 0x74);            // counter 1, LSB+MSB, mode 2
        m.Bus.Write(0xFC01, 0x00); m.Bus.Write(0xFC01, 0x10);
        m.Pit.Advance(100);
        m.Bus.Write(0xFC03, 0x40);            // latch counter 1
        int v = m.Bus.Read(0xFC01) | (m.Bus.Read(0xFC01) << 8);
        Assert.True(v < 0x1000 && v > 0x1000 - 120, "value " + v);
    }
}

public class DaiDiskSoundTests
{
    [Fact]
    public void Only_data_ticks_make_sound_no_motor_noise()
    {
        var s = new DaiDiskSound();
        var buf = new float[882];
        for (int i = 0; i < 50; i++) { Array.Clear(buf); s.Mix(buf, 882, true, 0); }
        Assert.True(buf.Max(Math.Abs) == 0f, "motor alone must be silent");
        Array.Clear(buf); s.Mix(buf, 882, true, 2);
        Assert.True(buf.Max(Math.Abs) > 0.05f);
        for (int i = 0; i < 10; i++) { Array.Clear(buf); s.Mix(buf, 882, true, 0); }
        Assert.True(buf.Max(Math.Abs) < 0.001f, "ticks die away");
        Array.Clear(buf); s.Mix(buf, 882, true, 0, 1f, false, 1);
        Assert.True(buf.Max(Math.Abs) > 0.03f);
    }
}
