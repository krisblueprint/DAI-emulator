using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class CpuTests {
    [Fact] public void MviAddAndHalt() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x3e,0x2a,0x06,0x01,0x80,0x76});
        Assert.Equal(7,m.Step());Assert.Equal(0x2a,m.Cpu.A);
        Assert.Equal(7,m.Step());Assert.Equal(1,m.Cpu.B);
        Assert.Equal(4,m.Step());Assert.Equal(43,m.Cpu.A);
        Assert.Equal(7,m.Step());Assert.True(m.Cpu.Halted);Assert.Equal(25,m.Cpu.Cycles);
    }
    [Fact] public void CallAndReturn() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x31,0x00,0x20,0xcd,0x08,0x00,0x76,0x00,0xc9});
        m.Step();m.Step();Assert.Equal(8,m.Cpu.PC);Assert.Equal(0x1ffe,m.Cpu.SP);
        m.Step();Assert.Equal(6,m.Cpu.PC);Assert.Equal(0x2000,m.Cpu.SP);
    }
    [Fact] public void UndocumentedNopAlias() {
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x08});
        Assert.Equal(4,m.Step());Assert.Equal(1,m.Cpu.PC);
    }
}
