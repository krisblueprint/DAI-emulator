using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiAm9511Tests {
    static void Near(double e,double a,double t)=>Assert.True(Math.Abs(e-a)<=t,$"expected {e} got {a}");
    static DaiAm9511 Apu(){ var a=new DaiAm9511{Enabled=true}; a.Reset(); return a; }
    static void PushF(DaiAm9511 a,double d){ uint v=DaiAm9511.DoubleToFloat(d,out _); for(int i=0;i<4;i++){ a.Write(0xFB00,(byte)v); v>>=8; } }
    static double PopF(DaiAm9511 a){ uint v=0; for(int i=0;i<4;i++) v=v<<8|a.Read(0xFB00); return DaiAm9511.FloatToDouble(v); }
    static void Cmd(DaiAm9511 a,byte c){ a.Write(0xFB02,c); Assert.True((a.Read(0xFB02)&0x80)!=0); a.Tick(100000); Assert.True((a.Read(0xFB02)&0x80)==0); }
    [Fact] public void Disabled_chip_reads_as_open_bus(){ var a=new DaiAm9511(); Assert.Equal(0xFF,a.Read(0xFB02)); Assert.Equal(0xFF,a.Read(0xFB00)); a.Write(0xFB02,0x10); Assert.Equal(0xFF,a.Read(0xFB02)); }
    [Fact] public void Enabled_chip_is_idle_after_reset(){ Assert.Equal(0,Apu().Read(0xFB02)&0x80); }
    [Fact] public void Float_format_known_values(){
        Near(1.0,DaiAm9511.FloatToDouble(0x01800000),1e-12);          // 0.5 * 2^1
        Near(-2.5,DaiAm9511.FloatToDouble(DaiAm9511.DoubleToFloat(-2.5,out _)),1e-12);
        Assert.Equal(0u,DaiAm9511.DoubleToFloat(0,out _));
    }
    [Fact] public void FloatAdd_Sub_Mul_Div(){
        var a=Apu(); PushF(a,1.5); PushF(a,2.25); Cmd(a,0x10); Near(3.75,PopF(a),1e-6);
        PushF(a,10); PushF(a,4); Cmd(a,0x11); Near(6.0,PopF(a),1e-6);        // B - A
        PushF(a,3); PushF(a,7); Cmd(a,0x12); Near(21.0,PopF(a),1e-6);
        PushF(a,1); PushF(a,8); Cmd(a,0x13); Near(0.125,PopF(a),1e-6);       // B / A
    }
    [Fact] public void Functions(){
        var a=Apu(); PushF(a,16); Cmd(a,0x01); Near(4.0,PopF(a),1e-5);
        PushF(a,100); Cmd(a,0x08); Near(2.0,PopF(a),1e-5);
        PushF(a,1); Cmd(a,0x0A); Near(Math.E,PopF(a),1e-5);
        PushF(a,2); PushF(a,10); Cmd(a,0x0B); Near(1024.0,PopF(a),1e-2);     // B ** A = 2 ** 10
    }
    [Fact] public void Errors_set_status_bits(){
        var a=Apu(); PushF(a,-4); a.Write(0xFB02,0x01); a.Tick(100000); Assert.Equal(0x08,a.Read(0xFB02)&0x1E);   // negative argument
        a=Apu(); PushF(a,1); PushF(a,0); a.Write(0xFB02,0x13); a.Tick(100000); Assert.Equal(0x10,a.Read(0xFB02)&0x1E); // divide by zero
        a=Apu(); PushF(a,2); a.Write(0xFB02,0x05); a.Tick(100000); Assert.Equal(0x18,a.Read(0xFB02)&0x1E);            // asin too large
    }
    [Fact] public void FixedPoint(){
        var a=Apu();
        void P16(short v){ a.Write(0xFB00,(byte)v); a.Write(0xFB00,(byte)(v>>8)); }
        short R16(){ return (short)(a.Read(0xFB00)<<8|a.Read(0xFB00)); }
        P16(1000); P16(234); Cmd(a,0x6C); Assert.Equal(1234,R16());
        P16(10); P16(3); Cmd(a,0x6D); Assert.Equal(7,R16());
        P16(-6); P16(7); Cmd(a,0x6E); Assert.Equal(-42,R16());
        P16(100); P16(7); Cmd(a,0x6F); Assert.Equal(14,R16());
        P16(30000); P16(30000); a.Write(0xFB02,0x6C); a.Tick(1000); Assert.True((a.Read(0xFB02)&0x03)!=0); // overflow/carry
    }
    [Fact] public void Conversions_and_stack_ops(){
        var a=Apu(); PushF(a,7.9); Cmd(a,0x1E); uint v=0; for(int i=0;i<4;i++) v=v<<8|a.Read(0xFB00); Assert.Equal(7u,v);   // FIXD truncates
        a.Write(0xFB00,5); a.Write(0xFB00,0); Cmd(a,0x1D); Near(5.0,PopF(a),1e-6);                                  // FLTS
        PushF(a,2); PushF(a,3); Cmd(a,0x19); Near(2.0,PopF(a),1e-6); Near(3.0,PopF(a),1e-6);                // XCHF
        Cmd(a,0x1A); Near(Math.PI,PopF(a),1e-6);                                                                    // PUPI
        PushF(a,2.5); Cmd(a,0x15); Near(-2.5,PopF(a),1e-6);                                                         // CHSF
    }
    [Fact] public void Busy_takes_time(){
        var a=Apu(); PushF(a,1); Cmd(a,0x09); a.Read(0xFB00);
        PushF(a,0.5); a.Write(0xFB02,0x02); Assert.True((a.Read(0xFB02)&0x80)!=0); a.Tick(2000); Assert.True((a.Read(0xFB02)&0x80)!=0); a.Tick(5000); Assert.True((a.Read(0xFB02)&0x80)==0);
    }
    [Fact] public void Machine_maps_the_chip_and_resets_it(){
        var m=new DaiMachine(); Assert.Equal(0xFF,m.Bus.Read(0xFB02)); m.Apu.Enabled=true; Assert.Equal(0x00,m.Bus.Read(0xFB02)&0x80);
        m.Bus.Write(0xFB00,1); m.Reset(); Assert.Equal(0,m.Bus.Read(0xFB02)&0x80);
    }
}
