namespace DAI.Emulator.Core;

/// <summary>What an instruction does to the flow of the program (for stepping over calls, call stacks and colouring).</summary>
public enum InstructionKind { Normal, Jump, ConditionalJump, Call, ConditionalCall, Return, ConditionalReturn, Restart, Halt, JumpHL }

/// <summary>One disassembled 8080 instruction.</summary>
public readonly record struct Instruction(ushort Address, int Length, string Mnemonic, string Operands, InstructionKind Kind, int Target, byte Opcode)
{
    /// <summary>"MVI A,12h": mnemonic and operands as one line.</summary>
    public string Text => Operands.Length == 0 ? Mnemonic : Mnemonic.PadRight(Math.Max(5, Mnemonic.Length + 1)) + Operands;
    /// <summary>True for CALL, Ccc and RST: the instructions that "step over" runs in one go.</summary>
    public bool IsCall => Kind is InstructionKind.Call or InstructionKind.ConditionalCall or InstructionKind.Restart;
    public bool IsReturn => Kind is InstructionKind.Return or InstructionKind.ConditionalReturn;
    public ushort Next => (ushort)(Address + Length);
}

/// <summary>How numbers are written in the disassembly.</summary>
public enum HexStyle { Intel, Dollar, CStyle }

/// <summary>Intel 8080 (and 8085 RIM/SIM) disassembler. Undocumented opcodes get a star, as the emulated CPU treats them as aliases.</summary>
public static class Disassembler
{
    private static readonly string[] Regs = { "B", "C", "D", "E", "H", "L", "M", "A" };
    private static readonly string[] PairNames = { "B", "D", "H", "SP" };
    private static readonly string[] PushNames = { "B", "D", "H", "PSW" };
    private static readonly string[] Cond = { "NZ", "Z", "NC", "C", "PO", "PE", "P", "M" };
    private static readonly string[] AluReg = { "ADD", "ADC", "SUB", "SBB", "ANA", "XRA", "ORA", "CMP" };
    private static readonly string[] AluImm = { "ADI", "ACI", "SUI", "SBI", "ANI", "XRI", "ORI", "CPI" };

    /// <summary>Instruction length in bytes (1, 2 or 3).</summary>
    public static int Length(byte op)
    {
        if (op >= 0x40 && op <= 0xBF) return 1;
        if ((op & 0xC7) == 0x06 || (op & 0xC7) == 0xC6) return 2;
        if ((op & 0xCF) == 0x01) return 3;
        if ((op & 0xC7) == 0xC2 || (op & 0xC7) == 0xC4) return 3;
        switch (op)
        {
            case 0x22: case 0x2A: case 0x32: case 0x3A: case 0xC3: case 0xCB: case 0xCD: case 0xDD: case 0xED: case 0xFD: return 3;
            case 0xD3: case 0xDB: return 2;
            default: return 1;
        }
    }

    /// <summary>Formats a number: 12h / 0A5h, $12 or 0x12, with the given width (2 or 4 digits).</summary>
    public static string Num(int value, int digits, HexStyle style = HexStyle.Intel)
    {
        string h = value.ToString("X" + digits);
        return style switch
        {
            HexStyle.Dollar => "$" + h,
            HexStyle.CStyle => "0x" + h,
            _ => (h[0] >= 'A' ? "0" : "") + h + "h",
        };
    }

