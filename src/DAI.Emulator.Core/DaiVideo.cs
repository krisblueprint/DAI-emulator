namespace DAI.Emulator.Core;

/// <summary>Renders the DAI screen from RAM (BFFF downwards), following MAME dai_v.cpp.</summary>
public sealed class DaiVideo
{
    public const int Width = 1056, Height = 302;
    private static readonly uint[] Palette = {
        0xFF000000, 0xFF00008B, 0xFFB10095, 0xFFFF0000, 0xFF752E50, 0xFF00B238, 0xFF986200, 0xFFAE7A00,
        0xFF898989, 0xFFA16FFF, 0xFFFFA500, 0xFFFF99FF, 0xFF9EF4FF, 0xFFB3FFBB, 0xFFFFFF28, 0xFFFFFFFF };
    private readonly int[] fourColours = new int[4];
    public byte[]? CharacterRom { get; private set; }
    public int[] Pixels { get; } = new int[Width * Height]; // BGRA

    public void LoadCharacterRom(byte[] data)
    {
        if (data.Length != 4096) throw new ArgumentException("Tekenset-ROM moet 4096 bytes zijn.");
        CharacterRom = (byte[])data.Clone();
    }

    public void Render(MemoryBus bus)
    {
        ushort address = 0xBFFF;
        byte Next() => bus.PeekRam(address--);
        for (int y = 0; y < Height;)
        {
            byte mode = Next(), colour = Next();
            int rows = (mode & 0x0F) + 1, resolution = (mode >> 4) & 3, type = mode >> 6;
            bool text = (type & 1) != 0, sixteen = (type & 2) != 0, unit = (colour & 0x40) != 0;
            if ((colour & 0x80) != 0) fourColours[(colour >> 4) & 3] = colour & 0x0F;
            int cells = resolution switch { 0 => 11, 1 => 22, 2 => 44, _ => 66 };
            int scale = 1056 / (cells * 8);
            byte first = 0, second = 0;
            if (!unit) { first = Next(); second = Next(); }
            for (int cell = 0; cell < cells; cell++)
            {
                if (unit) { first = Next(); second = Next(); }
                for (int row = 0; row < rows && y + row < Height; row++)
                {
                    int glyph = text ? CharacterRom?[first * 16 + row] ?? 0 : first;
                    for (int k = 0; k < 8; k++)
                    {
                        int shift = text ? k : 7 - k; // characters are LSB first
                        int bit = (glyph >> shift) & 1;
                        int index = sixteen
                            ? (bit != 0 ? second >> 4 : second & 0x0F)
                            : fourColours[text ? (((second >> k) & 1) << 1) | bit : (bit << 1) | ((second >> shift) & 1)];
                        Array.Fill(Pixels, unchecked((int)Palette[index]), (y + row) * Width + (cell * 8 + k) * scale, scale);
                    }
                }
            }
            if (resolution < 2 && (!unit || text)) address -= 2;
            y += rows;
        }
    }
}
