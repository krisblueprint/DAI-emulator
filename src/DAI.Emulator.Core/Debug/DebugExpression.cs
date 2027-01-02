namespace DAI.Emulator.Core;

/// <summary>What an expression can look at: registers, memory, labels and the extra values of a watchpoint (<c>addr</c>, <c>value</c>).</summary>
public interface IDebugContext
{
    bool TryGetVariable(string name, out long value);
    byte ReadByte(ushort address);
    bool TrySymbol(string name, out ushort address);
}

public sealed class DebugExpressionException(string message) : Exception(DaiText.Tr(message));

/// <summary>
/// A small expression language for conditional breakpoints, watches and the command line.
/// Numbers are hexadecimal (1A2B, 1A2Bh, $1A2B, 0x1A2B); decimal is #123 or 123. .
/// Registers: a b c d e h l bc de hl sp pc psw f, flags z s p cy ac, ie (interrupts enabled), cycles, frame.
/// Memory: [addr] is a byte, {addr} a word (little-endian). Labels by name (or @name). Operators: + - * / % &amp; | ^ ~ ! &lt;&lt; &gt;&gt; == != &lt; &lt;= &gt; &gt;= &amp;&amp; ||.
/// </summary>
public sealed class DebugExpression
{
    private abstract record Node;
    private sealed record Num(long V) : Node;
    private sealed record Var(string Name) : Node;
    private sealed record Mem(Node Addr, bool Word) : Node;
    private sealed record Un(char Op, Node A) : Node;
    private sealed record Bin(string Op, Node A, Node B) : Node;

    private readonly Node root;
    public string Source { get; }

    private DebugExpression(string source, Node root) { Source = source; this.root = root; }

    /// <summary>Parses an expression; throws <see cref="DebugExpressionException"/> with a readable message when it is wrong.</summary>
    public static DebugExpression Parse(string text, IDebugContext? namesCheck = null)
    {
        var p = new Parser(text, namesCheck);
        var node = p.ParseAll();
        return new DebugExpression(text.Trim(), node);
    }

    public static bool TryParse(string text, out DebugExpression? expr, out string error, IDebugContext? namesCheck = null)
    {
        try { expr = Parse(text, namesCheck); error = ""; return true; }
        catch (DebugExpressionException ex) { expr = null; error = ex.Message; return false; }
    }

    public long Evaluate(IDebugContext ctx) => Eval(root, ctx);
    public bool EvaluateBool(IDebugContext ctx) => Eval(root, ctx) != 0;

    private static long Eval(Node n, IDebugContext c)
    {
        switch (n)
        {
            case Num x: return x.V;
            case Var v:
                if (c.TryGetVariable(v.Name, out var val)) return val;
                if (c.TrySymbol(v.Name, out var sym)) return sym;
                throw new DebugExpressionException($"Onbekende naam '{v.Name}'");
            case Mem m:
            {
                ushort a = (ushort)Eval(m.Addr, c);
                return m.Word ? c.ReadByte(a) | (c.ReadByte((ushort)(a + 1)) << 8) : c.ReadByte(a);
            }
            case Un u:
            {
                long a = Eval(u.A, c);
                return u.Op switch { '-' => -a, '~' => ~a, '!' => a == 0 ? 1 : 0, _ => a };
            }
            case Bin b:
            {
                if (b.Op == "&&") return Eval(b.A, c) != 0 && Eval(b.B, c) != 0 ? 1 : 0;
                if (b.Op == "||") return Eval(b.A, c) != 0 || Eval(b.B, c) != 0 ? 1 : 0;
                long x = Eval(b.A, c), y = Eval(b.B, c);
                return b.Op switch
                {
                    "+" => x + y, "-" => x - y, "*" => x * y,
                    "/" => y == 0 ? throw new DebugExpressionException("Deling door nul") : x / y,
                    "%" => y == 0 ? throw new DebugExpressionException("Deling door nul") : x % y,
                    "&" => x & y, "|" => x | y, "^" => x ^ y,
                    "<<" => x << (int)(y & 31), ">>" => x >> (int)(y & 31),
                    "==" => x == y ? 1 : 0, "!=" => x != y ? 1 : 0,
                    "<" => x < y ? 1 : 0, "<=" => x <= y ? 1 : 0, ">" => x > y ? 1 : 0, ">=" => x >= y ? 1 : 0,
                    _ => throw new DebugExpressionException("Onbekende operator " + b.Op),
                };
            }
        }
        throw new DebugExpressionException("Ongeldige uitdrukking");
    }

    private sealed class Parser
    {
        private readonly string s; private int i; private readonly IDebugContext? names;
        public Parser(string text, IDebugContext? names) { s = text; this.names = names; }

        public Node ParseAll()
        {
            Skip();
            if (i >= s.Length) throw new DebugExpressionException("Lege uitdrukking");
            var n = Or();
            Skip();
            if (i < s.Length) throw new DebugExpressionException($"Onverwacht teken '{s[i]}' op positie {i + 1}");
            return n;
        }

