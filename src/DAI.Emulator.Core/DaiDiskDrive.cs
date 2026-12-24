namespace DAI.Emulator.Core;

/// <summary>One mini-floppy drive: a disk image, the head position and the sensors the controller can read.</summary>
public sealed class DaiDiskDrive
{
    public DaiHfeImage? Image { get; private set; }
    public int Track { get; private set; }
    public bool Ready => Image is not null;
    public bool Track0 => Track == 0;
    public string? FileName { get; private set; }

    /// <summary>Raised when a disk is inserted or ejected.</summary>
    public event Action? ImageChanged;
    public void Insert(DaiHfeImage image, string? name = null) { Image = image; FileName = name; ImageChanged?.Invoke(); }
    public void Eject() { Image = null; FileName = null; ImageChanged?.Invoke(); }

    /// <summary>One step pulse; inward moves the head to a higher track number.</summary>
    public long Steps { get; private set; }
    public void Step(bool inward)
    {
        Steps++;
        int max = Image is null ? 79 : Math.Max(Image.Tracks - 1, 39);
        Track = inward ? Math.Min(Track + 1, max) : Math.Max(Track - 1, 0);
    }
}
