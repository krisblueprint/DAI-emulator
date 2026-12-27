using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiPaddleTests
{
    // The firmware's own routine (ROM EBC1): select, enable, 8253 counter 0 mode 0 = FFFF, trigger with a read of FD01, latch until the count is stable.
    private static byte[] ReadProgram(byte select)
    {
        var l = new List<byte> { 0x3E, (byte)(select | 8), 0x32, 0x06, 0xFD, 0x01, 0x06, 0xFC, 0x3E, 0x30, 0x02, 0x21, 0xFF, 0xFF, 0x22, 0x00, 0xFC, 0x3A, 0x01, 0xFD };
        int loop = 0x1000 + l.Count;
        l.AddRange(new byte[] { 0xEB, 0x3E, 0x00, 0x02, 0x2A, 0x00, 0xFC, 0x7C, 0xBA, 0xC2, (byte)loop, (byte)(loop >> 8), 0x7D, 0xBB, 0xC2, (byte)loop, (byte)(loop >> 8), 0x22, 0x00, 0x80, 0x76 });
        return l.ToArray();
    }

    private static int Measure(int select, byte position)
    {
        var m = new DaiMachine();
        m.Reset();
        m.Paddles.Set(select, position);
        m.Bus.Load(0x1000, ReadProgram((byte)select));
        m.Cpu.PC = 0x1000; m.Cpu.InterruptsEnabled = false;
        for (int i = 0; i < 20000 && !m.Cpu.Halted; i++) m.Step();
        Assert.True(m.Cpu.Halted);
        return 65535 - (m.Bus.Read(0x8000) | (m.Bus.Read(0x8001) << 8));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(0, 128)] [InlineData(1, 255)] [InlineData(3, 64)] [InlineData(4, 200)] [InlineData(5, 255)]
    public void The_8253_counts_for_the_length_of_the_selected_pulse(int select, int position)
    {
        Assert.Equal(DaiPaddles.PulseClocks((byte)position), Measure(select, (byte)position));
    }

    [Fact]
    public void Pulse_grows_with_the_paddle_position()
    {
        Assert.True(Measure(0, 0) < Measure(0, 100));
        Assert.True(Measure(0, 100) < Measure(0, 255));
    }

    [Fact]
    public void Fire_buttons_are_bits_4_and_5_of_the_input_port()
    {
        var m = new DaiMachine();
        m.Reset();
        m.Step();
        Assert.Equal(0, m.Bus.Read(0xFD00) & 0x30);
        m.Paddles.ButtonA = true; m.Step();
        Assert.Equal(0x10, m.Bus.Read(0xFD00) & 0x30);
        m.Paddles.ButtonB = true; m.Step();
        Assert.Equal(0x30, m.Bus.Read(0xFD00) & 0x30);
    }
}
