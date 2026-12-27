namespace DAI.Emulator.Core;
public sealed class DaiMachine {
    public MemoryBus Bus {get;}=new();
    public Intel8080 Cpu {get;}
    public DaiKeyboardMatrix Keyboard {get;}=new();
    public DaiClock Clock {get;}=new();
    public Tms5501 Controller {get;}=new();
    /// <summary>The virtual printer on the serial (RS232) output of the TMS5501.</summary>
    public DaiPrinter Printer {get;}=new();
    public DaiKeyboardScanAdapter KeyboardScan {get;}
    public DaiControlLatch Control {get;}
    public DaiDiscreteIo DiscreteIo {get;}=new();
    public RomImage? Rom {get;private set;}
    public Dai8255 Ppi { get; } = new();
    public Pit8253 Pit { get; } = new();
    public DaiPaddles Paddles { get; } = new();
    private int pitDone;
    public DaiSound Sound { get; } = new();
    public DaiLog Log { get; } = new();
    public DaiDiskBoard? Disk { get; private set; }
    public string? DiskFirmwareNote { get; private set; }
    private double diskDebt;                                   // the DAI's elapsed time in unit cycles (the unit may be ahead after wait states)
    /// <summary>Connects a disk unit running the given SDOS firmware (8 KB) to the DCE bus.</summary>
    public DaiDiskBoard AttachDisk(byte[] firmware)
    {
        var board = Disk ?? new DaiDiskBoard();
        board.Log = Log;
        board.LoadFirmware(firmware);
        DiskFirmwareNote = null;
        if (firmware.Length > 4096)
            DiskFirmwareNote = "Deze 8 KB-firmware (SDOS 3.0) zoekt een opstartbestand '$BOOT' en is niet getest met echte 320K-schijven. Voor de 160K- en 640K-images gebruik je de 4 KB-firmware.";
        var link = new DaiDceLink(Ppi, board.Pio);
        board.Pio.LineA = link.A; board.Pio.LineB = link.B; board.Pio.LineC = link.C;
        dceLink = link;
        Disk = board; diskDebt = 0;
        DiskConnected = DiskConnected;                         // (re)apply the wiring
        return board;
    }
    private DaiDceLink? dceLink;
    private bool diskConnected;
    /// <summary>The 'switch' for the disk unit: when off the DCE bus is open and the DAI boots as without a drive.
    /// Takes effect at the next Reset.</summary>
    public bool DiskConnected
    {
        get => diskConnected;
        set { diskConnected = value; if (value) { sdConnected = false; memocomConnected = false; } ApplyXbus(); }
    }
    private StackSense? xbusRom;
    private DaiDceLink? sdLink;
    private bool sdConnected,sdWatch,memoWatch;
    private long sdStart;
    /// <summary>The SD-DOS card (Arduino with SD card and its ROM on the X-bus). Only one X-bus storage device can be connected at a time:
    /// connecting this one disconnects the disk drive and the other way round. Takes effect at the next Reset.</summary>
    public DaiSdCard Sd { get; private set; } = null!;
    public bool SdConnected
    {
        get => sdConnected;
        set { sdConnected = value; if (value) { diskConnected = false; memocomConnected = false; } ApplyXbus(); }
    }
    /// <summary>Wires the DCE port and the X-bus ROM area to the one device that is connected (or to none).</summary>
    private void ApplyXbus()
    {
        bool disk = diskConnected && dceLink is not null;
        bool sd = sdConnected && Sd.Rom is not null;
        bool memo = memocomConnected && Memocom.Rom is not null;
        sdLink ??= new DaiDceLink(Ppi, Sd);
        memocomLink ??= new DaiDceLink(Ppi, Memocom);
        Memocom.Active = memo;
        Ppi.ReadDcePortA = disk ? dceLink!.A : sd ? sdLink.A : memo ? memocomLink.A : null;
        Ppi.ReadDcePortB = disk ? dceLink!.B : sd ? sdLink.B : memo ? memocomLink.B : null;
        Ppi.ReadDcePortC = disk ? dceLink!.C : sd ? sdLink.C : memo ? memocomLink.C : null;
        if (xbusRom is not null) xbusRom.Rom = sd ? Sd.Rom : memo ? Memocom.Rom : null;
    }
    private DaiDceLink? memocomLink;
    private bool memocomConnected;
    /// <summary>The Memocom MDCR-D tape recorders with their EPROM card (X-bus) and interface (DCE). Takes effect at the next Reset; excludes the disk drive and SD-DOS.</summary>
    public DaiMemocom Memocom { get; private set; } = null!;
    public bool MemocomConnected
    {
        get => memocomConnected;
        set { memocomConnected = value; if (value) { diskConnected = false; sdConnected = false; } ApplyXbus(); }
    }
    public void LoadMemocomRom(byte[] image) { Memocom.LoadRom(image); ApplyXbus(); }
    /// <summary>Loads the SD-DOS EPROM (2 KB, or a 64 KB image with the code at F000).</summary>
    public void LoadSdRom(byte[] image) { Sd.LoadRom(image); ApplyXbus(); }
    public DaiCassette Cassette {get;}=new();
    /// <summary>The optional AM9511 maths processor (switched on with <c>Apu.Enabled</c>; the firmware notices it at the next reset).</summary>
    public DaiAm9511 Apu {get;}=new();
    public DaiMachine(){
        Cpu=new Intel8080(Bus);
        Sd=new DaiSdCard(Ppi){Log=Log};
        Memocom=new DaiMemocom(Ppi){Log=Log,Clock=()=>Clock.TotalCycles};
        Control=new DaiControlLatch(Bus);
        KeyboardScan=new DaiKeyboardScanAdapter(Keyboard,Controller);
        Bus.MapDevice(DaiControlLatch.Address,DaiControlLatch.Address,Control);
        Control.ValueWritten+=Cassette.OnControlWrite;
        Control.ValueWritten+=Paddles.SetControl;
        DiscreteIo.PaddleTriggered=()=>Paddles.Trigger(Clock.TotalCycles);
        Bus.MapDevice(0xFE00, 0xFEFF, Ppi);
        Bus.MapDevice(DaiAm9511.Start, DaiAm9511.End, Apu);
        Bus.MapDevice(0xFC00, 0xFCFF, Pit);
        // Unconnected DCE inputs read 0 in MAME; FF keeps the firmware polling FE02 bit 7 forever.
        Ppi.SetDceInputs(0,0,0);
        Bus.MapDevice(0xF000, 0xF7FF, xbusRom = new StackSense(Controller));
                Controller.ReadKeyboard=scan=>{
            int keys=0;
            for(int row=0;row<8;row++)if((scan&(1<<row))!=0)keys|=~Keyboard.SampleRow(row)&0x7f;
            return (byte)keys;
        };
        Bus.MapDevice(0xFF00, 0xFFFF, Controller);
        Controller.SerialByteSent+=Printer.Receive;
        foreach (ushort address in new ushort[]{0xFD00,0xFD01,0xFD04,0xFD05})
            Bus.MapDevice(address,address,DiscreteIo);
        Pit.Reset();
        Pit.OutputChanged=(ch,lvl,t)=>{ if(t>pitDone){Sound.Run(t-pitDone);pitDone=t;} Sound.SetLevel(ch,lvl); };
        Cpu.Reset();Control.Reset();        
    }
    public void LoadDevelopmentProgram(ushort address,byte[] program){Bus.Load(address,program);Cpu.PC=address;}
    // The DAI firmware keeps typed keys in a 4-byte ring buffer at 02BA..02BD (write pointer 02BE, read pointer 02C0).
    // Pasted text is put straight into that buffer, as the keyboard routine would, instead of pressing keys.
    private static readonly byte[] KeyRingSignature = { 0x21, 0xBA, 0x02, 0x22, 0xBE, 0x02, 0x22, 0xC0, 0x02 };   // LXI H,02BA / SHLD 02BE / SHLD 02C0 at D56A

