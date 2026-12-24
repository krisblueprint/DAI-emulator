using System.Buffers.Binary;

namespace DAI.Emulator.Core;

/// <summary>A disk in HxC Floppy Emulator (HFE, format version 1) format: the raw bit cells of every track and side,
/// as they pass under the head (first bit in the least significant bit of each byte).</summary>
public sealed class DaiHfeImage
{
    private readonly byte[] file;
    private readonly int[] trackOffset, trackLength;      // in the file, both sides together
    private readonly byte[][][] bits;                     // [track][side] packed bytes
    public int Tracks { get; }
    public int Sides { get; }
    public bool Dirty { get; private set; }
    /// <summary>Changes every time a bit is written.</summary>
    public int Version { get; private set; }
    public string Name { get; set; } = "";

    private DaiHfeImage(byte[] file, int tracks, int sides, int[] offset, int[] length, byte[][][] bits)
    { this.file = file; Tracks = tracks; Sides = sides; trackOffset = offset; trackLength = length; this.bits = bits; }

    public static DaiHfeImage Parse(byte[] data)
    {
        if (data.Length < 0x400 || !data.AsSpan(0, 8).SequenceEqual("HXCPICFE"u8))
            throw new FormatException("Dit is geen HFE-bestand (HXCPICFE).");
        int tracks = data[9], sides = data[10];
        int lut = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(18, 2)) * 512;
        if (tracks < 1 || sides < 1 || sides > 2 || lut + tracks * 4 > data.Length)
            throw new FormatException("Beschadigd HFE-bestand (header).");
        var offset = new int[tracks]; var length = new int[tracks];
        var bits = new byte[tracks][][];
        for (int t = 0; t < tracks; t++)
        {
            offset[t] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(lut + t * 4, 2)) * 512;
            length[t] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(lut + t * 4 + 2, 2));
            if (offset[t] + length[t] > data.Length) throw new FormatException($"Beschadigd HFE-bestand (spoor {t}).");
            int perSide = length[t] / 2;
            bits[t] = new byte[2][] { new byte[perSide], new byte[perSide] };
            int blocks = (length[t] + 511) / 512;
            for (int blk = 0; blk < blocks; blk++)
                for (int side = 0; side < 2; side++)
                    for (int i = 0; i < 256; i++)
                    {
                        int index = blk * 256 + i, source = offset[t] + blk * 512 + side * 256 + i;
                        if (index < perSide && source < data.Length) bits[t][side][index] = data[source];
                    }
        }
        return new DaiHfeImage((byte[])data.Clone(), tracks, sides, offset, length, bits);
    }

    /// <summary>True when the disk holds MFM (double density): three A1 sync marks (cells 4489) are found in the first tracks.</summary>
    public bool IsMfm
    {
        get
        {
            for (int t = 0; t < Math.Min(Tracks, 3); t++)
            {
                int n = BitCount(t, 0);
                for (int i = 0; i + 48 < n; i++)
                    if (Sync(t, i) && Sync(t, i + 16) && Sync(t, i + 32)) return true;
            }
            return false;
        }
    }
    private bool Sync(int t, int i)
    {
        for (int k = 0; k < 16; k++) if (GetBit(t, 0, i + k) != (((0x4489 >> (15 - k)) & 1) != 0)) return false;
        return true;
    }

    public int BitCount(int track, int side) => track < Tracks ? bits[track][side & 1].Length * 8 : 0;

    public bool GetBit(int track, int side, int index)
    {
        var s = bits[track][side & 1];
        return (s[index >> 3] >> (index & 7) & 1) != 0;
    }

    public void SetBit(int track, int side, int index, bool value)
    {
        var s = bits[track][side & 1];
        byte mask = (byte)(1 << (index & 7));
        byte old = s[index >> 3];
        byte now = value ? (byte)(old | mask) : (byte)(old & ~mask);
        if (now != old) { s[index >> 3] = now; Dirty = true; Version++; }
    }

    public void ClearDirty() => Dirty = false;

    /// <summary>The image as an HFE file, with the (possibly changed) track data put back in place.</summary>
    public byte[] ToBytes()
    {
        var output = (byte[])file.Clone();
        for (int t = 0; t < Tracks; t++)
        {
            int perSide = trackLength[t] / 2, blocks = (trackLength[t] + 511) / 512;
            for (int blk = 0; blk < blocks; blk++)
                for (int side = 0; side < 2; side++)
                    for (int i = 0; i < 256; i++)
                    {
                        int index = blk * 256 + i, target = trackOffset[t] + blk * 512 + side * 256 + i;
                        if (index < perSide && target < output.Length) output[target] = bits[t][side][index];
                    }
        }
        return output;
    }
}
