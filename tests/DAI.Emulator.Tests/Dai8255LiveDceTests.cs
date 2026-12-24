using Xunit;
using DAI.Emulator.Core;
namespace DAI.Emulator.Tests;
public class Dai8255LiveDceTests
{
    [Fact]
    public void LiveExternalPortCInputIsSampledOnEachRead()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        byte external = 0xFF;
        p.ReadDcePortC = () => external;
        Assert.Equal(0x80, p.Read(0xFE02) & 0x80);
        external = 0x7F;
        Assert.Equal(0, p.Read(0xFE02) & 0x80);
    }
    [Fact]
    public void NoExternalProviderPreservesCurrentDefault()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        Assert.Equal(0x80, p.Read(0xFE02) & 0x80);
    }
}