    /// <summary>True when the mounted firmware has the known keyboard buffer, so text can be entered without pressing keys.</summary>
    public bool CanInjectKeys
    {
        get
        {
            if (Rom is null) return false;
            for (int i = 0; i < KeyRingSignature.Length; i++) if (Bus.Read((ushort)(0xD56A + i)) != KeyRingSignature[i]) return false;
            return true;
        }
    }

    /// <summary>True when the keyboard buffer is in its initial state (both pointers at the start): BASIC clears it when it asks for a new line.</summary>
    public bool KeyBufferReset => Bus.Read(0x02BE) == 0xBA && Bus.Read(0x02C0) == 0xBA;

    /// <summary>Puts one character (ASCII; Enter = 0D) in the DAI keyboard buffer when that is empty. False when the DAI has not read the previous key yet.</summary>
    public bool TryInjectKey(byte code)
    {
        int write = Bus.Read(0x02BE), read = Bus.Read(0x02C0);
        if (write != read) return false;
        if (code == 0x0D && write == 0xBD) { write = 0xBA; Bus.Write(0x02C0, 0xBA); }      // empty buffer: move to the start, so that BASIC's later buffer reset (back to 02BA) is visible after Enter
        Bus.Write((ushort)(0x0200 | write), code);
        int next = write + 1; if (next >= 0xBE) next = 0xBA;
        Bus.Write(0x02BE, (byte)next);
        return true;
    }

