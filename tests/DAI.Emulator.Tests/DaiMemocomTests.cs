using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiMemocomTests {
    private static byte[] FakeRom(){var r=new byte[0x800];r[0]=0xC3;r[1]=0x00;r[2]=0xF4;return r;}
    [Fact] public void NewTapeIsEmpty(){
        var t=new DaiMdcrTape();
        Assert.Equal(0,t.UsedCells);Assert.Equal(DaiMdcrTape.Cells,t.Data.Length);
    }
    [Fact] public void TapeSaveAndLoadRoundTrip(){
        var t=new DaiMdcrTape();t.Data[10]=1;t.Data[11]=0;t.Data[500]=1;
        var ms=new MemoryStream();t.Save(ms);ms.Position=0;
        var l=DaiMdcrTape.Load(ms);
        Assert.Equal(t.Data,l.Data);Assert.Equal(501,l.UsedCells);
    }
    [Fact] public void TapeWithWrongMagicIsRejected(){
        var ms=new MemoryStream(new byte[100]);
        Assert.Throws<FormatException>(()=>DaiMdcrTape.Load(ms));
    }
    [Fact] public void TapeWithTooFewCellsIsRejected(){
        var ms=new MemoryStream();ms.Write("DAIMDCR1"u8);ms.Write(BitConverter.GetBytes(5));ms.Position=0;
        Assert.Throws<FormatException>(()=>DaiMdcrTape.Load(ms));
    }
    [Fact] public void RomMustStartWithAJumpIntoTheXbusWindow(){
        var m=new DaiMachine();
        m.LoadMemocomRom(FakeRom());
        Assert.Equal(0x800,m.Memocom.Rom!.Length);
        Assert.Throws<ArgumentException>(()=>m.LoadMemocomRom(new byte[0x800]));
        Assert.Throws<ArgumentException>(()=>m.LoadMemocomRom(new byte[10]));
    }
    [Fact] public void RomInA64KImageIsFoundAtF000(){
        var m=new DaiMachine();var img=new byte[0x10000];Array.Copy(FakeRom(),0,img,0xF000,0x800);
        m.LoadMemocomRom(img);
        Assert.Equal(0xC3,m.Memocom.Rom![0]);
    }
    [Fact] public void MemocomExcludesDiskAndSd(){
        var m=new DaiMachine();m.LoadMemocomRom(FakeRom());
        m.MemocomConnected=true;Assert.True(m.MemocomConnected);
        m.DiskConnected=true;Assert.False(m.MemocomConnected);
        m.MemocomConnected=true;Assert.False(m.DiskConnected);
    }
    [Fact] public void EmptyDriveReportsNoCassette(){
        var d=new DaiMdcrDrive(0);
        Assert.Equal(0x20,d.Status(0)&0x20);
    }
    [Fact] public void InsertedTapeReportsPresentAndWritable(){
        var d=new DaiMdcrDrive(0);d.Insert(new DaiMdcrTape());
        Assert.Equal(0,d.Status(0)&0x60);
        d.Tape!.WriteProtected=true;
        Assert.Equal(0x40,d.Status(0)&0x40);
    }
    [Fact] public void ForwardRunMovesOneCellPerBitTime(){
        var d=new DaiMdcrDrive(0);d.Insert(new DaiMdcrTape());
        d.SetControl(0,DaiMdcrDrive.ControlFwd);
        d.Advance((long)(DaiMdcrDrive.CyclesPerCell*100));
        Assert.InRange(d.Position,99.9,100.1);
    }
}
public class DaiMdcrSoundTests {
    [Fact] public void StoppedRecorderIsSilent(){
        var s=new DaiMdcrSound();var b=new float[882];
        s.Mix(b,882,false,false,false,false);
        Assert.All(b,x=>Assert.Equal(0f,x));Assert.False(s.Audible);
    }
    [Fact] public void RunningMotorMakesSoundAndFadesOut(){
        var s=new DaiMdcrSound();var b=new float[4410];
        s.Mix(b,4410,true,false,false,false);
        Assert.Contains(b,x=>Math.Abs(x)>0.01f);Assert.True(s.Audible);
        for(int i=0;i<20;i++){Array.Clear(b);s.Mix(b,4410,false,false,false,false);}
        Assert.False(s.Audible);
    }
    [Fact] public void DataAddsLoudnessAndStaysInRange(){
        var a=new float[4410];var d=new float[4410];
        new DaiMdcrSound().Mix(a,4410,true,false,false,false);
        new DaiMdcrSound().Mix(d,4410,true,false,true,true);
        Assert.True(d.Max(Math.Abs)>a.Max(Math.Abs));Assert.True(d.Max(Math.Abs)<0.6f);
    }
}
