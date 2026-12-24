using System.Buffers.Binary;
using System.Text;

namespace DAI.Emulator.Core;

/// <summary>Mono audio samples in the range -1..1. Reads PCM (8, 16, 24, 32 bit) and float WAV files of any sample rate
/// (the first channel is used, as MAME does) and writes 16-bit mono PCM.</summary>
public sealed record DaiWav(float[] Samples, int SampleRate)
{
    public double Seconds => Samples.Length / (double)SampleRate;

    public static DaiWav Parse(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new FormatException("Dit is geen WAV-bestand.");
        int format = 0, channels = 0, rate = 0, bits = 0, dataStart = -1, dataLength = 0;
        int pos = 12;
        while (pos + 8 <= file.Length)
        {
            var id = file.Slice(pos, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(pos + 4, 4));
            pos += 8;
            int available = file.Length - pos;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || available < 16) throw new FormatException("Beschadigd WAV-bestand (fmt).");
                format = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 2, 2));
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(pos + 4, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 14, 2));
                if (format == 0xFFFE && size >= 26 && available >= 26) // WAVE_FORMAT_EXTENSIBLE: real format in the sub-format GUID
                    format = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(pos + 24, 2));
            }
            else if (id.SequenceEqual("data"u8))
            {
                // Streamed recordings leave the size at 0 or too large: then the data runs to the end of the file.
                dataStart = pos;
                dataLength = size == 0 || size > available ? available : (int)size;
                break;
            }
            long next = pos + (long)size + (size & 1);
            if (next > file.Length) break;
            pos = (int)next;
        }
        if (format == 0 || dataStart < 0) throw new FormatException("Beschadigd WAV-bestand (fmt of data ontbreekt).");
        if (channels < 1 || rate < 1000 || rate > 400_000) throw new FormatException("Niet ondersteunde WAV-instellingen.");
        bool isFloat = format == 3;
        if (!(format == 1 && bits is 8 or 16 or 24 or 32) && !(isFloat && bits is 32 or 64))
            throw new FormatException($"Niet ondersteund WAV-formaat (code {format}, {bits} bit).");

        int bytes = bits / 8, frame = bytes * channels, count = dataLength / frame;
        var samples = new float[count];
        var data = file.Slice(dataStart, dataLength);
        for (int i = 0; i < count; i++)
        {
            var s = data.Slice(i * frame, bytes);
            samples[i] = format == 1
                ? bits switch
                {
                    8 => (s[0] - 128) / 128f,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                    24 => (((s[2] << 24) | (s[1] << 16) | (s[0] << 8)) >> 8) / 8388608f,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f
                }
                : bits == 32 ? BinaryPrimitives.ReadSingleLittleEndian(s) : (float)BinaryPrimitives.ReadDoubleLittleEndian(s);
        }
        return new DaiWav(samples, rate);
    }

    public byte[] ToBytes()
    {
        int dataLength = checked(Samples.Length * 2);
        var file = new byte[44 + dataLength];
        var span = file.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataLength);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);          // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);          // mono
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataLength);
        for (int i = 0; i < Samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..], (short)Math.Round(Math.Clamp(Samples[i], -1f, 1f) * 32767f));
        return file;
    }
}
