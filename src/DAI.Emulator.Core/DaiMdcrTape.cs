using System.IO.Compression;

namespace DAI.Emulator.Core;

/// <summary>
/// A Philips mini cassette for the Memocom MDCR-D: one track of about 95 seconds at 6000 bits per second.
/// The tape is kept as the signal on it, cell by cell, so that the original ROM does its own framing and checksums:
/// a cell is a recorded 0 bit, a recorded 1 bit, or a gap (erased tape, no clock). Everything the Memocom ROM writes ends up here as it wrote it.
/// </summary>
public sealed class DaiMdcrTape
{
    /// <summary>Bit cells on a full track (95 s at 6000 bit/s).</summary>
    public const int Cells = 570_000;
    public const byte Gap = 2;
    private const string Magic = "DAIMDCR1";

    public byte[] Data { get; }
    /// <summary>The file the tape came from or was saved to.</summary>
    public string? Path { get; set; }
    /// <summary>True when something was written since the tape was loaded or saved.</summary>
    public bool Dirty { get; set; }
    /// <summary>The write-enable plug is out of the cassette: the tape can be read, not written.</summary>
    public bool WriteProtected { get; set; }

    public DaiMdcrTape() { Data = new byte[Cells]; Array.Fill(Data, Gap); }
    private DaiMdcrTape(byte[] data) { Data = data; }

    /// <summary>Number of cells that hold data (up to the last recorded cell).</summary>
    public int UsedCells { get { int i = Data.Length; while (i > 0 && Data[i - 1] == Gap) i--; return i; } }

    public void Save(Stream stream)
    {
        stream.Write(System.Text.Encoding.ASCII.GetBytes(Magic));
        stream.Write(BitConverter.GetBytes(Data.Length));
        using var deflate = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        deflate.Write(Data);
    }

    public static DaiMdcrTape Load(Stream stream)
    {
        var head = new byte[12];
        stream.ReadExactly(head);
        if (System.Text.Encoding.ASCII.GetString(head, 0, 8) != Magic) throw new FormatException("Dit is geen Memocom-tape (het bestand begint niet met DAIMDCR1).");
        int cells = BitConverter.ToInt32(head, 8);
        if (cells < 1000 || cells > 5_000_000) throw new FormatException($"Een Memocom-tape met {cells} cellen is niet geldig.");
        var data = new byte[cells];
        using var deflate = new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: true);
        deflate.ReadExactly(data);
        foreach (var b in data) if (b > Gap) throw new FormatException("De tape bevat ongeldige gegevens.");
        return new DaiMdcrTape(data);
    }
}
