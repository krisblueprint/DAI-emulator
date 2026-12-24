using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiCassetteTests {
    [Fact] public void WavRoundTripKeepsSamples(){
        var src=new DaiWav(new float[]{0f,0.5f,-0.5f,0.8f,-0.8f},22050);
        var back=DaiWav.Parse(src.ToBytes());
        Assert.Equal(22050,back.SampleRate);
        Assert.Equal(5,back.Samples.Length);
        for(int i=0;i<5;i++) Assert.True(Math.Abs(src.Samples[i]-back.Samples[i])<0.001f);
    }
    [Fact] public void ParseRejectsGarbage(){
        bool threw=false; try{ DaiWav.Parse(new byte[]{1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16}); }catch(Exception){ threw=true; } Assert.True(threw);
    }
    [Fact] public void MotorFollowsControlBits(){
        var c=new DaiCassette();
        c.OnControlWrite(0x30); Assert.False(c.MotorOn);
        c.OnControlWrite(0x20); Assert.True(c.MotorOn);
        c.OnControlWrite(0x10); Assert.True(c.MotorOn);
        c.OnControlWrite(0x30); Assert.False(c.MotorOn);
    }
    [Fact] public void PlaybackOnlyAdvancesWithMotorOn(){
        var c=new DaiCassette();
        c.Insert(new DaiWav(Enumerable.Repeat(0.5f,44100).ToArray(),44100),"t");
        c.Advance(100000); Assert.Equal(0,c.Position);
        c.OnControlWrite(0x20); c.Advance(100000); Assert.True(c.Position>0);
        Assert.True(c.InputHigh);
        c.Rewind(); Assert.Equal(0,c.Position);
    }
    [Fact] public void RecordingProducesSquareWaveAndIsClearable(){
        var c=new DaiCassette();
        Assert.False(c.HasRecording);
        c.OnControlWrite(0x20);
        for(int i=0;i<10;i++){ c.Advance(2000); c.OnControlWrite((byte)(0x20|(i&1))); }
        Assert.True(c.HasRecording);
        var wav=DaiWav.Parse(c.RenderRecording());
        Assert.Contains(wav.Samples,s=>s>0.5f); Assert.Contains(wav.Samples,s=>s<-0.5f);
        c.ClearRecording(); Assert.False(c.HasRecording);
    }
    [Fact] public void MachineExposesCassetteInput(){
        var m=new DaiMachine();
        Assert.NotNull(m.Cassette);
    }
    [Fact] public void TakeAudioDeliversPassedTapeOnlyOnce(){
        var c=new DaiCassette();
        var data=Enumerable.Range(0,44100).Select(i=>i/44100f).ToArray();
        c.Insert(new DaiWav(data,44100),"t");
        var buf=new float[8192];
        Assert.Equal(0,c.TakeAudio(buf));                 // motor off
        c.OnControlWrite(0x20); c.Advance(DaiClock.CpuHz/10);
        int n=c.TakeAudio(buf);
        Assert.True(n>4000&&n<4800);
        Assert.Equal(0,c.TakeAudio(buf));                 // nothing new
        c.Advance(DaiClock.CpuHz/10); c.DiscardAudio();
        Assert.Equal(0,c.TakeAudio(buf));
    }
    [Fact] public void ActivityCountersFollowSignalChanges(){
        var c=new DaiCassette();
        c.OnControlWrite(0x30); Assert.Equal(0,c.OutputEdges);            // motor off: nothing counts
        c.OnControlWrite(0x20); c.OnControlWrite(0x21); c.OnControlWrite(0x20);
        Assert.Equal(2,c.OutputEdges); Assert.True(!c.SignalLevel(true));
        var tape=new DaiCassette();
        tape.Insert(new DaiWav(new float[]{0.5f,-0.5f,0.5f,-0.5f,0.5f,-0.5f,0.5f,-0.5f},44100),"t");
        tape.OnControlWrite(0x20);
        Assert.Equal(0,tape.InputEdges);
        _=tape.InputHigh; tape.Advance(DaiClock.CpuHz/44100); _=tape.InputHigh; tape.Advance(DaiClock.CpuHz/44100); _=tape.InputHigh;
        Assert.True(tape.InputEdges>=2);
    }
}
