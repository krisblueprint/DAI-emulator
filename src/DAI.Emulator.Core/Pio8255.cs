namespace DAI.Emulator.Core;

/// <summary>Which pins of an 8255 are driven as outputs, and with what value.</summary>
public interface IPioPins
{
    (byte Mask, byte Value) DriveA { get; }
    (byte Mask, byte Value) DriveB { get; }
    (byte Mask, byte Value) DriveC { get; }
}

/// <summary>An 8255 in mode 0 (all the DAI disk link needs: the handshake is done in software on port C).
/// Input pins read the level of the connected line; output pins read back their latch.</summary>
public sealed class Pio8255 : IPioPins
{
    private byte control = 0x9B, a, b, c;
    public Func<byte> LineA { get; set; } = () => 0;
    public Func<byte> LineB { get; set; } = () => 0;
    public Func<byte> LineC { get; set; } = () => 0;
    public byte Control => control;

    public void Reset() { control = 0x9B; a = b = c = 0; }

    public byte Read(int register) => (register & 3) switch
    {
        0 => (control & 0x10) != 0 ? LineA() : a,
        1 => (control & 0x02) != 0 ? LineB() : b,
        2 => ReadC(),
        _ => 0xFF
    };

    private byte ReadC()
    {
        byte lines = LineC();
        byte upper = (control & 0x08) != 0 ? (byte)(lines & 0xF0) : (byte)(c & 0xF0);
        byte lower = (control & 0x01) != 0 ? (byte)(lines & 0x0F) : (byte)(c & 0x0F);
        return (byte)(upper | lower);
    }

    public void Write(int register, byte value)
    {
        switch (register & 3)
        {
            case 0: a = value; break;
            case 1: b = value; break;
            case 2: c = value; break;
            default:
                if ((value & 0x80) != 0) { control = value; a = b = c = 0; }
                else
                {
                    byte mask = (byte)(1 << ((value >> 1) & 7));
                    c = (byte)((value & 1) != 0 ? c | mask : c & ~mask);
                }
                break;
        }
    }

    public (byte Mask, byte Value) DriveA => (control & 0x10) == 0 ? ((byte)0xFF, a) : ((byte)0, (byte)0);
    public (byte Mask, byte Value) DriveB => (control & 0x02) == 0 ? ((byte)0xFF, b) : ((byte)0, (byte)0);
    public (byte Mask, byte Value) DriveC
    {
        get
        {
            byte mask = (byte)(((control & 0x08) == 0 ? 0xF0 : 0) | ((control & 0x01) == 0 ? 0x0F : 0));
            return (mask, (byte)(c & mask));
        }
    }
}

/// <summary>The cable between the DAI's 8255 (DCE bus) and the 8255 in the disk unit: the ports are wired straight through.
/// A line that nobody drives reads 0; when both ends drive it, the low level wins.</summary>
public sealed class DaiDceLink
{
    private readonly IPioPins dai, slave;
    public DaiDceLink(IPioPins dai, IPioPins slave) { this.dai = dai; this.slave = slave; }
    private static byte Resolve((byte Mask, byte Value) x, (byte Mask, byte Value) y)
    {
        byte driven = (byte)(x.Mask | y.Mask);
        byte value = (byte)((x.Value | ~x.Mask) & (y.Value | ~y.Mask));
        return (byte)(value & driven);
    }
    public byte A() => Resolve(dai.DriveA, slave.DriveA);
    public byte B() => Resolve(dai.DriveB, slave.DriveB);
    public byte C() => Resolve(dai.DriveC, slave.DriveC);
}
