using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiTapeImageTests
{
    [Fact]
    public void BytesSurviveTheTripThroughTheCassetteSignal()
    {
        var data = new byte[300];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 37 + 11);
        data[0] = 0x30; data[1] = 0x00; data[299] = 0xFF;
        var back = DaiTapeImage.FromWav(DaiTapeImage.ToWav(data));
        Assert.Equal(data, back);
    }

    [Fact]
    public void SignalSurvivesAWavFileAtAnotherSampleRate()
    {
        var data = new byte[] { 0x30, 0, 5, 0x53, 0x41, 0x4C, 0x49, 0x45, 0x4E, 0xE5, 0x07, 0x0B, 0x00, 0xFF };
        var wav = DaiTapeImage.ToWav(data);
        var again = DaiWav.Parse(wav.ToBytes());
        Assert.Equal(DaiTapeImage.Rate, again.SampleRate);
        Assert.Equal(data, DaiTapeImage.FromWav(again));
    }

    [Fact]
    public void ARecordingWithoutLeaderIsRejected()
    {
        var silence = new DaiWav(new float[5000], 44100);
        Assert.Throws<FormatException>(() => DaiTapeImage.FromWav(silence));
    }
}
