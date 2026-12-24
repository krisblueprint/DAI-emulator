using Xunit;
using DAI.Emulator.Core;

namespace DAI.Emulator.Tests;

public class Dai8255DceTests
{
    [Fact]
    public void ExternalPortCBit7CanClearFirmwareWaitCondition()
    {
        var ppi = new Dai8255();
        ppi.Write(0xFE03, 0x98);
        ppi.Write(0xFE03, 0x07);
        ppi.Write(0xFE03, 0x01);
        ppi.Write(0xFE03, 0x05);
        ppi.Write(0xFE03, 0x04);
        ppi.SetDceInputs(0xFF, 0xFF, 0x7F);
        Assert.Equal(0, ppi.Read(0xFE02) & 0x80);
    }

    [Fact]
    public void ExternalPortCBit7HighKeepsFirmwareWaitCondition()
    {
        var ppi = new Dai8255();
        ppi.Write(0xFE03, 0x98);
        ppi.SetDceInputs(0xFF, 0xFF, 0xFF);
        Assert.Equal(0x80, ppi.Read(0xFE02) & 0x80);
    }
}
