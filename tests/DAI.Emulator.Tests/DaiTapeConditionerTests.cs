using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiTapeConditionerTests
{
    private static float[] Tape(bool invert, float level, int seed)
    {
        var bytes = new byte[] { 0x30, 0x00, 0x05, 0x41, 0x42, 0x43, 0x55, 0xAA, 0x0F, 0xF0 };
        var wav = DaiTapeImage.ToWav(bytes);
        var rnd = new Random(seed);
        var x = new float[wav.Samples.Length];
        for (int i = 0; i < x.Length; i++)
            x[i] = (wav.Samples[i] * level + 0.3f * level * (float)(rnd.NextDouble() - 0.5)) * (invert ? -1 : 1) + 0.002f;
        return x;
    }

    [Theory]
    [InlineData(false, 0.9f)]
    [InlineData(false, 0.05f)]
    public void Decodes_after_cleaning(bool invert, float level)
    {
        var clean = DaiTapeConditioner.Clean(Tape(invert, level, 1), 44100);
        var bytes = DaiTapeImage.FromWav(new DaiWav(clean, 44100));
        Assert.Equal(new byte[] { 0x30, 0x00, 0x05, 0x41, 0x42, 0x43, 0x55, 0xAA, 0x0F, 0xF0 }, bytes.ToArray());
    }
}

public class DaiPlainTextTests
{
    [Fact]
    public void Listing_is_text_and_tape_image_is_not()
    {
        Assert.True(DaiTapeImage.IsPlainText("1     PRINT \"HI\"\r\n10    GOTO 1\r\n"u8));
        Assert.False(DaiTapeImage.IsPlainText(new byte[] { 0x30, 0x00, 0x03, 0x41, 0x42, 0x43 }));
        Assert.False(DaiTapeImage.IsPlainText(ReadOnlySpan<byte>.Empty));
    }
}
