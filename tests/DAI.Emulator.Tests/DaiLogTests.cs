using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiLogTests
{
    [Fact]
    public void Identical_messages_are_merged_and_errors_counted()
    {
        var log = new DaiLog();
        log.Error("Disk 0", "CRC-fout"); log.Error("Disk 0", "CRC-fout"); log.Info("DAI", "ok");
        Assert.Equal(2, log.Entries.Count);
        Assert.Equal(2, log.Entries[0].Repeat);
        Assert.Equal(2, log.ErrorCount);
        log.Clear();
        Assert.Equal(0, log.ErrorCount);
    }
}
