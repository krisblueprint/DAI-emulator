using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiDiskTests
{
    [Fact]
    public void Pio8255_BitSetReset_AndModeWrite()
    {
        var pio = new Pio8255();
        pio.Reset();
        pio.Write(3, 0x80);          // mode 0, all outputs
        pio.Write(2, 0x00);
        pio.Write(3, 0x07);          // PC3 = 1
        Assert.Equal(0x08, pio.DriveC.Value & 0x08);
        pio.Write(3, 0x06);          // PC3 = 0
        Assert.Equal(0, pio.DriveC.Value & 0x08);
    }

    [Fact]
    public void Disk_boot_without_image_does_not_crash()
    {
        var machine = new DaiMachine();
        var fw = new byte[4096];
        machine.AttachDisk(fw);
        Assert.NotNull(machine.Disk);
        Assert.Null(machine.DiskFirmwareNote);
        machine.Disk!.RunUntil(100000);
    }

    [Fact]
    public void Firmware_8KB_gets_a_note()
    {
        var machine = new DaiMachine();
        machine.AttachDisk(new byte[8192]);
        Assert.NotNull(machine.DiskFirmwareNote);
    }

    [Fact]
    public void Firmware_4KB_defaults_to_MFM_without_image()
    {
        var machine = new DaiMachine();
        var fw = new byte[4096]; fw[0x0ED9] = 0xFE; fw[0x0EDA] = 0x01;
        var board = machine.AttachDisk(fw);
        Assert.Equal(0x01, board.Read(0x0EDA));   // no (FM) image in drive 0: 640K mode
    }

    [Fact]
    public void Drive_steps_between_tracks_and_reports_track0()
    {
        var d = new DaiDiskDrive();
        Assert.True(d.Track0);
        d.Step(true); d.Step(true);
        Assert.Equal(2, d.Track);
        d.Step(false); d.Step(false); d.Step(false);
        Assert.True(d.Track0);
    }
}
