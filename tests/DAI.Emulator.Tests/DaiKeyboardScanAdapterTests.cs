using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiKeyboardScanAdapterTests {
    [Fact] public void PressAndReleaseAreReflectedInParallelInput(){
        var m=new DaiMachine();
        m.KeyboardScan.SelectRow(3);
        m.KeyboardScan.SetKey(3,2,true);
        Assert.Equal(0xfb,m.Controller.ParallelInput);
        m.KeyboardScan.SetKey(3,2,false);
        Assert.Equal(0xff,m.Controller.ParallelInput);
    }
    [Fact] public void RowSelectionIsIsolated(){
        var m=new DaiMachine();
        m.KeyboardScan.SetKey(5,6,true);
        Assert.Equal(0xff,m.Controller.ParallelInput);
        m.KeyboardScan.SelectRow(5);
        Assert.Equal(0xbf,m.Controller.ParallelInput);
    }
    [Fact] public void ActiveHighDiagnosticMode(){
        var m=new DaiMachine();
        m.KeyboardScan.ActiveLow=false;
        m.KeyboardScan.SetKey(0,0,true);
        Assert.Equal(0x81,m.Controller.ParallelInput);
    }
    [Fact] public void ResetClearsKeysAndRestoresInput(){
        var m=new DaiMachine();
        m.KeyboardScan.SetKey(0,4,true);
        m.KeyboardScan.Reset();
        Assert.Equal(0xff,m.Controller.ParallelInput);
        Assert.Empty(m.Keyboard.PressedKeys());
        Assert.Equal(0,m.KeyboardScan.SelectedRow);
    }
    [Fact] public void InvalidRowIsRejected(){
        var m=new DaiMachine();
        Assert.Throws<ArgumentOutOfRangeException>(()=>m.KeyboardScan.SelectRow(8));
    }
}