    /// <summary>Disassembles the instruction at <paramref name="address"/>. <paramref name="read"/> gives the bytes (no side effects!);
    /// <paramref name="symbol"/> may turn an address into a label name (or null).</summary>
    public static Instruction Decode(Func<ushort, byte> read, ushort address, Func<ushort, string?>? symbol = null, HexStyle style = HexStyle.Intel, bool is8085 = false)
    {
        byte op = read(address);
        int len = Length(op);
        int d8 = len >= 2 ? read((ushort)(address + 1)) : 0;
        int d16 = len == 3 ? d8 | (read((ushort)(address + 2)) << 8) : d8;
        string N8(int v) => Num(v, 2, style);
        string A16(int v) => symbol?.Invoke((ushort)v) ?? Num(v, 4, style);
        string N16(int v) => Num(v, 4, style);
        string mn; string ops = ""; var kind = InstructionKind.Normal; int target = -1;

        if (op >= 0x40 && op <= 0x7F)
        {
            if (op == 0x76) { mn = "HLT"; kind = InstructionKind.Halt; }
            else { mn = "MOV"; ops = Regs[(op >> 3) & 7] + "," + Regs[op & 7]; }
        }
        else if (op >= 0x80 && op <= 0xBF) { mn = AluReg[(op >> 3) & 7]; ops = Regs[op & 7]; }
        else if ((op & 0xC7) == 0x06) { mn = "MVI"; ops = Regs[(op >> 3) & 7] + "," + N8(d8); }
        else if ((op & 0xC7) == 0x04) { mn = "INR"; ops = Regs[(op >> 3) & 7]; }
        else if ((op & 0xC7) == 0x05) { mn = "DCR"; ops = Regs[(op >> 3) & 7]; }
        else if ((op & 0xCF) == 0x01) { mn = "LXI"; ops = PairNames[(op >> 4) & 3] + "," + (symbol?.Invoke((ushort)d16) ?? N16(d16)); }
        else if ((op & 0xCF) == 0x03) { mn = "INX"; ops = PairNames[(op >> 4) & 3]; }
        else if ((op & 0xCF) == 0x0B) { mn = "DCX"; ops = PairNames[(op >> 4) & 3]; }
        else if ((op & 0xCF) == 0x09) { mn = "DAD"; ops = PairNames[(op >> 4) & 3]; }
        else if ((op & 0xC7) == 0xC7) { mn = "RST"; ops = ((op >> 3) & 7).ToString(); kind = InstructionKind.Restart; target = op & 0x38; }
        else if ((op & 0xC7) == 0xC0) { mn = "R" + Cond[(op >> 3) & 7]; kind = InstructionKind.ConditionalReturn; }
        else if ((op & 0xC7) == 0xC2) { mn = "J" + Cond[(op >> 3) & 7]; ops = A16(d16); kind = InstructionKind.ConditionalJump; target = d16; }
        else if ((op & 0xC7) == 0xC4) { mn = "C" + Cond[(op >> 3) & 7]; ops = A16(d16); kind = InstructionKind.ConditionalCall; target = d16; }
        else if ((op & 0xCF) == 0xC5) { mn = "PUSH"; ops = PushNames[(op >> 4) & 3]; }
        else if ((op & 0xCF) == 0xC1) { mn = "POP"; ops = PushNames[(op >> 4) & 3]; }
        else if ((op & 0xC7) == 0xC6) { mn = AluImm[(op >> 3) & 7]; ops = N8(d8); }
        else switch (op)
        {
            case 0x00: mn = "NOP"; break;
            case 0x08: case 0x10: case 0x18: case 0x28: case 0x38: mn = "*NOP"; break;
            case 0x20: if (is8085) mn = "RIM"; else mn = "*NOP"; break;
            case 0x30: if (is8085) mn = "SIM"; else mn = "*NOP"; break;
            case 0x02: mn = "STAX"; ops = "B"; break;
            case 0x12: mn = "STAX"; ops = "D"; break;
            case 0x0A: mn = "LDAX"; ops = "B"; break;
            case 0x1A: mn = "LDAX"; ops = "D"; break;
            case 0x07: mn = "RLC"; break;
            case 0x0F: mn = "RRC"; break;
            case 0x17: mn = "RAL"; break;
            case 0x1F: mn = "RAR"; break;
            case 0x22: mn = "SHLD"; ops = A16(d16); break;
            case 0x2A: mn = "LHLD"; ops = A16(d16); break;
            case 0x32: mn = "STA"; ops = A16(d16); break;
            case 0x3A: mn = "LDA"; ops = A16(d16); break;
            case 0x27: mn = "DAA"; break;
            case 0x2F: mn = "CMA"; break;
            case 0x37: mn = "STC"; break;
            case 0x3F: mn = "CMC"; break;
            case 0xC3: mn = "JMP"; ops = A16(d16); kind = InstructionKind.Jump; target = d16; break;
            case 0xCB: mn = "*JMP"; ops = A16(d16); kind = InstructionKind.Jump; target = d16; break;
            case 0xC9: mn = "RET"; kind = InstructionKind.Return; break;
            case 0xD9: mn = "*RET"; kind = InstructionKind.Return; break;
            case 0xCD: mn = "CALL"; ops = A16(d16); kind = InstructionKind.Call; target = d16; break;
            case 0xDD: case 0xED: case 0xFD: mn = "*CALL"; ops = A16(d16); kind = InstructionKind.Call; target = d16; break;
            case 0xD3: mn = "OUT"; ops = N8(d8); break;
            case 0xDB: mn = "IN"; ops = N8(d8); break;
            case 0xE3: mn = "XTHL"; break;
            case 0xE9: mn = "PCHL"; kind = InstructionKind.JumpHL; break;
            case 0xEB: mn = "XCHG"; break;
            case 0xF9: mn = "SPHL"; break;
            case 0xF3: mn = "DI"; break;
            case 0xFB: mn = "EI"; break;
            default: mn = "DB"; ops = N8(op); break;
        }
        return new Instruction(address, len, mn, ops, kind, target, op);
    }

