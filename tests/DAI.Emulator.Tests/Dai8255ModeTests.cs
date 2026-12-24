using Xunit;
using DAI.Emulator.Core;

namespace DAI.Emulator.Tests;

public class Dai8255ModeTests
{
    [Fact]
    public void Control98MakesUpperPortCInputAndLowerPortCOutput()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        p.SetDceInputs(0xFF, 0xFF, 0x80);
        p.Write(0xFE03, 0x07); // BSR sets PC3, an output in this mode
        Assert.Equal(0x88, p.Read(0xFE02));
        p.SetDceInputs(0xFF, 0xFF, 0x00);
        Assert.Equal(0x08, p.Read(0xFE02));
    }

    [Fact]
    public void BitSetResetDoesNotReplaceModeWord()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        p.Write(0xFE03, 0x07);
        Assert.Equal(0x98, p.ControlWord);
    }
}
