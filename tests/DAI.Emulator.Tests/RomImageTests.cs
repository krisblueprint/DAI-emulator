using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class RomImageTests {
    [Fact] public void LogicalRomMapsFixedAndFourBanks() {
        var bytes=new byte[RomImage.Length];bytes[0]=0x11;
        for(int i=0;i<4;i++)bytes[0x2000+i*0x1000]=(byte)(0x20+i);
        var rom=RomImage.Parse(bytes);var machine=new DaiMachine();machine.MountRom(rom);
        Assert.Equal(0x11,machine.Bus.Read(0xC000));
        for(int i=0;i<4;i++){machine.Bus.SelectRomBank(i);Assert.Equal(0x20+i,machine.Bus.Read(0xE000));}
        Assert.Equal(64,rom.Sha256.Length);
    }
    [Fact] public void WrongSizeRejected() => Assert.Throws<ArgumentException>(()=>RomImage.Parse(new byte[8192]));
    [Fact] public void LimitedExecutionStopsAtHalt() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x00,0x76});
        var r=m.RunLimited(100);Assert.Equal(2,r.Instructions);Assert.True(r.Halted);Assert.Equal(11,r.Cycles);
    }
}
