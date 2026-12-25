namespace DAI.Emulator.Core;
/// <summary>Incremental TMS5501 model: parallel port latches and five timer channels.
/// No unverified register-address map or UART protocol is assumed.</summary>
public sealed class Tms5501 : IMemoryMappedDevice {
    // Register interface at FF00-FF0F (mirrored up to FFFF), following MAME tms5501.cpp.
    private byte command,output;
    private readonly bool[] oneShot=new bool[5];
    private bool xi7,sense;
    public Func<byte,byte>? ReadKeyboard {get;set;}
    /// <summary>Raised for every byte the firmware writes to the serial transmit buffer (RS232 output, e.g. a printer).</summary>
    public event Action<byte>? SerialByteSent;
    /// <summary>The last value written to the communication rate register (baud rate bits).</summary>
    public byte RateRegister {get;private set;}
    void IMemoryMappedDevice.Tick(int cycles){}
    public byte Read(ushort address) {
        switch(address&15) {
            case 0: pending[4]=false; return 0;
            case 1: {byte v=ReadKeyboard?.Invoke(output)??0; return (command&4)!=0?(byte)((v&0x7f)|(xi7?0x80:0)):v;}
            case 2: return Acknowledge();
            case 3: return (byte)(0x14|((PendingMask&InterruptMask)!=0?0x20:0)); // TX empty, serial idle
            default: return 0xff;
        }
    }
    public void Write(ushort address,byte value) {
        switch(address&15) {
            case 4:
                command=value;
                if((value&1)!=0){Array.Clear(pending);Array.Clear(enabled);pending[5]=true;}
                break;
            case 5: RateRegister=value; break;
            case 6: SerialByteSent?.Invoke(value); pending[5]=true; break; // transmit completes immediately (the byte goes to the serial device)
            case 7: output=value; ParallelOutput=value; break;
            case 8: InterruptMask=value; break;
            case >=9 and <=13: {
                int t=(address&15)-9;
                if(value==0){pending[TimerVectors[t]]=true;enabled[t]=false;break;}
                periods[t]=remaining[t]=value*128; enabled[t]=true; oneShot[t]=true;
                break;
            }
        }
    }
    private byte Acknowledge() {
        for(int i=0;i<8;i++) if(pending[i]&&(InterruptMask&(1<<i))!=0){pending[i]=false;return (byte)(0xc7|(i<<3));}
        return 0xc7;
    }
    public void SetXi7(bool high) { if((command&4)!=0&&high&&!xi7)pending[7]=true; xi7=high; }
    public void SetSense(bool high) { if(high&&!sense)pending[2]=true; sense=high; }
    /// <summary>Delivers an interrupt only when the firmware enabled it (command bit 3).</summary>
    public void Poll(Intel8080 cpu) { if((command&8)!=0)TryServiceInterrupt(cpu); }
    private readonly int[] remaining=new int[5];
    private readonly int[] periods=new int[5];
    private readonly bool[] enabled=new bool[5];
    private readonly bool[] pending=new bool[8];
    // DAI manual: timer 1->RST0, timer 2->RST1, timer 3->RST3,
    // timer 4->RST6, timer 5/auxiliary->RST7.
    private static readonly byte[] TimerVectors={0,1,3,6,7};
    public byte ParallelOutput {get;private set;}
    public byte ParallelInput {get;set;}=0xff;
    public byte InterruptMask {get;set;}=0xff;
    public byte PendingMask {
        get {byte value=0;for(int i=0;i<8;i++)if(pending[i])value|=(byte)(1<<i);return value;}
    }
    public void WriteParallel(byte value)=>ParallelOutput=value;
    public void ConfigureTimerCycles(int timer,int periodCycles,bool active=true){
        Validate(timer);if(periodCycles<1||periodCycles>2_000_000)throw new ArgumentOutOfRangeException(nameof(periodCycles));
        oneShot[timer]=false;periods[timer]=periodCycles;remaining[timer]=periodCycles;enabled[timer]=active;
    }
    public void Tick(int cycles){
        if(cycles<0)throw new ArgumentOutOfRangeException(nameof(cycles));
        for(int i=0;i<5;i++){
            if(!enabled[i])continue;
            long left=(long)remaining[i]-cycles;
            if(left>0){remaining[i]=(int)left;continue;}
            if(i!=4||(command&4)==0)pending[TimerVectors[i]]=true;
            if(oneShot[i]){enabled[i]=false;continue;}
            long overshoot=-left;
            remaining[i]=periods[i]-(int)(overshoot%periods[i]);
        }
    }
    public void RaiseInterrupt(byte rstVector){if(rstVector>7)throw new ArgumentOutOfRangeException(nameof(rstVector));pending[rstVector]=true;}
    public bool TryServiceInterrupt(Intel8080 cpu){
        ArgumentNullException.ThrowIfNull(cpu);
        for(byte vector=0;vector<8;vector++){
            if(!pending[vector]||(InterruptMask&(1<<vector))==0)continue;
            if(!cpu.RequestInterrupt(vector))return false;
            pending[vector]=false;return true;
        }
        return false;
    }
    public void Reset(){
        Array.Clear(remaining);Array.Clear(periods);Array.Clear(enabled);Array.Clear(pending);
        ParallelOutput=0;ParallelInput=0xff;InterruptMask=0xff;
        Array.Clear(oneShot);command=output=0;xi7=sense=false;
    }
    private static void Validate(int timer){if(timer is <0 or >4)throw new ArgumentOutOfRangeException(nameof(timer));}
}
