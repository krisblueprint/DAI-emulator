using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiDiscreteIoTests {
    [Fact] public void Fd00ExposesCassetteInputBitSeven(){
        var m=new DaiMachine();Assert.Equal(0x3f,m.Bus.Read(0xFD00)&0xbf);
        m.DiscreteIo.CassetteInputHigh=true;Assert.Equal(0xbf,m.Bus.Read(0xFD00)&0xbf);
    }
    [Fact] public void Fd00Bit6IsARandomBit(){
        var m=new DaiMachine();int ones=0;
        for(int i=0;i<4000;i++) if((m.Bus.Read(0xFD00)&0x40)!=0) ones++;
        Assert.True(ones>1700 && ones<2300);
    }
    [Fact] public void Fd04AndFd05CaptureSoundWrites(){
        var m=new DaiMachine();m.Bus.Write(0xFD04,0x12);m.Bus.Write(0xFD05,0x34);
        Assert.Equal(0x12,m.DiscreteIo.Sound0);Assert.Equal(0x34,m.DiscreteIo.Sound1);
        Assert.Equal(2,m.DiscreteIo.SoundWrites);
    }
}
