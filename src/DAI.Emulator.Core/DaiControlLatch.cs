namespace DAI.Emulator.Core;
/// <summary>DAI output latch FD06 (IC32): bits 7 and 6 select the upper ROM.
/// Other output bits are retained, but their peripherals are not emulated here.</summary>
public sealed class DaiControlLatch : IMemoryMappedDevice {
    private readonly MemoryBus bus;
    public const ushort Address=0xFD06;
    public byte Value {get;private set;}
    public bool CassetteOutput => (Value&1)!=0;
    public bool CassetteMotor1Enabled => (Value&0x10)==0;
    public bool CassetteMotor2Enabled => (Value&0x20)==0;
    /// <summary>Raised after every write, with the written value.</summary>
    public event Action<byte>? ValueWritten;
    public DaiControlLatch(MemoryBus bus){this.bus=bus;}
    public byte Read(ushort address) => 0xff; // Output-only latch; readback not established.
    public void Write(ushort address,byte value){
        if(address!=Address)throw new ArgumentOutOfRangeException(nameof(address));
        Value=value;
        // IC71 selected when bit7=0; IC72 when bit7=1.
        // Bit6 selects lower/upper 4 KiB half of the selected 8 KiB ROM.
        bus.SelectRomBank(((value>>7)&1)*2+((value>>6)&1));
        ValueWritten?.Invoke(value);
    }
    public void Tick(int cycles) { }
    public void Reset(){Value=0;bus.SelectRomBank(0);}
}
