namespace DAI.Emulator.Core;
/// <summary>Memory-mapped DAI peripheral. Read/write handlers may have side effects.</summary>
public interface IMemoryMappedDevice {
    byte Read(ushort address);
    void Write(ushort address,byte value);
    void Tick(int cycles);
    /// <summary>Side-effect free read for the debugger; null when reading the device would change its state.</summary>
    byte? Peek(ushort address)=>null;
}
/// <summary>Observer of the data accesses on the bus (the debugger's watchpoints). Instruction fetches are reported as ordinary reads too.</summary>
public interface IBusWatch {
    void OnRead(ushort address,byte value);
    void OnWrite(ushort address,byte oldValue,byte value);
}
public sealed class MemoryBus : ICpuBus {
    private readonly byte[] ram=new byte[0xC000];
    private readonly byte[] fixedRom=new byte[0x2000];
    private readonly byte[][] banks=Enumerable.Range(0,4).Select(_=>new byte[0x1000]).ToArray();
    private readonly byte[] stackRam=new byte[0x100];
    private readonly List<(ushort Start,ushort End,IMemoryMappedDevice Device)> mapped=new();
    private int selectedBank;
    public int SelectedRomBank=>selectedBank;
    public bool RomLoaded {get;private set;}
    /// <summary>Set by the debugger to be told of every memory read and write; null normally (no cost).</summary>
    public IBusWatch? Watch {get;set;}
    /// <summary>After reset the first 2 KiB of ROM also appear at 0000, until C000-C7FF is read (as in MAME).</summary>
    public bool BootShadow {get;private set;}
    public void EnableBootShadow()=>BootShadow=RomLoaded;
    public MemoryBus(){Array.Fill(fixedRom,(byte)0xff);foreach(var b in banks)Array.Fill(b,(byte)0xff);}
    /// <summary>Side-effect free RAM read, used by the video circuit.</summary>
    public byte PeekRam(ushort address)=>address<0xC000?ram[address]:(byte)0;
    public void SelectRomBank(int bank){if(bank is <0 or >3)throw new ArgumentOutOfRangeException(nameof(bank));selectedBank=bank;}
    public void LoadRom(ReadOnlySpan<byte> image){
        if(image.Length!=0x6000)throw new ArgumentException("Expected logical 24 KiB image.",nameof(image));
        image[..0x2000].CopyTo(fixedRom);
        for(int i=0;i<4;i++)image.Slice(0x2000+i*0x1000,0x1000).CopyTo(banks[i]);
        RomLoaded=true;selectedBank=0;
    }
    /// <summary>Registers a device in currently unassigned F000-FFFF address space, excluding F800-F8FF stack RAM.</summary>
    public void MapDevice(ushort start,ushort end,IMemoryMappedDevice device){
        ArgumentNullException.ThrowIfNull(device);
        if(start>end||start<0xF000||(start<=0xF8FF&&end>=0xF800))throw new ArgumentOutOfRangeException(nameof(start),"Only unassigned F000-FFFF ranges are supported; F800-F8FF is stack RAM.");
        if(mapped.Any(m=>start<=m.End&&end>=m.Start))throw new InvalidOperationException("Overlapping device address range.");
        mapped.Add((start,end,device));
    }
    private IMemoryMappedDevice? Device(ushort address){foreach(var m in mapped)if(address>=m.Start&&address<=m.End)return m.Device;return null;}
    public byte Read(ushort address){
        byte result;
        if(BootShadow&&address is >=0xC000 and <0xC800)BootShadow=false;
        if(BootShadow&&address<0x0800)result=fixedRom[address];
        else if(address<0xC000)result=ram[address];
        else if(address<0xE000)result=fixedRom[address-0xC000];
        else if(address<0xF000)result=banks[selectedBank][address-0xE000];
        else if(address>=0xF800&&address<=0xF8FF)result=stackRam[address-0xF800];
        else result=Device(address)?.Read(address)??0xff;
        Watch?.OnRead(address,result);
        return result;
    }
    public void Write(ushort address,byte value){
        if(Watch is not null){Watch.OnWrite(address,PeekByte(address)??0xff,value);}
        if(address<0xC000)ram[address]=value;
        else if(address>=0xF800&&address<=0xF8FF)stackRam[address-0xF800]=value;
        else if(address>=0xF000)Device(address)?.Write(address,value);
    }
    public void Load(ushort address,ReadOnlySpan<byte> bytes){if(address>=0xC000||bytes.Length>0xC000-address)throw new ArgumentOutOfRangeException(nameof(bytes));bytes.CopyTo(ram.AsSpan(address));BootShadow=false;}
    /// <summary>Side-effect free read of what the CPU would see at an address (the debugger's memory view). Null for a device that cannot be read without side effects.</summary>
    public byte? PeekByte(ushort address){
        if(BootShadow&&address<0x0800)return fixedRom[address];
        if(address<0xC000)return ram[address];
        if(address<0xE000)return fixedRom[address-0xC000];
        if(address<0xF000)return banks[selectedBank][address-0xE000];
        if(address>=0xF800&&address<=0xF8FF)return stackRam[address-0xF800];
        var dev=Device(address);
        if(dev is null)return 0xff;
        return dev.Peek(address);
    }
    /// <summary>Byte of one of the four 4 KiB ROM banks (E000-EFFF), whichever is selected.</summary>
    public byte PeekRomBank(int bank,int offset)=>banks[bank&3][offset&0xFFF];
    public byte PeekFixedRom(int offset)=>fixedRom[offset&0x1FFF];
    /// <summary>Writes RAM (A debugger edit); returns false for ROM and devices.</summary>
    public bool PokeRam(ushort address,byte value){if(address>=0xC000&&!(address>=0xF800&&address<=0xF8FF))return false;if(address<0xC000)ram[address]=value;else stackRam[address-0xF800]=value;return true;}
    public byte Input(byte port)=>0xff;                 // the DAI has no I/O-mapped devices
    public void Output(byte port,byte value){}
    public void Tick(int cycles){foreach(var m in mapped)m.Device.Tick(cycles);}
}
