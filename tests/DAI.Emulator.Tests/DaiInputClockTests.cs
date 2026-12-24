using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiInputClockTests {
    [Fact] public void MatrixContainsEightRowsAndSevenColumns(){
        var k=new DaiKeyboardMatrix();
        k.SetKey(2,4,true);k.SetKey(2,6,true);
        Assert.True(k.IsPressed(2,4));Assert.Equal(0xaf,k.SampleRow(2));
        Assert.Equal(0xff,k.SampleRow(1));Assert.Equal(2,k.PressedKeys().Count);
        k.SetKey(2,4,false);Assert.Equal(0xbf,k.SampleRow(2));
        k.ReleaseAll();Assert.Empty(k.PressedKeys());
    }
    [Fact] public void InvalidKeyPositionsRejected(){
        var k=new DaiKeyboardMatrix();
        Assert.Throws<ArgumentOutOfRangeException>(()=>k.SetKey(8,0,true));
        Assert.Throws<ArgumentOutOfRangeException>(()=>k.SetKey(0,7,true));
    }
    [Fact] public void ClockAccumulatesAcrossInstructionBoundaries(){
        var c=new DaiClock();Assert.Equal(0,c.Advance(39999));
        Assert.Equal(1,c.Advance(5));Assert.Equal(4,c.CyclesIntoFrame);
        Assert.Equal(3,c.Advance(120000));Assert.Equal(4,c.CyclesIntoFrame);
        Assert.Equal(4,c.FrameCount);
    }
    [Fact] public void MachineStepAdvancesClock(){
        var m=new DaiMachine();m.LoadDevelopmentProgram(0,new byte[]{0x00,0x76});
        Assert.Equal(4,m.Step());Assert.Equal(4,m.Clock.TotalCycles);
        Assert.Equal(7,m.Step());Assert.Equal(11,m.Clock.TotalCycles);
        Assert.Equal(0,m.Step());Assert.Equal(11,m.Clock.TotalCycles);
    }
}
