namespace DAI.Emulator.Core;

public sealed record DaiRomFile(string Name, byte[] Data);

/// <summary>The files of a ROM folder, sorted by content so the file names do not matter: 8 KiB chip dumps
/// (BIN, or a complete Intel HEX) and the 4 KiB character ROM (BIN, or an Intel HEX that may be partly filled).
/// Data is the decoded content. Everything else in the folder is ignored.</summary>
public sealed record DaiRomFolderContents(IReadOnlyList<DaiRomFile> Chips, IReadOnlyList<DaiRomFile> CharacterRoms)
{
    public static DaiRomFolderContents Classify(IEnumerable<DaiRomFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var chips = new List<DaiRomFile>();
        var characters = new List<DaiRomFile>();
        foreach (var file in files)
        {
            if (TryDecode(file.Data, DaiRomSetLoader.ChipSize, false) is { } chip)
                chips.Add(file with { Data = chip });
            else if (TryDecode(file.Data, 4096, true) is { } font && font.Any(b => b != 0xFF))
                characters.Add(file with { Data = font });
        }
        return new DaiRomFolderContents(chips, characters);
    }

    private static byte[]? TryDecode(byte[] data, int size, bool allowPartial)
    {
        try { return DaiRomSetLoader.Decode(data, size, allowPartial); }
        catch (FormatException) { return null; }
    }
}
