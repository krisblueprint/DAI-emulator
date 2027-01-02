using System.Globalization;
using System.Text;

namespace DAI.Emulator.Core;

/// <summary>Names (labels) and comments for addresses, as shown in the disassembly. Loaded from assembler symbol files or typed in.</summary>
public sealed class DebugSymbols
{
    private readonly Dictionary<ushort, string> byAddress = new();
    private readonly Dictionary<string, ushort> byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ushort, string> comments = new();
    public event Action? Changed;

    public int Count => byAddress.Count;
    public IEnumerable<KeyValuePair<ushort, string>> All => byAddress.OrderBy(k => k.Key);
    public IEnumerable<KeyValuePair<ushort, string>> Comments => comments.OrderBy(k => k.Key);

    public string? NameAt(ushort address) => byAddress.TryGetValue(address, out var n) ? n : null;
    public bool TryGet(string name, out ushort address) => byName.TryGetValue(name, out address);
    public string? CommentAt(ushort address) => comments.TryGetValue(address, out var c) ? c : null;

    /// <summary>Gives an address a name (the first name given to an address is the one shown; every name stays usable in expressions).</summary>
    public void Set(string name, ushort address, bool replace = true)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (byName.TryGetValue(name, out var old) && old != address && byAddress.TryGetValue(old, out var shown) && shown.Equals(name, StringComparison.OrdinalIgnoreCase))
            byAddress.Remove(old);
        byName[name] = address;
        if (replace || !byAddress.ContainsKey(address)) byAddress[address] = name;
        Changed?.Invoke();
    }

    public bool Remove(string name)
    {
        if (!byName.TryGetValue(name, out var addr)) return false;
        byName.Remove(name);
        if (byAddress.TryGetValue(addr, out var shown) && shown.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            byAddress.Remove(addr);
            var other = byName.FirstOrDefault(k => k.Value == addr);
            if (other.Key is not null) byAddress[addr] = other.Key;
        }
        Changed?.Invoke();
        return true;
    }

    public void SetComment(ushort address, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) comments.Remove(address); else comments[address] = text.Trim();
        Changed?.Invoke();
    }

    public void Clear() { byAddress.Clear(); byName.Clear(); comments.Clear(); Changed?.Invoke(); }

    /// <summary>The label at or just before an address ("LOOP+3"), within a window; null when none is near.</summary>
    public string? Describe(ushort address, int window = 64)
    {
        for (int d = 0; d <= window && address - d >= 0; d++)
            if (byAddress.TryGetValue((ushort)(address - d), out var n)) return d == 0 ? n : n + "+" + d.ToString("X");
        return null;
    }

    /// <summary>Reads symbols from text. Accepted lines (case-insensitive, ';' starts a comment):
    /// "NAME 1A2B", "NAME EQU 1A2Bh", "NAME: 1A2B", "1A2B NAME", "NAME = $1A2B", "label 0x1A2B". Returns the number of symbols added.</summary>
    public int LoadText(string text)
    {
        int added = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ', '\t');
            int semi = line.IndexOf(';');
            if (semi >= 0) line = line[..semi].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(new[] { ' ', '\t', ':', '=', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            parts.RemoveAll(p => p.Equals("EQU", StringComparison.OrdinalIgnoreCase) || p.Equals("DEFL", StringComparison.OrdinalIgnoreCase));
            if (parts.Count != 2) continue;
            string? name = null; int? addr = null;
            if (TryNumber(parts[1], out var a1) && IsName(parts[0])) { name = parts[0]; addr = a1; }
            else if (TryNumber(parts[0], out var a0) && IsName(parts[1])) { name = parts[1]; addr = a0; }
            if (name is null || addr is null || addr < 0 || addr > 0xFFFF) continue;
            Set(name, (ushort)addr.Value, replace: false); added++;
        }
        return added;
    }

    private static bool IsName(string s) => s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_' || s[0] == '.' || s[0] == '@') && s.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '@' or '$');

    /// <summary>Hexadecimal number as typed in symbol files and commands: "1A2B", "1A2Bh", "$1A2B", "0x1A2B"; "#123" or "123." is decimal.</summary>
    public static bool TryNumber(string s, out int value)
    {
        value = 0; s = s.Trim();
        if (s.Length == 0) return false;
        if (s[0] == '#') return int.TryParse(s.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        if (s.EndsWith('.') && s.Length > 1) return int.TryParse(s.AsSpan(0, s.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        if (s[0] == '$') s = s[1..];
        else if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        else if (s.EndsWith('h') || s.EndsWith('H')) s = s[..^1];
        if (s.Length == 0 || s.Length > 8) return false;
        return int.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        foreach (var (a, n) in All) sb.Append(n).Append(' ').Append(a.ToString("X4")).Append('\n');
        foreach (var name in byName.Where(k => !byAddress.TryGetValue(k.Value, out var shown) || !shown.Equals(k.Key, StringComparison.OrdinalIgnoreCase)))
            sb.Append(name.Key).Append(' ').Append(name.Value.ToString("X4")).Append('\n');
        foreach (var (a, c) in Comments) sb.Append("; @").Append(a.ToString("X4")).Append(' ').Append(c.Replace("\n", " ")).Append('\n');
        return sb.ToString();
    }

    /// <summary>Reads back the comments written by <see cref="ToText"/> ("; @1A2B text"), in addition to <see cref="LoadText"/>.</summary>
    public int LoadSession(string text)
    {
        int n = LoadText(text);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ');
            if (!line.StartsWith("; @")) continue;
            int sp = line.IndexOf(' ', 3);
            string addr = sp < 0 ? line[3..] : line[3..sp];
            if (TryNumber(addr, out var a)) { comments[(ushort)a] = sp < 0 ? "" : line[(sp + 1)..]; }
        }
        Changed?.Invoke();
        return n;
    }
}
