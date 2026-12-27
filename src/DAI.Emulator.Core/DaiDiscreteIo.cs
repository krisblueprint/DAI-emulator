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
    public byte Read(ushort address) { if(address==PaddleTriggerAddress)PaddleTriggered?.Invoke(); return ReadCore(address); }
    private byte ReadCore(ushort address) => address switch {
        InputAddress => (byte)((InputOtherBits&0x7f)|(CassetteInputHigh?0x80:0)),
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
