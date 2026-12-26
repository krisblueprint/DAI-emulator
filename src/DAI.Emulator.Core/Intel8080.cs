namespace DAI.Emulator.Core;

/// <summary>Intel 8080 instruction core. Interrupt delivery is driven by the host machine.</summary>
public interface ICpuBus
{
    byte Read(ushort address);
    void Write(ushort address,byte value);
    byte Input(byte port);
    void Output(byte port,byte value);
    void Tick(int cycles);
}

public sealed class Intel8080
{
    private readonly ICpuBus bus;
    public byte A, B, C, D, E, H, L;
    public ushort PC, SP;
    public bool Z, S, P, CY, AC, Halted, InterruptsEnabled;
    private int eiDelay;
    public long Cycles { get; private set; }
    /// <summary>Number of interrupts the CPU has accepted (the debugger watches this).</summary>
    public long InterruptCount { get; private set; }
    public Intel8080(ICpuBus bus) => this.bus = bus;

    // ---- 8085 extensions (RIM, SIM and the RST 5.5/6.5/7.5 inputs); off for the DAI's own 8080 ----
    /// <summary>Enables the 8085 instructions RIM/SIM and the extra interrupt inputs.</summary>
    public bool Is8085 { get; set; }
    public bool Sid { get; set; }                       // serial input pin
    public bool Sod { get; private set; }               // serial output pin
    public bool Rst55Level { get; set; }                // level-sensitive input
    public bool Rst65Level { get; set; }                // level-sensitive input
    private bool rst75Latch, mask55 = true, mask65 = true, mask75 = true;
    /// <summary>A rising edge on RST 7.5.</summary>
    public void PulseRst75() => rst75Latch = true;
    /// <summary>Wait states: lets the clock run on to the given cycle count.</summary>
    public void StallTo(long cycle) { if (cycle > Cycles) Cycles = cycle; }
    private byte ReadRim() => (byte)((Sid?0x80:0)|(rst75Latch?0x40:0)|(Rst65Level?0x20:0)|(Rst55Level?0x10:0)|(InterruptsEnabled?0x08:0)|(mask75?4:0)|(mask65?2:0)|(mask55?1:0));
    private void WriteSim(byte a)
    {
        if((a&0x08)!=0){mask55=(a&1)!=0;mask65=(a&2)!=0;mask75=(a&4)!=0;}
        if((a&0x10)!=0)rst75Latch=false;
        if((a&0x40)!=0)Sod=(a&0x80)!=0;
    }
    private int Service8085Interrupt()
    {
        if(!InterruptsEnabled)return 0;
        ushort vector;
        if(rst75Latch&&!mask75){rst75Latch=false;vector=0x3C;}
        else if(Rst65Level&&!mask65)vector=0x34;
        else if(Rst55Level&&!mask55)vector=0x2C;
        else return 0;
        InterruptCount++;InterruptsEnabled=false;eiDelay=0;Halted=false;Push(PC);PC=vector;
        Cycles+=12;bus.Tick(12);return 12;
    }
    public void Reset() { A=B=C=D=E=H=L=0; PC=SP=0; Z=S=P=CY=AC=Halted=InterruptsEnabled=false;eiDelay=0;Cycles=0;rst75Latch=false;mask55=mask65=mask75=true;Sod=false; }
    public ushort HL { get => (ushort)((H<<8)|L); set { H=(byte)(value>>8); L=(byte)value; } }
    private ushort BC { get => (ushort)((B<<8)|C); set { B=(byte)(value>>8);C=(byte)value; } }
    private ushort DE { get => (ushort)((D<<8)|E); set { D=(byte)(value>>8);E=(byte)value; } }
    private byte Next() { byte v=bus.Read(PC);PC++;return v; }
    private ushort NextWord() { byte lo=Next(),hi=Next();return (ushort)(lo|(hi<<8)); }
    private static bool Parity(byte b) { b^=(byte)(b>>4);b^=(byte)(b>>2);b^=(byte)(b>>1);return (b&1)==0; }
    private void Zsp(byte v) { Z=v==0;S=(v&128)!=0;P=Parity(v); }
    private byte R(int i) => i switch {0=>B,1=>C,2=>D,3=>E,4=>H,5=>L,6=>bus.Read(HL),7=>A,_=>throw new ArgumentOutOfRangeException(nameof(i))};
    private void W(int i,byte v) { switch(i) {case 0:B=v;break;case 1:C=v;break;case 2:D=v;break;case 3:E=v;break;case 4:H=v;break;case 5:L=v;break;case 6:bus.Write(HL,v);break;case 7:A=v;break;} }
    private ushort Pair(int i) => i switch {0=>BC,1=>DE,2=>HL,3=>SP,_=>0};
    private void PairSet(int i,ushort v) { switch(i) {case 0:BC=v;break;case 1:DE=v;break;case 2:HL=v;break;case 3:SP=v;break;} }
    private void Push(ushort v) { bus.Write(--SP,(byte)(v>>8));bus.Write(--SP,(byte)v); }
    private ushort Pop() { byte lo=bus.Read(SP++),hi=bus.Read(SP++);return (ushort)(lo|(hi<<8)); }
    private byte Flags() => (byte)((S?128:0)|(Z?64:0)|(AC?16:0)|(P?4:0)|2|(CY?1:0));
    private void SetFlags(byte f) { S=(f&128)!=0;Z=(f&64)!=0;AC=(f&16)!=0;P=(f&4)!=0;CY=(f&1)!=0; }
    private void Add(byte v,int carry=0) { int x=A+v+carry;AC=((A&15)+(v&15)+carry)>15;CY=x>255;A=(byte)x;Zsp(A); }
    private void Sub(byte v,int borrow=0) { int x=A-v-borrow;AC=(A&15)>=((v&15)+borrow);CY=x<0;A=(byte)x;Zsp(A); }
    private void Compare(byte v) { byte a=A;Sub(v);A=a; }
    private void Logic(byte v,int kind) { bool ac=kind==0&&((A|v)&8)!=0;A=kind switch {0=>(byte)(A&v),1=>(byte)(A^v),_=>(byte)(A|v)};CY=false;AC=ac;Zsp(A); }
    private bool Condition(int i) => i switch {0=>!Z,1=>Z,2=>!CY,3=>CY,4=>!P,5=>P,6=>!S,7=>S,_=>false};
    private void Arithmetic(int op,byte value) { switch(op) {case 0:Add(value);break;case 1:Add(value,CY?1:0);break;case 2:Sub(value);break;case 3:Sub(value,CY?1:0);break;case 4:Logic(value,0);break;case 5:Logic(value,1);break;case 6:Logic(value,2);break;case 7:Compare(value);break;} }
    public bool RequestInterrupt(byte rstVector) {
        if(!InterruptsEnabled || rstVector>7)return false;
        InterruptCount++;InterruptsEnabled=false;eiDelay=0;Halted=false;Push(PC);PC=(ushort)(rstVector*8);Cycles+=11;bus.Tick(11);return true;
    }
    public int Step() {
        if(Is8085){int irq=Service8085Interrupt();if(irq!=0)return irq;}
        if(Halted)return 0;
        ushort start=PC;byte op=Next();int t;
        if(op>=0x40 && op<=0x7f) {
            if(op==0x76){Halted=true;t=7;}
            else {int dst=(op>>3)&7,src=op&7;W(dst,R(src));t=(dst==6||src==6)?7:5;}
        }
        else if(op>=0x80 && op<=0xbf) {int src=op&7;Arithmetic((op>>3)&7,R(src));t=src==6?7:4;}
        else if((op&0xc7)==0x06) {int r=(op>>3)&7;W(r,Next());t=r==6?10:7;}
        else if((op&0xc7)==0x04) {int r=(op>>3)&7;byte a=R(r),v=(byte)(a+1);AC=(a&15)==15;W(r,v);Zsp(v);t=r==6?10:5;}
        else if((op&0xc7)==0x05) {int r=(op>>3)&7;byte a=R(r),v=(byte)(a-1);AC=(a&15)!=0;W(r,v);Zsp(v);t=r==6?10:5;}
        else if((op&0xcf)==0x01) {PairSet((op>>4)&3,NextWord());t=10;}
        else if((op&0xcf)==0x03) {int r=(op>>4)&3;PairSet(r,(ushort)(Pair(r)+1));t=5;}
        else if((op&0xcf)==0x0b) {int r=(op>>4)&3;PairSet(r,(ushort)(Pair(r)-1));t=5;}
        else if((op&0xcf)==0x09) {int x=HL+Pair((op>>4)&3);CY=x>65535;HL=(ushort)x;t=10;}
        else if((op&0xc7)==0xc7) {Push(PC);PC=(ushort)(op&0x38);t=11;}
        else if((op&0xc7)==0xc0) {if(Condition((op>>3)&7)){PC=Pop();t=11;}else t=5;}
        else if((op&0xc7)==0xc2) {ushort target=NextWord();if(Condition((op>>3)&7))PC=target;t=10;}
        else if((op&0xc7)==0xc4) {ushort target=NextWord();if(Condition((op>>3)&7)){Push(PC);PC=target;t=17;}else t=11;}
        else if((op&0xcf)==0xc5) {int r=(op>>4)&3;Push(r==3?(ushort)((A<<8)|Flags()):Pair(r));t=11;}
        else if((op&0xcf)==0xc1) {int r=(op>>4)&3;ushort v=Pop();if(r==3){A=(byte)(v>>8);SetFlags((byte)v);}else PairSet(r,v);t=10;}
        else if((op&0xc7)==0xc6) {Arithmetic((op>>3)&7,Next());t=7;}
        else switch(op) {
            case 0x20 when Is8085:A=ReadRim();t=4;break;
            case 0x30 when Is8085:WriteSim(A);t=4;break;
            case 0x00:case 0x08:case 0x10:case 0x18:case 0x20:case 0x28:case 0x30:case 0x38:t=4;break; // undocumented NOP aliases
            case 0x02:bus.Write(BC,A);t=7;break;
            case 0x12:bus.Write(DE,A);t=7;break;
            case 0x0a:A=bus.Read(BC);t=7;break;
            case 0x1a:A=bus.Read(DE);t=7;break;
            case 0x07:CY=(A&128)!=0;A=(byte)((A<<1)|(A>>7));t=4;break;
            case 0x0f:CY=(A&1)!=0;A=(byte)((A>>1)|(A<<7));t=4;break;
            case 0x17:{bool c=CY;CY=(A&128)!=0;A=(byte)((A<<1)|(c?1:0));t=4;break;}
            case 0x1f:{bool c=CY;CY=(A&1)!=0;A=(byte)((A>>1)|(c?128:0));t=4;break;}
            case 0x22:{ushort addr=NextWord();bus.Write(addr,L);bus.Write((ushort)(addr+1),H);t=16;break;}
            case 0x2a:{ushort addr=NextWord();L=bus.Read(addr);H=bus.Read((ushort)(addr+1));t=16;break;}
            case 0x32:bus.Write(NextWord(),A);t=13;break;
            case 0x3a:A=bus.Read(NextWord());t=13;break;
            case 0x27:{int correction=0;bool carry=CY;if((A&15)>9||AC)correction|=6;if(A>0x99||CY){correction|=0x60;carry=true;}int sum=A+correction;AC=((A&15)+(correction&15))>15;A=(byte)sum;CY=carry;Zsp(A);t=4;break;}
            case 0x2f:A=(byte)~A;t=4;break;
            case 0x37:CY=true;t=4;break;
            case 0x3f:CY=!CY;t=4;break;
            case 0xc3:case 0xcb:PC=NextWord();t=10;break;
            case 0xc9:case 0xd9:PC=Pop();t=10;break;
            case 0xcd:case 0xdd:case 0xed:case 0xfd:{ushort target=NextWord();Push(PC);PC=target;t=17;break;}
            case 0xd3:bus.Output(Next(),A);t=10;break;
            case 0xdb:A=bus.Input(Next());t=10;break;
            case 0xe3:{byte lo=bus.Read(SP),hi=bus.Read((ushort)(SP+1));bus.Write(SP,L);bus.Write((ushort)(SP+1),H);L=lo;H=hi;t=18;break;}
            case 0xe9:PC=HL;t=5;break;
            case 0xeb:(D,H)=(H,D);(E,L)=(L,E);t=5;break;
            case 0xf9:SP=HL;t=5;break;
            case 0xf3:InterruptsEnabled=false;eiDelay=0;t=4;break;
            case 0xfb:eiDelay=2;t=4;break;
            default:PC=start;throw new NotSupportedException($"Opcode {op:X2} at {start:X4}");
        }
        Cycles+=t;bus.Tick(t);
        if(eiDelay>0 && --eiDelay==0)InterruptsEnabled=true;
        return t;
    }
}