    /// <summary>Bytes of an instruction as "3E 2A".</summary>
    public static string HexBytes(Func<ushort, byte> read, ushort address, int length)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < length; i++) { if (i > 0) sb.Append(' '); sb.Append(read((ushort)(address + i)).ToString("X2")); }
        return sb.ToString();
    }

    /// <summary>
    /// Finds where the instruction that ends right before <paramref name="address"/> starts, <paramref name="lines"/> instructions back.
    /// Code is not self-describing on the 8080, so the start is a best guess: preference goes to a decoding in which known
    /// instruction starts (<paramref name="known"/>: addresses that really were executed) are hit, otherwise the decoding that
    /// lands exactly on <paramref name="address"/> and has the most 'sensible' instructions.
    /// </summary>
    public static ushort StepBack(Func<ushort, byte> read, ushort address, int lines, Func<ushort, bool>? known = null)
    {
        if (lines <= 0) return address;
        int span = lines * 3 + 12;
        var score = new Dictionary<int, int>();
        int fallback = address - lines;
        for (int back = lines; back <= span; back++)
        {
            int start = address - back;
            if (start < 0) break;
            int p = start; var starts = new List<int>();
            while (p < address) { starts.Add(p); p += Length(read((ushort)p)); }
            if (p != address || starts.Count < lines) continue;
            // Every decoding that lands exactly on the address votes for where the 'lines'-th instruction back starts.
            int s = starts[starts.Count - lines]; int chain = 4;
            for (int i = starts.Count - lines; i < starts.Count; i++)
            {
                int a = starts[i];
                if (known != null && known((ushort)a)) chain += 8;
                byte op = read((ushort)a);
                if (op == 0x00 || op == 0xFF) chain -= 1;                    // runs of NOP / RST 7 are usually data or filler
                if (op is 0x08 or 0x10 or 0x18 or 0x28 or 0x38 or 0xCB or 0xD9 or 0xDD or 0xED or 0xFD) chain -= 3;   // undocumented opcodes
            }
            score[s] = score.GetValueOrDefault(s) + Math.Max(1, chain);
        }
        if (score.Count == 0) return (ushort)Math.Max(0, fallback);
        return (ushort)score.OrderByDescending(k => k.Value).ThenByDescending(k => k.Key).First().Key;
    }
}
