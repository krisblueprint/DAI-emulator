using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class CpuExtendedTests {
    [Fact] public void MemoryIncrementDoesNotChangeCarry() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x21,0x00,0x10,0x36,0xff,0x34,0x76});
        m.Step();m.Step();m.Cpu.CY=true;m.Step();
        Assert.Equal(0,m.Bus.Read(0x1000));Assert.True(m.Cpu.Z);Assert.True(m.Cpu.CY);
    }
    [Fact] public void ConditionalCallAndReturn() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x31,0x00,0x20,0x3e,0x00,0xfe,0x00,0xcc,0x0c,0x00,0x76,0x00,0x3c,0xc9});
        for(int i=0;i<6;i++)m.Step();
        Assert.Equal(1,m.Cpu.A);Assert.Equal(10,m.Cpu.PC);
    }
    [Fact] public void EiIsDelayedOneInstruction() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0xfb,0x00,0x76});
        m.Step();Assert.False(m.Cpu.InterruptsEnabled);m.Step();Assert.True(m.Cpu.InterruptsEnabled);
    }
    [Fact] public void AllOpcodesCanBeDecoded() {
        for(int op=0;op<256;op++) {
            var m=new DaiMachine();m.Cpu.SP=0x2000;m.Cpu.HL=0x3000;
            m.LoadDevelopmentProgram(0,new byte[]{(byte)op,0,0,0});
            m.Step();
        }
    }
}
