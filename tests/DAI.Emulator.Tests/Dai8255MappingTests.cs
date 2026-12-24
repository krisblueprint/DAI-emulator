using DAI.Emulator.Core;
using Xunit;

public sealed class Dai8255MappingTests
{
    [Theory]
    [InlineData(0xFE03)]
    [InlineData(0xFE43)]
    [InlineData(0xFEFF)]
    public void ControlRegisterIsMappedAndMirrored(int address)
    {
        var machine = new DaiMachine();
        Assert.Equal(0x9B, machine.Bus.Read((ushort)address));      // 8255 power-on control word; an unmapped address would read FF
    }
}
