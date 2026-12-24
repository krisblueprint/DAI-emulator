using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class HardwareBusTests {
    private sealed class FakeDevice:IMemoryMappedDevice {
        public byte LastWritten;public int Ticks;
        public byte Read(ushort address)=>0x5a;
        public void Write(ushort address,byte value)=>LastWritten=value;
        public void Tick(int cycles)=>Ticks+=cycles;
    }
    [Fact] public void MemoryMappedDeviceDispatch(){
        var b=new MemoryBus();var d=new FakeDevice();
        b.MapDevice(0xF900,0xF90F,d);b.Write(0xF900,0x7e);
        Assert.Equal(0x7e,d.LastWritten);Assert.Equal(0x5a,b.Read(0xF900));
        b.Tick(8);Assert.Equal(8,d.Ticks);
    }
    [Fact] public void ProtectsStackAndRejectsOverlap(){
        var b=new MemoryBus();var d=new FakeDevice();
        Assert.Throws<ArgumentOutOfRangeException>(()=>b.MapDevice(0xF800,0xF8FF,d));
        b.MapDevice(0xF900,0xF90F,d);
        Assert.Throws<InvalidOperationException>(()=>b.MapDevice(0xF908,0xF920,d));
        b.Write(0xF800,0x42);Assert.Equal(0x42,b.Read(0xF800));
    }
}
