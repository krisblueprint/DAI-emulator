using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiRomSwitchTests {
    [Theory]
    [InlineData(0x00,0)] [InlineData(0x40,1)]
    [InlineData(0x80,2)] [InlineData(0xc0,3)]
    public void Fd06ControlsRomBank(byte value,int bank){
        var m=new DaiMachine();m.Bus.Write(0xFD06,value);
        Assert.Equal(bank,m.Bus.SelectedRomBank);Assert.Equal(value,m.Control.Value);
    }
    [Fact] public void ThreeChipImagesMapIntoCorrectWindows(){
        var fixedChip=new byte[8192];var chip71=new byte[8192];var chip72=new byte[8192];
        Array.Fill(fixedChip,(byte)0x73);
        Array.Fill(chip71,(byte)0x10,0,4096);Array.Fill(chip71,(byte)0x11,4096,4096);
        Array.Fill(chip72,(byte)0x20,0,4096);Array.Fill(chip72,(byte)0x21,4096,4096);
        var m=new DaiMachine();m.MountRom(DaiRomChips.Assemble(fixedChip,chip71,chip72));
        Assert.Equal(0x73,m.Bus.Read(0xC000));
        byte[] control={0,0x40,0x80,0xc0};byte[] expected={0x10,0x11,0x20,0x21};
        for(int i=0;i<4;i++){m.Bus.Write(0xFD06,control[i]);Assert.Equal(expected[i],m.Bus.Read(0xE000));}
    }
    [Fact] public void CpuCanSwitchBanksThroughMemoryMappedSta(){
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x3e,0xc0,0x32,0x06,0xfd,0x76});
        m.RunLimited(10);Assert.Equal(3,m.Bus.SelectedRomBank);
    }
    [Fact] public void CassetteMotorBitsAreLatched(){
        var m=new DaiMachine();m.Bus.Write(0xFD06,0x31);
        Assert.True(m.Control.CassetteOutput);
        Assert.False(m.Control.CassetteMotor1Enabled);
        Assert.False(m.Control.CassetteMotor2Enabled);
    }
}
