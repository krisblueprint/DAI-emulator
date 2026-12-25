using System.Text;
namespace DAI.Emulator.Core;

/// <summary>A virtual printer on the DAI's serial (RS232) output. It collects what the DAI sends as plain text, as a real
/// printer would print it: CR and LF end a line (CR LF counts once), form feed starts a new page, backspace erases the
/// last character of the line and tab goes to the next multiple of 8. Codes that cannot be printed as text are skipped.
/// While the printer is not connected, everything sent to the serial port is lost, as with nothing on the cable.</summary>
public sealed class DaiPrinter
{
    /// <summary>The paper holds at most this many characters; when it is full the oldest lines are dropped.</summary>
    public const int MaxChars = 1_000_000;
    private readonly StringBuilder text = new();
    private readonly object gate = new();
    private int lineStart, column;
    private bool afterCr;

    /// <summary>True when a printer is on the serial output.</summary>
    public bool Connected { get; set; }
    /// <summary>Counts every change of the paper, so a window can tell whether it has to redraw.</summary>
    public long Version { get; private set; }
    /// <summary>Bytes the printer received since the last <see cref="Clear"/>.</summary>
    public long BytesReceived { get; private set; }
    /// <summary>Bytes that could not be printed as text (graphics and control codes) since the last <see cref="Clear"/>.</summary>
    public long SkippedBytes { get; private set; }
    /// <summary>Raised after the paper changed (on the thread of the emulator).</summary>
    public event Action? Changed;

    /// <summary>The paper as text. Lines end with LF; a form feed (0C) separates pages.</summary>
    public string Text { get { lock (gate) return text.ToString(); } }
    public bool IsEmpty { get { lock (gate) return text.Length == 0; } }

    /// <summary>Throws the paper away.</summary>
    public void Clear()
    {
        lock (gate) { text.Clear(); lineStart = column = 0; afterCr = false; BytesReceived = SkippedBytes = 0; Version++; }
        Changed?.Invoke();
    }

    /// <summary>One byte arrives from the serial output of the DAI.</summary>
    public void Receive(byte value)
    {
        if (!Connected) return;
        lock (gate)
        {
            BytesReceived++;
            Accept(value);
            if (text.Length > MaxChars) Trim();
            Version++;
        }
        Changed?.Invoke();
    }

    private void Accept(byte value)
    {
        if (value == 0x0D) { NewLine(); afterCr = true; return; }
        if (value == 0x0A) { if (afterCr) afterCr = false; else NewLine(); return; }
        afterCr = false;
        switch (value)
        {
            case 0x0C:
                if (text.Length == 0 || text[^1] == '\f') { SkippedBytes++; return; }          // the DAI sends a form feed to clear its screen: no empty first page
                if (column > 0) NewLine();
                text.Append('\f'); lineStart = text.Length; column = 0;
                return;
            case 0x08:
                if (text.Length > lineStart) { text.Length--; column--; } else SkippedBytes++;
                return;
            case 0x09:
                do { text.Append(' '); column++; } while (column % 8 != 0);
                return;
            case >= 0x20 and <= 0x7E:
                text.Append((char)value); column++;
                return;
            default:
                SkippedBytes++;
                return;
        }
    }

    private void NewLine() { text.Append('\n'); lineStart = text.Length; column = 0; }

    private void Trim()
    {
        int cut = text.Length / 4;
        for (int i = cut; i < text.Length; i++) if (text[i] == '\n') { cut = i + 1; break; }
        text.Remove(0, cut);
        lineStart = Math.Max(0, lineStart - cut);
    }
}
