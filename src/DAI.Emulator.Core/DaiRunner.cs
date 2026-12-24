namespace DAI.Emulator.Core;

/// <summary>Runs the machine for a number of CPU cycles (one video frame at a time in the desktop app).</summary>
public sealed class DaiRunner(DaiMachine machine)
{
    public void Run(int cycles)
    {
        long end = machine.Clock.TotalCycles + cycles;
        while (machine.Clock.TotalCycles < end)
            if (machine.Step() == 0) break;          // HLT with interrupts disabled
    }
}
