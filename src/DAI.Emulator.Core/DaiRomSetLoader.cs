using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DAI.Emulator.Core;

public static class DaiRomSetLoader
{
    public const int ChipSize = 8192;

    public static byte[] Decode(byte[] input, int size = ChipSize, bool allowPartial = false)
    {
        if (input.Length == size) return (byte[])input.Clone();
        var text = Encoding.ASCII.GetString(input).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (!text.StartsWith(":", StringComparison.Ordinal))
            throw new FormatException($"Verwacht een BIN van {size} bytes of Intel HEX records beginnend met ':'.");
        var result = Enumerable.Repeat((byte)0xFF, size).ToArray();
        var seen = new bool[size];
        int? baseAddress = null;
        uint upper = 0;
        bool eof = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (eof) throw new FormatException("Gegevens na EOF-record.");
            if (!line.StartsWith(":", StringComparison.Ordinal) || (line.Length - 1) % 2 != 0)
                throw new FormatException("Ongeldig Intel HEX-record.");
            byte[] record;
            try { record = Convert.FromHexString(line.Substring(1)); }
            catch (FormatException) { throw new FormatException("Ongeldige hex-tekens."); }
            if (record.Length < 5 || record.Length != record[0] + 5 || (record.Sum(b => (int)b) & 255) != 0)
                throw new FormatException("Ongeldige recordlengte of checksum.");
            int len = record[0], address = (record[1] << 8) | record[2], type = record[3];
            if (type == 1)
            {
                if (len != 0) throw new FormatException("Ongeldig EOF-record.");
                eof = true; continue;
            }
            if (type == 2 || type == 4)
            {
                if (len != 2 || address != 0) throw new FormatException("Ongeldig extended-address-record.");
                upper = (uint)((record[4] << 8) | record[5]) << (type == 2 ? 4 : 16);
                continue;
            }
            if (type == 3 || type == 5) continue;
            if (type != 0) throw new FormatException("Onbekend Intel HEX-recordtype.");
            uint absolute = upper + (uint)address;
            if (baseAddress is null) baseAddress = checked((int)absolute);
            for (int i = 0; i < len; i++)
            {
                long offset = (long)absolute + i - baseAddress.Value;
                if (offset < 0 || offset >= size) throw new FormatException("ROM-adres buiten bereik.");
                int p = (int)offset;
                if (seen[p] && result[p] != record[4 + i]) throw new FormatException("Conflicterende HEX-data.");
                seen[p] = true;
                result[p] = record[4 + i];
            }
        }
        if (!eof) throw new FormatException("Intel HEX EOF-record ontbreekt.");
        if (!allowPartial && seen.Count(v => v) != size) throw new FormatException("HEX bevat geen volledige ROM.");
        return result;
    }

    // Explicit physical chip mapping; caller must verify source ROM identities.
    public static byte[] Assemble(byte[] ic73, byte[] ic71, byte[] ic72)
    {
        if (ic73.Length != ChipSize || ic71.Length != ChipSize || ic72.Length != ChipSize)
            throw new ArgumentException("Elke ROM-chip moet exact 8192 bytes bevatten.");
        return ic73.Concat(ic71).Concat(ic72).ToArray();
    }
}
