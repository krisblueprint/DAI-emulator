namespace DAI.Emulator.Core;
/// <summary>Cycle accumulator for the nominal 2 MHz CPU / 50 Hz PAL cadence.
/// Not a cycle-accurate video chip or interrupt controller.</summary>
public sealed class DaiClock {
    public const int CpuHz=2_000_000;
    public const int PalHz=50;
    public const int CyclesPerPalFrame=CpuHz/PalHz;
    private int remainder;
    public long TotalCycles {get;private set;}
    public long FrameCount {get;private set;}
    public int CyclesIntoFrame=>remainder;
    public int Advance(int cycles) {
        if(cycles<0)throw new ArgumentOutOfRangeException(nameof(cycles));
        TotalCycles+=cycles;
        long sum=(long)remainder+cycles;
        int frames=checked((int)(sum/CyclesPerPalFrame));
        remainder=(int)(sum%CyclesPerPalFrame);
        FrameCount+=frames;
        return frames;
    }
    public void Reset(){remainder=0;TotalCycles=0;FrameCount=0;}
}
