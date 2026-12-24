using System;
using System.Linq;
using System.Text;
using DAI.Emulator.Core;
using Xunit;

public class DaiRomSetLoaderTests
{
    [Fact]
    public void BinaryChipIsAccepted()
    {
        var chip = Enumerable.Repeat((byte)0x5A, 8192).ToArray();
        Assert.Equal(chip, DaiRomSetLoader.Decode(chip));
    }

    [Fact]
    public void InvalidHexChecksumIsRejected()
    {
        Assert.Throws<FormatException>(() => DaiRomSetLoader.Decode(Encoding.ASCII.GetBytes(":0100000001FF\n:00000001FF\n")));
    }

    [Fact]
    public void AssemblyUsesExplicitChipOrder()
    {
        var result = DaiRomSetLoader.Assemble(
            Enumerable.Repeat((byte)0x73, 8192).ToArray(),
            Enumerable.Repeat((byte)0x71, 8192).ToArray(),
            Enumerable.Repeat((byte)0x72, 8192).ToArray());
        Assert.Equal(24576, result.Length);
        Assert.Equal((byte)0x73, result[0]);
        Assert.Equal((byte)0x71, result[8192]);
        Assert.Equal((byte)0x72, result[16384]);
    }
}