        private void Skip() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        private bool Eat(string op) { Skip(); if (string.CompareOrdinal(s, i, op, 0, op.Length) == 0) { i += op.Length; return true; } return false; }
        private bool Peek(string op) { Skip(); return string.CompareOrdinal(s, i, op, 0, op.Length) == 0; }

        private Node Or() { var a = And(); while (Eat("||")) a = new Bin("||", a, And()); return a; }
        private Node And() { var a = BitOr(); while (Eat("&&")) a = new Bin("&&", a, BitOr()); return a; }
        private Node BitOr() { var a = BitXor(); while (Peek("|") && !Peek("||")) { Eat("|"); a = new Bin("|", a, BitXor()); } return a; }
        private Node BitXor() { var a = BitAnd(); while (Eat("^")) a = new Bin("^", a, BitAnd()); return a; }
        private Node BitAnd() { var a = Equality(); while (Peek("&") && !Peek("&&")) { Eat("&"); a = new Bin("&", a, Equality()); } return a; }
        private Node Equality()
        {
            var a = Relation();
            while (true)
            {
                if (Eat("==")) a = new Bin("==", a, Relation());
                else if (Eat("!=")) a = new Bin("!=", a, Relation());
                else return a;
            }
        }
        private Node Relation()
        {
            var a = Shift();
            while (true)
            {
                if (Eat("<=")) a = new Bin("<=", a, Shift());
                else if (Eat(">=")) a = new Bin(">=", a, Shift());
                else if (Peek("<") && !Peek("<<")) { Eat("<"); a = new Bin("<", a, Shift()); }
                else if (Peek(">") && !Peek(">>")) { Eat(">"); a = new Bin(">", a, Shift()); }
                else return a;
            }
        }
        private Node Shift()
        {
            var a = Add();
            while (true)
            {
                if (Eat("<<")) a = new Bin("<<", a, Add());
                else if (Eat(">>")) a = new Bin(">>", a, Add());
                else return a;
            }
        }
        private Node Add()
        {
            var a = Mul();
            while (true)
            {
                if (Eat("+")) a = new Bin("+", a, Mul());
                else if (Eat("-")) a = new Bin("-", a, Mul());
                else return a;
            }
        }
        private Node Mul()
        {
            var a = Unary();
            while (true)
            {
                if (Eat("*")) a = new Bin("*", a, Unary());
                else if (Eat("/")) a = new Bin("/", a, Unary());
                else if (Eat("%")) a = new Bin("%", a, Unary());
                else return a;
            }
        }
        private Node Unary()
        {
            Skip();
            if (Peek("!") && !Peek("!=")) { Eat("!"); return new Un('!', Unary()); }
            if (Eat("~")) return new Un('~', Unary());
            if (Eat("-")) return new Un('-', Unary());
            if (Eat("+")) return Unary();
            return Primary();
        }
        private Node Primary()
        {
            Skip();
            if (i >= s.Length) throw new DebugExpressionException("Uitdrukking is onvolledig");
            char c = s[i];
            if (c == '(') { i++; var n = Or(); if (!Eat(")")) throw new DebugExpressionException("Ontbrekende )"); return n; }
            if (c == '[') { i++; var n = Or(); if (!Eat("]")) throw new DebugExpressionException("Ontbrekende ]"); return new Mem(n, false); }
            if (c == '{') { i++; var n = Or(); if (!Eat("}")) throw new DebugExpressionException("Ontbrekende }"); return new Mem(n, true); }
            if (c == '\'' && i + 2 < s.Length && s[i + 2] == '\'') { var v = s[i + 1]; i += 3; return new Num(v); }
            if (c == '#' || c == '$' || char.IsDigit(c))
            {
                int start = i;
                if (c == '#' || c == '$') i++;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.' && i + 1 >= s.Length)) i++;
                string tok = s[start..i];
                if (c != '#' && c != '$' && i < s.Length && s[i] == '.') { i++; tok += "."; }
                if (!DebugSymbols.TryNumber(tok, out int num)) throw new DebugExpressionException($"Ongeldig getal '{tok}'");
                return new Num((uint)num);
            }
            if (char.IsLetter(c) || c == '_' || c == '@' || c == '.')
            {
                int start = i;
                if (c == '@') i++;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '.' or '$')) i++;
                string name = s[start..i];
                if (name.StartsWith('@')) return new Var(name[1..]);          // forces a label
                // a word of only hexadecimal digits is a number (FF, BEEF), unless it is a register name or a known label
                if (!DebugContextNames.IsVariable(name) && name.All(Uri.IsHexDigit) && !(names is not null && names.TrySymbol(name, out _)) && DebugSymbols.TryNumber(name, out int hex))
                    return new Num((uint)hex);
                return new Var(name);
            }
            throw new DebugExpressionException($"Onverwacht teken '{c}' op positie {i + 1}");
        }
    }

}

/// <summary>The names that are registers or fixed values (so they never read as hexadecimal numbers).</summary>
public static class DebugContextNames
{
    private static readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase)
    { "a", "b", "c", "d", "e", "h", "l", "f", "bc", "de", "hl", "sp", "pc", "psw", "z", "s", "p", "cy", "ac", "ie", "cycles", "frame", "addr", "value", "rom" };
    public static bool IsVariable(string name) => names.Contains(name);
}
