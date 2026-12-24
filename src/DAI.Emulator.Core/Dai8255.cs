namespace DAI.Emulator.Core;

/// <summary>Intel 8255 PPI at FE00-FE03. MAME confirms FE00-FEFF is 8255 PIO
/// (DCE bus). External DCE pin signals must be supplied separately.</summary>
public sealed class Dai8255 : IMemoryMappedDevice, IPioPins
{
    private byte control, portA, portB, portC;
    public byte InputA { get; set; } = 0xFF;
    public byte InputB { get; set; } = 0xFF;
    public byte InputC { get; set; } = 0xFF;
    // Optional live external DCE signal source; null preserves existing behavior.
    public Func<byte>? ReadDcePortC { get; set; }
    public Func<byte>? ReadDcePortA { get; set; }
    public Func<byte>? ReadDcePortB { get; set; }
    public (byte Mask, byte Value) DriveA => (control & 0x10) == 0 ? ((byte)0xFF, portA) : ((byte)0, (byte)0);
    public (byte Mask, byte Value) DriveB => (control & 0x02) == 0 ? ((byte)0xFF, portB) : ((byte)0, (byte)0);
    public (byte Mask, byte Value) DriveC
    {
        get
        {
            byte mask = (byte)(((control & 0x08) == 0 ? 0xF0 : 0) | ((control & 0x01) == 0 ? 0x0F : 0));
            return (mask, (byte)(portC & mask));
        }
    }
    // DCE hardware updates external input pins; this model never fabricates a handshake.
    public void SetDceInputs(byte portA, byte portB, byte portC)
    { InputA = portA; InputB = portB; InputC = portC; }
    /// <summary>Raised after every write by the DAI (the card on the DCE bus reacts to it).</summary>
    public event Action? Changed;
    public byte ControlWord => control;
    public byte PortCOutput => portC;
    public Dai8255() => Reset();
    public void Reset() { control = 0x9B; portA = portB = portC = 0; }
    public byte Read(ushort address) => Decode(address) switch
    {
        0xFE00 => (control & 0x10) != 0 ? (ReadDcePortA?.Invoke() ?? InputA) : portA,
        0xFE01 => (control & 0x02) != 0 ? (ReadDcePortB?.Invoke() ?? InputB) : portB,
        0xFE02 => (byte)((((control & 0x08) != 0 ? (ReadDcePortC?.Invoke() ?? InputC) : portC) & 0xF0) |
                         (((control & 0x01) != 0 ? (ReadDcePortC?.Invoke() ?? InputC) : portC) & 0x0F)),
        0xFE03 => control,
        _ => throw new ArgumentOutOfRangeException(nameof(address))
    };
    public void Write(ushort address, byte value)
    {
        switch (Decode(address))
        {
            case 0xFE00: portA = value; break;
            case 0xFE01: portB = value; break;
            case 0xFE02: portC = value; break;
            case 0xFE03:
                if ((value & 0x80) != 0)
                {
                    control = value;
                    portA = portB = portC = 0;
                }
                else
                {
                    int bit = (value >> 1) & 7;
                    byte mask = (byte)(1 << bit);
                    portC = (byte)((value & 1) != 0 ? portC | mask : portC & ~mask);
                }
                break;
            default: throw new ArgumentOutOfRangeException(nameof(address));
        }
        Changed?.Invoke();
    }
    private static ushort Decode(ushort address) =>
        (address & 0xFF00) == 0xFE00 ? (ushort)(address & 0xFF03) : address;
    public void Tick(int cycles) { if (cycles < 0) throw new ArgumentOutOfRangeException(nameof(cycles)); }
}
