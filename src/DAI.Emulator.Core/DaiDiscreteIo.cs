namespace DAI.Emulator.Core;
/// <summary>First documented discrete I/O address endpoints. This is a diagnostic stub,
/// not a complete paddle, sound, RS232 or cassette electrical model.</summary>
public sealed class DaiDiscreteIo : IMemoryMappedDevice {
    public const ushort InputAddress=0xFD00;
    public const ushort PaddleTriggerAddress=0xFD01;
    public const ushort Sound0Address=0xFD04;
    public const ushort Sound1Address=0xFD05;
    public bool CassetteInputHigh {get;set;}
    public byte InputOtherBits {get;set;}=0x7f;
    public byte LastPaddleTrigger {get;private set;}
    public byte Sound0 {get;private set;}
    public byte Sound1 {get;private set;}
    public long PaddleTriggerWrites {get;private set;}
    public long SoundWrites {get;private set;}
    /// <summary>Raised when FD01 is accessed: the paddle timers start.</summary>
    public Action? PaddleTriggered {get;set;}
    // Bit 6 of FD00 is the "random generator" of the DAI (sheet 7: a transistor noise source sampled by a flip-flop, RP1). Every read
    // gives a new, independent bit; games such as Phoenix read it several times in a row to build random numbers (enemy fire, ...).
    private uint randomState=0x2545F491;
    private bool NextRandomBit() { uint x=randomState; x^=x<<13; x^=x>>17; x^=x<<5; randomState=x; return (x&0x10000)!=0; }
    public byte Read(ushort address) { if(address==PaddleTriggerAddress)PaddleTriggered?.Invoke(); return ReadCore(address); }
    private byte ReadCore(ushort address) => address switch {
        InputAddress => (byte)((InputOtherBits&0x3f)|(NextRandomBit()?0x40:0)|(CassetteInputHigh?0x80:0)),
        _ => 0xff
    };
    public void Write(ushort address,byte value) {
        switch(address) {
            case PaddleTriggerAddress:LastPaddleTrigger=value;PaddleTriggerWrites++;PaddleTriggered?.Invoke();break;
            case Sound0Address:Sound0=value;SoundWrites++;break;
            case Sound1Address:Sound1=value;SoundWrites++;break;
        }
    }
    public void Tick(int cycles) { }
    public void Reset() {
        CassetteInputHigh=false;InputOtherBits=0x7f;LastPaddleTrigger=Sound0=Sound1=0;
        PaddleTriggerWrites=SoundWrites=0;
    }
}
