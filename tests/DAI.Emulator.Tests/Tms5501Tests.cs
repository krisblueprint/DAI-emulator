using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class Tms5501Tests {
    [Fact] public void TimerOneRaisesVectorZero(){
        var c=new Tms5501();c.ConfigureTimerCycles(0,100);
        c.Tick(99);Assert.Equal(0,c.PendingMask);
        c.Tick(1);Assert.Equal(1,c.PendingMask);
    }
    [Fact] public void TimerThreeRaisesVectorThree(){
        var c=new Tms5501();c.ConfigureTimerCycles(2,40);c.Tick(120);
        Assert.Equal(0x08,c.PendingMask);
    }
    [Fact] public void InterruptIsDeliveredOnlyWhenCpuEnablesIt(){
        var m=new DaiMachine();m.Cpu.SP=0x2000;
        m.Controller.RaiseInterrupt(3);Assert.False(m.ServicePendingInterrupt());
        m.LoadDevelopmentProgram(0,new byte[]{0xfb,0x00,0x76});m.Step();m.Step();
        Assert.True(m.ServicePendingInterrupt());Assert.Equal(0x18,m.Cpu.PC);
        Assert.Equal(0,m.Controller.PendingMask);Assert.Equal(0x1ffe,m.Cpu.SP);
    }
    [Fact] public void MaskPreventsDelivery(){
        var m=new DaiMachine();m.Cpu.SP=0x2000;m.Controller.InterruptMask=0;
        m.Controller.RaiseInterrupt(0);m.LoadDevelopmentProgram(0,new byte[]{0xfb,0x00});m.Step();m.Step();
        Assert.False(m.ServicePendingInterrupt());Assert.Equal(1,m.Controller.PendingMask);
    }
    [Fact] public void ParallelPortsAreIndependent(){
        var c=new Tms5501();c.ParallelInput=0x55;c.WriteParallel(0xaa);
        Assert.Equal(0x55,c.ParallelInput);Assert.Equal(0xaa,c.ParallelOutput);
    }
}
