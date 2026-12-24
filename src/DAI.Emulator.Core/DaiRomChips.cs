namespace DAI.Emulator.Core;
/// <summary>Named physical 2364 chip dumps. All three must be exactly 8192 bytes.
/// IC73 fixed C000-DFFF; IC71 and IC72 provide the four E000-EFFF 4 KiB banks.</summary>
public static class DaiRomChips {
    /// <summary>Which of three unlabelled dumps sits in which socket. Verified is false when no order
    /// started up; the order given is then kept.</summary>
    public sealed record Match(byte[] Ic73, byte[] Ic71, byte[] Ic72, int Ic73Source, int Ic71Source, int Ic72Source, bool Verified);

    private static readonly int[][] Orders = {
        new[]{0,1,2}, new[]{0,2,1}, new[]{1,0,2}, new[]{1,2,0}, new[]{2,0,1}, new[]{2,1,0} };

    /// <summary>Works out the sockets from the dumps themselves, so the order of the files does not matter and
    /// any BASIC version works. Likely orders are tried first (cheap structure check); an order is accepted only
    /// when the machine really boots with it, i.e. the firmware starts filling the screen memory.</summary>
    public static Match Identify(IReadOnlyList<byte[]> chips){
        ArgumentNullException.ThrowIfNull(chips);
        if(chips.Count!=3||chips.Any(c=>c is null||c.Length!=8192))
            throw new ArgumentException("Exactly three 8192-byte chip dumps are required.",nameof(chips));
        // OrderByDescending is stable: equal scores keep the order given.
        foreach(var o in Orders.OrderByDescending(o=>Score(chips[o[0]],chips[o[1]],chips[o[2]])))
            if(Boots(chips[o[0]],chips[o[1]],chips[o[2]]))return Create(chips,o,true);
        return Create(chips,Orders[0],false);
    }
    private static Match Create(IReadOnlyList<byte[]> c,int[] o,bool verified)=>new(c[o[0]],c[o[1]],c[o[2]],o[0],o[1],o[2],verified);

    // The firmware starts with a jump table: in the fixed chip (C000-DFFF) it points into C000-DFFF, bank 2 (first half of IC72)
    // starts with one that points into the banked area E000-EFFF, bank 0 (first half of IC71) has none.
    private static int Score(byte[] ic73,byte[] ic71,byte[] ic72){
        int score=0;
        if(JumpTarget(ic73) is >=0xC000 and <0xE000)score+=4;
        if(JumpTarget(ic72) is >=0xE000 and <0xF000)score+=2;
        if(JumpTarget(ic71) is null)score+=1;
        return score;
    }
    private static int? JumpTarget(byte[] chip)=>chip[0]==0xC3?chip[1]|(chip[2]<<8):null;

    private const long ProbeCycles=400_000; // ten frames; the firmware has started drawing within the first one
    private static bool Boots(byte[] ic73,byte[] ic71,byte[] ic72){
        try{
            var machine=new DaiMachine();
            machine.MountRom(Assemble(ic73,ic71,ic72));
            long nextCheck=40_000,fetched=0,fromRom=0; // checked once per PAL frame
            while(machine.Clock.TotalCycles<ProbeCycles){
                ushort pc=machine.Cpu.PC;
                fetched++;if(pc is >=0xC000 and <0xF000)fromRom++;
                if(machine.Step()==0)return false; // HLT with interrupts off
                if(machine.Clock.TotalCycles<nextCheck)continue;
                nextCheck+=40_000;
                if(RunningFromRom(fromRom,fetched)&&ScreenWritten(machine.Bus))return true;
            }
            return false;
        }catch(Exception){return false;} // a wrong order runs wild code, which may hit an unimplemented opcode
    }
    // Wild code can also scribble over the screen memory (RST 7 in a blank chip pushes return addresses through all of RAM),
    // but it does not run from the ROM. The real firmware spends well over 99 percent of its time there.
    private static bool RunningFromRom(long fromRom,long fetched)=>fromRom*10>=fetched*9;
    private static bool ScreenWritten(MemoryBus bus){
        int used=0;
        for(int a=0xB000;a<0xC000;a++)if(bus.PeekRam((ushort)a)!=0&&++used>=100)return true;
        return false;
    }
    public static RomImage Assemble(byte[] ic73,byte[] ic71,byte[] ic72){
        ArgumentNullException.ThrowIfNull(ic73);
        ArgumentNullException.ThrowIfNull(ic71);
        ArgumentNullException.ThrowIfNull(ic72);
        if(ic73.Length!=8192||ic71.Length!=8192||ic72.Length!=8192)
            throw new ArgumentException("Each 2364 ROM dump must be 8192 bytes.");
        var logical=new byte[24576];
        ic73.CopyTo(logical,0);
        Array.Copy(ic71,0,logical,8192,8192);
        Array.Copy(ic72,0,logical,16384,8192);
        return RomImage.Parse(logical);
    }
}
