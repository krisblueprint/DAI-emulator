using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class MemoryMapTests {
    [Fact] public void RamBoundariesAndRomProtection() {
        var b=new MemoryBus();b.Write(0xBFFF,0x5a);Assert.Equal(0x5a,b.Read(0xBFFF));
        var image=new byte[0x6000];image[0]=0x42;b.LoadRom(image);
        Assert.Equal(0x42,b.Read(0xC000));b.Write(0xC000,0x99);Assert.Equal(0x42,b.Read(0xC000));
    }
    [Fact] public void FourBanksShareTheSameCpuWindow() {
        var b=new MemoryBus();var image=new byte[0x6000];
        for(int i=0;i<4;i++)image[0x2000+i*0x1000]=(byte)(0x10+i);
        b.LoadRom(image);
        for(int i=0;i<4;i++){b.SelectRomBank(i);Assert.Equal(0x10+i,b.Read(0xE000));}
        Assert.Throws<ArgumentOutOfRangeException>(()=>b.SelectRomBank(4));
    }
    [Fact] public void StaticStackRamIsSeparateFromRom() {
        var b=new MemoryBus();b.Write(0xF800,0xab);b.Write(0xF8FF,0xcd);
        Assert.Equal(0xab,b.Read(0xF800));Assert.Equal(0xcd,b.Read(0xF8FF));
        Assert.Equal(0xff,b.Read(0xF000));
    }
    [Fact] public void RejectsIncorrectRomSize() {
        var b=new MemoryBus();Assert.Throws<ArgumentException>(()=>b.LoadRom(new byte[8192]));
    }
}
