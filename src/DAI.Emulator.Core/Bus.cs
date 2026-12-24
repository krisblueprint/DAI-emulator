namespace DAI.Emulator.Core;
/// <summary>Memory-mapped DAI peripheral. Read/write handlers may have side effects.</summary>
public interface IMemoryMappedDevice {
    byte Read(ushort address);
    void Write(ushort address,byte value);
    void Tick(int cycles);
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
        return result;
    }
    public void Write(ushort address,byte value){
        if(address<0xC000)ram[address]=value;
        else if(address>=0xF800&&address<=0xF8FF)stackRam[address-0xF800]=value;
        else if(address>=0xF000)Device(address)?.Write(address,value);
    }
    public void Load(ushort address,ReadOnlySpan<byte> bytes){if(address>=0xC000||bytes.Length>0xC000-address)throw new ArgumentOutOfRangeException(nameof(bytes));bytes.CopyTo(ram.AsSpan(address));BootShadow=false;}
    public byte Input(byte port)=>0xff;                 // the DAI has no I/O-mapped devices
    public void Output(byte port,byte value){}
    public void Tick(int cycles){foreach(var m in mapped)m.Device.Tick(cycles);}
}
