namespace DAI.Emulator.Core;

/// <summary>Types text on the DAI keyboard (paste): one character after the other, with shift where the DAI needs it.
/// Call <see cref="Step"/> once per emulated video frame.</summary>
public sealed class DaiKeyboardTyper
{
    private const int ShiftRow = 7, ShiftColumn = 6;
    private static readonly Dictionary<char, (int Row, int Column, bool Shift)> Map = Build();

    private readonly Queue<char> pending = new();
    private (int Row, int Column, bool Shift)? current;
    private char currentChar;
    private int phase, wait;
    private bool waitingForPrompt;

    /// <summary>Frames that every key (and shift) is held or released: the DAI scans its keyboard on interrupts.</summary>
    public int HoldFrames { get; set; } = 4;
    /// <summary>Extra frames after Enter: BASIC needs time to process the line.</summary>
    public int EnterFrames { get; set; } = 12;
    /// <summary>Frames to wait after an Enter when characters go straight into the DAI keyboard buffer.</summary>
    public int InjectEnterFrames { get; set; } = 120;
    public bool Busy => current is not null || pending.Count > 0;
    public int Remaining => pending.Count + (current is null ? 0 : 1);

    private static Dictionary<char, (int, int, bool)> Build()
    {
        var m = new Dictionary<char, (int, int, bool)>();
        string[] plain = { "08\nHPX", "19AIQY", "2:BJRZ", "3;CKS[", "4,DLT^", "5-EMU ", "6.FNV", "7/GOW" };
        for (int r = 0; r < 8; r++) for (int c = 0; c < plain[r].Length; c++) m[plain[r][c]] = (r, c, false);
        foreach (var (ch, baseKey) in new[] { ('(', '8'), (')', '9'), ('!', '1'), ('"', '2'), ('#', '3'), ('$', '4'), ('%', '5'), ('&', '6'), ('\'', '7'),
                                              ('*', ':'), ('+', ';'), ('<', ','), ('=', '-'), ('>', '.'), ('?', '/') })
        { var k = m[baseKey]; m[ch] = (k.Item1, k.Item2, true); }
        m['\t'] = (4, 6, false);
        for (char c = 'A'; c <= 'Z'; c++) { var k = m[c]; m[char.ToLowerInvariant(c)] = (k.Item1, k.Item2, true); }   // the DAI types capitals unshifted; shift gives lower case
        return m;
    }

    /// <summary>Finds the DAI key (and whether the DAI shift is needed) that gives a character.</summary>
    public static bool TryLookup(char ch, out int row, out int column, out bool shift)
    {
        if (Map.TryGetValue(Normalize(ch), out var k)) { (row, column, shift) = k; return true; }
        row = column = 0; shift = false; return false;
    }

    /// <summary>True when the DAI keyboard has this character.</summary>
    public static bool CanType(char ch) => Map.ContainsKey(Normalize(ch)) || ch == '\r';

    private static char Normalize(char ch) => ch == '\r' ? '\n' : ch;

    /// <summary>Adds text to type. Line ends become Enter (CR LF counts once); characters the DAI does not have are skipped.</summary>
    public void Enqueue(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') continue;
            ch = Normalize(ch);
            if (Map.ContainsKey(ch)) pending.Enqueue(ch);
        }
    }

    /// <summary>Stops typing and releases the keys that were pressed.</summary>
    public void Clear(DaiKeyboardMatrix keyboard)
    {
        pending.Clear();
        if (current is { } k) { keyboard.SetKey(k.Row, k.Column, false); if (k.Shift) keyboard.SetKey(ShiftRow, ShiftColumn, false); }
        current = null; phase = 0; wait = 0;
    }

    /// <summary>Advances the typing by one frame. With a machine whose firmware is known, characters go straight into the DAI keyboard buffer (fast); otherwise keys are pressed.</summary>
    public void Step(DaiKeyboardMatrix keyboard, DaiMachine? machine = null)
    {
        if (machine is not null && current is null && machine.CanInjectKeys)
        {
            if (wait > 0) { wait--; if (!(waitingForPrompt && machine.KeyBufferReset && wait < InjectEnterFrames - 1)) return; wait = 0; }
            waitingForPrompt = false;
            while (pending.Count > 0)
            {
                char c = pending.Peek();
                if (!machine.TryInjectKey(c == '\n' ? (byte)0x0D : (byte)c)) break;
                pending.Dequeue();
                if (c == '\n') { wait = InjectEnterFrames; waitingForPrompt = true; break; }      // after Enter BASIC clears its keyboard buffer: typing ahead would be lost
            }
            return;
        }
        if (wait > 0) { wait--; return; }
        if (current is null)
        {
            if (pending.Count == 0) return;
            currentChar = pending.Dequeue(); current = Map[currentChar]; phase = 0;
        }
        var (row, column, shift) = current.Value;
        switch (phase++)
        {
            case 0:
                if (shift) { keyboard.SetKey(ShiftRow, ShiftColumn, true); wait = HoldFrames; }
                break;
            case 1: keyboard.SetKey(row, column, true); wait = HoldFrames; break;
            case 2: keyboard.SetKey(row, column, false); wait = HoldFrames; break;
            default:
                if (shift) keyboard.SetKey(ShiftRow, ShiftColumn, false);
                wait = currentChar == '\n' ? EnterFrames : shift ? HoldFrames : 0;
                current = null;
                break;
        }
        if (wait > 0) wait--;
    }
}
