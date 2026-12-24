using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class Dai8255Tests
{
    [Fact] public void ModeSet98AndBsrCommandsModifyPortC()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98); // PC upper input, lower output
        p.InputC = 0x80;
        p.Write(0xFE03, 0x07); // set PC3
        Assert.Equal((byte)0x88, p.Read(0xFE02));
        p.Write(0xFE03, 0x04); // reset PC2
        Assert.Equal((byte)0x88, p.Read(0xFE02));
    }
    [Fact] public void DceInputControlsPc7WhenConfiguredAsInput()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        p.SetDceInputs(0xFF, 0xFF, 0x80);
        Assert.Equal((byte)0x80, (byte)(p.Read(0xFE02) & 0x80));
        p.SetDceInputs(0xFF, 0xFF, 0x00);
        Assert.Equal((byte)0x00, (byte)(p.Read(0xFE02) & 0x80));
    }
    [Fact] public void ControlRegisterDoesNotTreatBsrAsModeSet()
    {
        var p = new Dai8255();
        p.Write(0xFE03, 0x98);
        p.Write(0xFE03, 0x01);
        Assert.Equal((byte)0x98, p.ControlWord);
        Assert.Equal((byte)0x01, (byte)(p.PortCOutput & 1));
    }
}
