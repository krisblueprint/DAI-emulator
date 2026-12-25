using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiPrinterTests {
    private static DaiPrinter Connected(){var p=new DaiPrinter{Connected=true};return p;}
    private static void Send(DaiPrinter p,params byte[] bytes){foreach(var b in bytes)p.Receive(b);}
    private static void Send(DaiPrinter p,string text){foreach(char c in text)p.Receive((byte)c);}
    [Fact] public void DisconnectedPrinterLosesEverything(){
        var p=new DaiPrinter();Send(p,"HELLO");
        Assert.True(p.IsEmpty);Assert.Equal(0,p.BytesReceived);
    }
    [Fact] public void CrLfIsOneLineEnd(){
        var p=Connected();Send(p,"AB\r\nCD\r\n");
        Assert.Equal("AB\nCD\n",p.Text);
    }
    [Fact] public void LoneCrAndLoneLfEachEndALine(){
        var p=Connected();Send(p,"A\rB\nC");
        Assert.Equal("A\nB\nC",p.Text);
    }
    [Fact] public void FormFeedAtTheStartIsIgnoredAndLaterStartsANewPage(){
        var p=Connected();Send(p,0x0C);Send(p,"A\r\n");Send(p,0x0C);Send(p,"B");
        Assert.Equal("A\n\fB",p.Text);
    }
    [Fact] public void BackspaceErasesTheLastCharacterOfTheLine(){
        var p=Connected();Send(p,"AB");Send(p,0x08);Send(p,"C");
        Assert.Equal("AC",p.Text);
    }
    [Fact] public void BackspaceAtTheStartOfALineDoesNotEraseThePreviousLine(){
        var p=Connected();Send(p,"A\r\n");Send(p,0x08);Send(p,"B");
        Assert.Equal("A\nB",p.Text);
    }
    [Fact] public void TabGoesToTheNextMultipleOfEight(){
        var p=Connected();Send(p,"A");Send(p,0x09);Send(p,"B");
        Assert.Equal("A       B",p.Text);
    }
    [Fact] public void CodesThatAreNotTextAreSkippedAndCounted(){
        var p=Connected();Send(p,0x01,0x80,0xFF,0x7F);
        Assert.True(p.IsEmpty);Assert.Equal(4,p.SkippedBytes);Assert.Equal(4,p.BytesReceived);
    }
    [Fact] public void ClearEmptiesThePaperAndRaisesChanged(){
        var p=Connected();Send(p,"A");int changes=0;p.Changed+=()=>changes++;long v=p.Version;
        p.Clear();
        Assert.True(p.IsEmpty);Assert.Equal(1,changes);Assert.True(p.Version>v);Assert.Equal(0,p.BytesReceived);
    }
    [Fact] public void ChangedIsRaisedForEveryByte(){
        var p=Connected();int changes=0;p.Changed+=()=>changes++;Send(p,"ABC");
        Assert.Equal(3,changes);
    }
    [Fact] public void AFullPaperDropsTheOldestLines(){
        var p=Connected();string line=new string('X',99)+"\r\n";
        for(int i=0;i<DaiPrinter.MaxChars/50;i++)Send(p,line);          // twice the capacity
        Send(p,"LAST");
        Assert.True(p.Text.Length<=DaiPrinter.MaxChars);Assert.EndsWith("LAST",p.Text);Assert.StartsWith("X",p.Text);
    }
    [Fact] public void TheSerialTransmitRegisterOfTheMachineReachesThePrinter(){
        var m=new DaiMachine();m.Printer.Connected=true;
        m.Bus.Write(0xFF06,(byte)'A');m.Bus.Write(0xFFF6,(byte)'B');
        Assert.Equal("AB",m.Printer.Text);
    }
}
public class Tms5501SerialTests {
    [Fact] public void TransmitBufferWriteRaisesTheSerialEventAndTheBufferEmptyInterrupt(){
        var c=new Tms5501();byte got=0;int n=0;c.SerialByteSent+=b=>{got=b;n++;};
        c.Write(0xFF06,0x41);
        Assert.Equal(1,n);Assert.Equal(0x41,got);Assert.Equal(0x20,c.PendingMask);
    }
    [Fact] public void RateRegisterIsKept(){
        var c=new Tms5501();c.Write(0xFF05,0xC0);
        Assert.Equal(0xC0,c.RateRegister);
    }
}
