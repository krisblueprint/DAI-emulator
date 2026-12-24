using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiSdCardTests
{
    [Fact]
    public void Sd_dos_and_disk_drive_exclude_each_other()
    {
        var m = new DaiMachine();
        m.AttachDisk(new byte[4096]);
        m.DiskConnected = true;
        Assert.True(m.DiskConnected);
        m.SdConnected = true;
        Assert.True(m.SdConnected);
        Assert.False(m.DiskConnected);
        m.DiskConnected = true;
        Assert.True(m.DiskConnected);
        Assert.False(m.SdConnected);
    }

    [Fact]
    public void Rom_is_visible_at_F000_only_when_sd_dos_is_connected()
    {
        var m = new DaiMachine();
        var image = new byte[2048];
        image[0] = 0xC3; image[1] = 0x12; image[2] = 0xF1;
        m.LoadSdRom(image);
        Assert.Equal(0xFF, m.Bus.Read(0xF000));
        m.SdConnected = true;
        Assert.Equal(0xC3, m.Bus.Read(0xF000));
        m.SdConnected = false;
        Assert.Equal(0xFF, m.Bus.Read(0xF000));
    }

    [Fact]
    public void A_64_KB_image_is_accepted_with_the_code_at_F000()
    {
        var m = new DaiMachine();
        var image = new byte[65536];
        image[0xF000] = 0xC3; image[0xF002] = 0xF1;
        m.LoadSdRom(image);
        m.SdConnected = true;
        Assert.Equal(0xC3, m.Bus.Read(0xF000));
    }
}

public class DaiSdRomCheckTests
{
    [Fact]
    public void A_file_that_is_no_sd_dos_rom_is_refused()
    {
        var m = new DaiMachine();
        var junk = new byte[2048]; junk[0] = 0x75;
        Assert.Throws<ArgumentException>(() => m.LoadSdRom(junk));
        Assert.Null(m.Sd.Rom);
    }
}