    public void MountRom(RomImage rom){
        ArgumentNullException.ThrowIfNull(rom);Rom=rom;Bus.LoadRom(rom.Data);
        Reset();
    }
    /// <summary>Power-on reset with the mounted ROM: execution starts at 0000 through the ROM shadow.</summary>
    public void Reset(){
        Cpu.Reset();Clock.Reset();Control.Reset();Paddles.Reset();DiscreteIo.Reset();Controller.Reset();KeyboardScan.Reset();Ppi.Reset();Pit.Reset();Sound.Reset();Cassette.ResetState();Apu.Reset();if(Disk is not null){Disk.Reset();diskDebt=0;}
        ApplyXbus();sdWatch=false;memoWatch=false;sdStart=Clock.TotalCycles;if(sdConnected&&Sd.Rom is not null)Sd.Reset();if(memocomConnected&&Memocom.Rom is not null)Memocom.Reset();
        Controller.InterruptMask=0;
        Bus.EnableBootShadow();
        Resetted?.Invoke();
    }
    /// <summary>Raised at the end of every <see cref="Reset"/> (the debugger forgets its call stack).</summary>
    public event Action? Resetted;
    /// <summary>Advances only the timer and sound circuit (for tests).</summary>
    public int StepSoundOnly(){ Sound.SetVolumes(DiscreteIo.Sound0,DiscreteIo.Sound1); pitDone=0; Pit.Advance(16); Sound.Run(16-pitDone); return 16; }
    /// <summary>Lets the interrupt controller interrupt the CPU if it wants to (the first half of <see cref="Step"/>; the debugger calls the halves separately).</summary>
    public void PollInterrupts()=>Controller.Poll(Cpu);
    public int Step(){
        Controller.Poll(Cpu);
        return StepInstruction();
    }
    /// <summary>Executes one instruction and advances the rest of the machine (everything of <see cref="Step"/> except the interrupt poll).</summary>
    public int StepInstruction(){
        int cycles=Cpu.Step();
        if(cycles==0&&Cpu.InterruptsEnabled)cycles=4; // HLT: time keeps running until an interrupt arrives
        Clock.Advance(cycles);
        Sound.SetVolumes(DiscreteIo.Sound0,DiscreteIo.Sound1);
        pitDone=0;
        { long from=Clock.TotalCycles-cycles;
          if(Paddles.IsStable(from,Clock.TotalCycles,out bool gate)){Pit.SetGate(0,gate);Pit.Advance(cycles);}
          else Pit.Advance(cycles,Paddles.GateAt,from); }
        Sound.Run(cycles-pitDone);
        if(DiskConnected&&Disk is not null&&Disk.HasFirmware){diskDebt+=cycles*(double)DaiDiskBoard.ClockHz/2_000_000;Disk.RunUntil((long)diskDebt);}
        if(sdConnected){Sd.Tick(cycles);if(!sdWatch&&Clock.TotalCycles-sdStart>6_000_000){sdWatch=true;Log.Info("SD-DOS",Sd.AutostartDone?"SD-DOS: kaart gestart (autostart gelukt).":$"SD-DOS: autostart niet voltooid na 3 s. DAI PC={Cpu.PC:X4}, kaart: {Sd.DebugState()}, ROM {Sd.Rom?.Length} bytes, begint met {(Sd.Rom is{Length:>0} r?r[0].ToString("X2"):"-")}, map: {Sd.Folder}");}}
        if(memocomConnected&&Memocom.Rom is not null&&!memoWatch&&Clock.TotalCycles-sdStart>6_000_000){memoWatch=true;Log.Info("Memocom",Memocom.AutostartDone?"Memocom: de ROM is gestart (autostart gelukt).":$"Memocom: autostart niet voltooid na 3 s. DAI PC={Cpu.PC:X4}. Klik op Reset nadat je Memocom hebt aangevinkt.");}
        Cassette.Advance(cycles);
        DiscreteIo.CassetteInputHigh=Cassette.InputHigh;
        bool vblank=Clock.CyclesIntoFrame<5000; // about 2.5 ms per 20 ms frame
        DiscreteIo.InputOtherBits=(byte)(0x08|(vblank?0x04:0)|(Paddles.ButtonA?0x10:0)|(Paddles.ButtonB?0x20:0)); // serial ready + page signal + paddle fire buttons
        Controller.SetXi7(vblank);
        Controller.Tick(cycles);
        return cycles;
    }
    private sealed class StackSense(Tms5501 controller) : IMemoryMappedDevice {
        /// <summary>The EPROM on the X-bus card (F000-F7FF), when there is one.</summary>
        public byte[]? Rom {get;set;}
        public byte Read(ushort address)=>Rom is null?(byte)0xff:Rom[address-0xF000];
        public byte? Peek(ushort address)=>Rom is null?(byte)0xff:Rom[address-0xF000];
        public void Write(ushort address,byte value){controller.SetSense(true);controller.SetSense(false);}
        public void Tick(int cycles){}
    }
    public bool ServicePendingInterrupt()=>Controller.TryServiceInterrupt(Cpu);
    public (int Instructions,long Cycles,bool Halted) RunLimited(int maxInstructions){
        if(maxInstructions<1||maxInstructions>1_000_000)throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        long before=Cpu.Cycles;int count=0;
        while(count<maxInstructions&&!Cpu.Halted){Step();count++;}
        return (count,Cpu.Cycles-before,Cpu.Halted);
    }
}
