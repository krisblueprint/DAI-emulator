using System.Text;

namespace DAI.Emulator.Core;

/// <summary>The debugger's command line (like MAME's): "bp 1000", "g", "s 5", "d hl", "m 8000", "wp 5000,10,w", "e 8000 12 34", "find 0 ffff 'DAI'" ... Type "help".</summary>
public sealed class DebugCommands(DaiDebugger dbg)
{
    private readonly List<string> history = new();
    public IReadOnlyList<string> History => history;

    /// <summary>The address the disassembly window / "d" continues from, set by commands.</summary>
    public ushort? DisassemblyAddress { get; private set; }
    /// <summary>The address the memory window shows, set by "m".</summary>
    public ushort? MemoryAddress { get; private set; }
    public event Action<ushort>? ShowDisassemblyAt;
    public event Action<ushort>? ShowMemoryAt;
    private ushort lastD, lastM;

    public static string HelpText => DaiText.Language switch { DaiLanguage.Dutch => HelpTextNl, DaiLanguage.French => HelpTextFr, _ => HelpTextEn };

    private static string T(string nl) => DaiText.Tr(nl);
    private static string F(string nl, params object[] args) => DaiText.Format(nl, args);
    private string OnOff(bool on) => T(on ? "aan" : "uit");

    private const string HelpTextNl =
@"Commando's (getallen zijn hex: 1A2B, 1A2Bh, $1A2B; decimaal: #123; ook labels, registers en [adres] mogen):
  g [adres]            laat de DAI lopen (tot adres)     pause              stop de DAI
  s [n]  / step        n instructies (standaard 1)       n / over           stap over CALL heen
  out                  tot de routine terugkeert         gt adres           loop tot adres
  fr                   één beeld (20 ms)                 cyc n              loop n cycli
  irq                  loop tot de volgende interrupt    brk irq|halt on|off  stop bij interrupt/HLT
  bp adres [if voorwaarde] [log tekst met {expr}]        bpl     lijst      bpclear [nr]   bpdis nr   bpen nr
  wp adres[,lengte[,r|w|rw]] [if voorwaarde]             wpl     lijst      wpclear [nr]
  watch expr           kijk-uitdrukking                  unwatch [nr]       watches   toont de waarden
  r                    registers                         r naam=waarde      (a b c d e h l bc de hl sp pc f z s p cy ac ie)
  d [adres] [n]        disassembleer                     m [adres] [n]      hexdump
  e adres b1 b2 ...    schrijf bytes (RAM)               fill adres len b   vul geheugen
  find adres len b1 b2 | 'tekst'   zoek bytes            load bestand adres / save bestand adres len
  label naam adres     geef een naam                     labels [deel]      unlabel naam
  loadsym bestand      lees labels (.sym)                savesym bestand    comment adres tekst
  hist [n]             laatste n instructies             calls              call-stack
  trace bestand|off    schrijf elke instructie naar een bestand
  eval expr  (of p)    reken uit                         cls                wis dit venster
Voorwaarden: a==5 && [8000]!=0, hl>=4000, (b|c)==0, cy, {sp}==1234 ...  In een watchpoint ook: addr, value, old.";

    private const string HelpTextEn =
@"Commands (numbers are hex: 1A2B, 1A2Bh, $1A2B; decimal: #123; labels, registers and [address] are allowed too):
  g [address]          run the DAI (until address)       pause              stop the DAI
  s [n]  / step        n instructions (default 1)        n / over           step over a CALL
  out                  until the routine returns         gt address         run until address
  fr                   one frame (20 ms)                 cyc n              run n cycles
  irq                  run until the next interrupt      brk irq|halt on|off  break on interrupt/HLT
  bp address [if condition] [log text with {expr}]       bpl     list       bpclear [no]   bpdis no   bpen no
  wp address[,length[,r|w|rw]] [if condition]            wpl     list       wpclear [no]
  watch expr           watch expression                  unwatch [no]       watches   shows the values
  r                    registers                         r name=value       (a b c d e h l bc de hl sp pc f z s p cy ac ie)
  d [address] [n]      disassemble                       m [address] [n]    hex dump
  e address b1 b2 ...  write bytes (RAM)                 fill address len b   fill memory
  find address len b1 b2 | 'text'   search bytes         load file address / save file address len
  label name address   give a name                       labels [part]      unlabel name
  loadsym file         read labels (.sym)                savesym file       comment address text
  hist [n]             last n instructions               calls              call stack
  trace file|off       write every instruction to a file
  eval expr  (or p)    calculate                         cls                clear this window
Conditions: a==5 && [8000]!=0, hl>=4000, (b|c)==0, cy, {sp}==1234 ...  In a watchpoint also: addr, value, old.";

    private const string HelpTextFr =
@"Commandes (nombres en hexa : 1A2B, 1A2Bh, $1A2B ; décimal : #123 ; étiquettes, registres et [adresse] sont aussi permis) :
  g [adresse]          lance le DAI (jusqu'à l'adresse)  pause              arrête le DAI
  s [n]  / step        n instructions (1 par défaut)     n / over           passe un CALL sans y entrer
  out                  jusqu'au retour de la routine     gt adresse         exécute jusqu'à l'adresse
  fr                   une image (20 ms)                 cyc n              exécute n cycles
  irq                  jusqu'à la prochaine interruption brk irq|halt on|off  arrêt sur interruption/HLT
  bp adresse [if condition] [log texte avec {expr}]      bpl     liste      bpclear [no]   bpdis no   bpen no
  wp adresse[,longueur[,r|w|rw]] [if condition]          wpl     liste      wpclear [no]
  watch expr           expression suivie                 unwatch [no]       watches   affiche les valeurs
  r                    registres                         r nom=valeur       (a b c d e h l bc de hl sp pc f z s p cy ac ie)
  d [adresse] [n]      désassemble                       m [adresse] [n]    dump hexadécimal
  e adresse o1 o2 ...  écrit des octets (RAM)            fill adresse lg o  remplit la mémoire
  find adresse lg o1 o2 | 'texte'   cherche des octets   load fichier adresse / save fichier adresse lg
  label nom adresse    donne un nom                      labels [partie]    unlabel nom
  loadsym fichier      lit des étiquettes (.sym)         savesym fichier    comment adresse texte
  hist [n]             n dernières instructions          calls              pile d'appels
  trace fichier|off    écrit chaque instruction dans un fichier
  eval expr  (ou p)    calcule                           cls                efface cette fenêtre
Conditions : a==5 && [8000]!=0, hl>=4000, (b|c)==0, cy, {sp}==1234 ...  Dans un watchpoint aussi : addr, value, old.";

    public void Execute(string line)
    {
        line = line.Trim();
        if (line.Length == 0) return;
        history.Add(line); if (history.Count > 200) history.RemoveAt(0);
        dbg.Print("> " + line);
        try { Run(line); }
        catch (DebugExpressionException ex) { dbg.Print(T("FOUT: ") + ex.Message); }
        catch (FormatException ex) { dbg.Print(T("FOUT: ") + ex.Message); }
        catch (IOException ex) { dbg.Print(T("FOUT: ") + ex.Message); }
        catch (UnauthorizedAccessException ex) { dbg.Print(T("FOUT: ") + ex.Message); }
    }

    private static (string Head, string Tail) Split(string s)
    {
        s = s.Trim(); int i = 0;
        while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
        return (s[..i], s[i..].Trim());
    }

    private static string[] Words(string s) => s.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);

    private ushort Addr(string text) => (ushort)dbg.Evaluate(text);
    private int Number(string text) => (int)dbg.Evaluate(text);

    private static (string Main, string? Cond, string? Log) SplitIf(string rest)
    {
        string? cond = null, log = null;
        int li = IndexOfWord(rest, "log");
        if (li >= 0) { log = rest[(li + 3)..].Trim(); rest = rest[..li].Trim(); }
        int ci = IndexOfWord(rest, "if");
        if (ci >= 0) { cond = rest[(ci + 2)..].Trim(); rest = rest[..ci].Trim(); }
        return (rest, cond, log);
    }
    private static int IndexOfWord(string s, string word)
    {
        int from = 0;
        while (true)
        {
            int i = s.IndexOf(word, from, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return -1;
            bool startOk = i == 0 || char.IsWhiteSpace(s[i - 1]);
            bool endOk = i + word.Length >= s.Length || char.IsWhiteSpace(s[i + word.Length]);
            if (startOk && endOk) return i;
            from = i + 1;
        }
    }

    private void Run(string line)
    {
        var (cmd, rest) = Split(line);
        switch (cmd.ToLowerInvariant())
        {
            case "help": case "?": case "h": foreach (var l in HelpText.Split('\n')) dbg.Print(l.TrimEnd('\r')); break;
            case "cls": dbg.ClearOutput(); break;

            // ---- run control ----
            case "g": case "go":
                if (rest.Length > 0) dbg.RunTo(Addr(rest)); else dbg.Go();
                break;
            case "pause": case "break": case "stop": dbg.Break(); break;
            case "s": case "step": case "t": case "trace1":
                { int n = rest.Length > 0 ? Number(rest) : 1; if (n <= 1) dbg.StepInto(); else dbg.StepInstructions(n); } break;
            case "n": case "over": case "next": dbg.StepOver(); break;
            case "out": case "so": dbg.StepOut(); break;
            case "gt": case "until": dbg.RunTo(Addr(rest)); break;
            case "fr": case "frame": dbg.StepFrame(); break;
            case "cyc": case "cycles": dbg.RunCycles(Number(rest)); break;
            case "irq": dbg.RunToInterrupt(); break;
            case "brk":
                {
                    var w = Words(rest);
                    if (w.Length < 2) { dbg.Print($"{T("Stop bij interrupt")}: {OnOff(dbg.BreakOnInterrupt)}; {T("stop bij HLT")}: {OnOff(dbg.BreakOnHalt)}"); break; }
                    bool on = w[1].Equals("on", StringComparison.OrdinalIgnoreCase) || w[1] == "1" || w[1].Equals("aan", StringComparison.OrdinalIgnoreCase);
                    if (w[0].StartsWith("irq", StringComparison.OrdinalIgnoreCase)) dbg.BreakOnInterrupt = on;
                    else if (w[0].StartsWith("halt", StringComparison.OrdinalIgnoreCase) || w[0].StartsWith("hlt", StringComparison.OrdinalIgnoreCase)) dbg.BreakOnHalt = on;
                    else dbg.Print(T("Gebruik: brk irq|halt on|off"));
                }
                break;

            // ---- breakpoints ----
            case "bp": case "bpset":
                {
                    var (main, cond, log) = SplitIf(rest);
                    if (main.Length == 0) { Run("bpl"); break; }
                    ushort a = Addr(main);
                    var bp = dbg.AddBreakpoint(a, cond, false, log);
                    dbg.Print(F("Breakpoint {0} op {1}", bp.Id, a.ToString("X4")) + (dbg.Symbols.NameAt(a) is { } nm ? " (" + nm + ")" : "") + (cond is null ? "" : " " + T("als") + " " + cond) + (log is null ? "" : " " + T("met melding")));
                }
                break;
            case "bpl": case "bplist":
                if (dbg.Breakpoints.Count == 0) dbg.Print(T("Geen breakpoints."));
                foreach (var b in dbg.Breakpoints)
                    dbg.Print($"  #{b.Id,-3} {b.Address:X4} {OnOff(b.Enabled),-4} {T("treffers")} {b.HitCount,-5}{(b.Condition is null ? "" : " " + T("als") + " " + b.Condition)}{(b.Message is null ? "" : " log " + b.Message)}{(dbg.Symbols.NameAt(b.Address) is { } n2 ? "  <" + n2 + ">" : "")}");
                break;
            case "bpclear": case "bpc": case "bpdel":
                if (rest.Length == 0) { dbg.ClearBreakpoints(); dbg.Print(T("Alle breakpoints gewist.")); }
                else dbg.Print(T(dbg.RemoveBreakpoint(Number("#" + rest.TrimStart('#'))) ? "Breakpoint gewist." : "Geen breakpoint met dat nummer."));
                break;
            case "bpdis": case "bpdisable": dbg.SetBreakpointEnabled(Number("#" + rest.TrimStart('#')), false); break;
            case "bpen": case "bpenable": dbg.SetBreakpointEnabled(Number("#" + rest.TrimStart('#')), true); break;
            case "bpoff": { ushort a = Addr(rest); foreach (var b in dbg.Breakpoints.Where(x => x.Address == a).ToList()) dbg.SetBreakpointEnabled(b.Id, false); } break;

            // ---- watchpoints ----
            case "wp": case "wpset":
                {
                    var (main, cond, _) = SplitIf(rest);
                    if (main.Length == 0) { Run("wpl"); break; }
                    var w = Words(main);
                    ushort a = Addr(w[0]); int len = w.Length > 1 ? Number(w[1]) : 1;
                    var kind = WatchKind.Write;
                    if (w.Length > 2) kind = w[2].ToLowerInvariant() switch { "r" => WatchKind.Read, "w" => WatchKind.Write, "rw" or "wr" => WatchKind.ReadWrite, _ => throw new FormatException(T("Soort moet r, w of rw zijn")) };
                    var wp = dbg.AddWatchpoint(a, len, kind, cond);
                    dbg.Print($"{T("Watchpoint")} {wp.Id}: {a:X4}-{(a + wp.Length - 1) & 0xFFFF:X4} {T(kind == WatchKind.ReadWrite ? "lezen+schrijven" : kind == WatchKind.Read ? "lezen" : "schrijven")}" + (cond is null ? "" : " " + T("als") + " " + cond));
                }
                break;
            case "wpl": case "wplist":
                if (dbg.Watchpoints.Count == 0) dbg.Print(T("Geen watchpoints."));
                foreach (var w in dbg.Watchpoints)
                    dbg.Print($"  #{w.Id,-3} {w.Start:X4} len {w.Length:X} {(w.Kind == WatchKind.ReadWrite ? "rw" : w.Kind == WatchKind.Read ? "r " : "w ")} {OnOff(w.Enabled),-4} {T("treffers")} {w.HitCount}{(w.Condition is null ? "" : " " + T("als") + " " + w.Condition)}");
                break;
            case "wpclear": case "wpc":
                if (rest.Length == 0) { dbg.ClearWatchpoints(); dbg.Print(T("Alle watchpoints gewist.")); }
                else dbg.Print(T(dbg.RemoveWatchpoint(Number("#" + rest.TrimStart('#'))) ? "Watchpoint gewist." : "Geen watchpoint met dat nummer."));
                break;

            // ---- watch expressions ----
            case "watch": if (rest.Length == 0) Run("watches"); else { var w = dbg.AddWatchExpression(rest); dbg.Print($"{T("Kijk-uitdrukking")} {w.Id}: {w.Text} = {dbg.Format(w)}"); } break;
            case "unwatch":
                if (rest.Length == 0) dbg.ClearWatchExpressions(); else dbg.Print(T(dbg.RemoveWatchExpression(Number("#" + rest.TrimStart('#'))) ? "Gewist." : "Geen kijk-uitdrukking met dat nummer."));
                break;
            case "watches": if (dbg.Watches.Count == 0) dbg.Print(T("Geen kijk-uitdrukkingen.")); foreach (var w in dbg.Watches) dbg.Print($"  #{w.Id,-3} {w.Text} = {dbg.Format(w)}"); break;

            // ---- registers ----
            case "r": case "reg": case "regs":
                if (rest.Length == 0) { PrintRegisters(); break; }
                {
                    int eq = rest.IndexOf('=');
                    string name, value;
                    if (eq >= 0) { name = rest[..eq].Trim(); value = rest[(eq + 1)..].Trim(); }
                    else { var w = Words(rest); name = w[0]; value = w.Length > 1 ? w[1] : ""; }
                    if (value.Length == 0) { dbg.Print($"{name} = {DaiDebugger.FormatValue(dbg.Evaluate(name))}"); break; }
                    if (!dbg.SetRegister(name, Number(value))) dbg.Print(T("Onbekend register") + " " + name);
                    else PrintRegisters();
                }
                break;
            case "set": { var w = Words(rest); if (w.Length < 2 || !dbg.SetRegister(w[0].TrimEnd('='), Number(w[^1]))) dbg.Print(T("Gebruik: set register waarde")); else PrintRegisters(); } break;

            // ---- memory ----
            case "d": case "u": case "dasm":
                {
                    var w = Words(rest);
                    ushort a = w.Length > 0 ? Addr(w[0]) : (lastD != 0 ? lastD : dbg.State.Pc);
                    int n = w.Length > 1 ? Number(w[1]) : 16;
                    ShowDisassemblyAt?.Invoke(a); DisassemblyAddress = a;
                    var lines = dbg.DisassembleLines(a, n);
                    foreach (var ins in lines) dbg.Print(FormatLine(ins));
                    lastD = lines.Count > 0 ? lines[^1].Next : a;
                }
                break;
            case "m": case "dump": case "x":
                {
                    var w = Words(rest);
                    ushort a = w.Length > 0 ? Addr(w[0]) : lastM;
                    int n = w.Length > 1 ? Number(w[1]) : 128;
                    ShowMemoryAt?.Invoke(a); MemoryAddress = a;
                    for (int off = 0; off < n; off += 16)
                    {
                        var sb = new StringBuilder(); var asc = new StringBuilder();
                        sb.Append(((a + off) & 0xFFFF).ToString("X4")).Append("  ");
                        for (int i = 0; i < 16; i++)
                        {
                            if (off + i >= n) { sb.Append("   "); continue; }
                            var v = dbg.Peek((ushort)(a + off + i));
                            sb.Append(v is { } vv ? vv.ToString("X2") : "--").Append(' ');
                            asc.Append(v is >= 32 and < 127 ? (char)v!.Value : '.');
                        }
                        dbg.Print(sb + " " + asc);
                    }
                    lastM = (ushort)(a + n);
                }
                break;
            case "e": case "poke": case "write":
                {
                    var w = Words(rest); if (w.Length < 2) { dbg.Print(T("Gebruik: e adres byte [byte ...]")); break; }
                    ushort a = Addr(w[0]); int ok = 0, bad = 0;
                    for (int i = 1; i < w.Length; i++)
                    {
                        if (w[i].Length >= 2 && (w[i][0] == '\'' || w[i][0] == '"'))
                        { foreach (char ch in w[i].Trim('\'', '"')) { if (dbg.Poke((ushort)(a + ok + bad), (byte)ch)) ok++; else bad++; } continue; }
                        if (dbg.Poke((ushort)(a + ok + bad), (byte)Number(w[i]))) ok++; else bad++;
                    }
                    dbg.Print(F("{0} byte(s) geschreven op {1}", ok, a.ToString("X4")) + (bad > 0 ? ", " + F("{0} niet (ROM of apparaat)", bad) : ""));
                }
                break;
            case "fill":
                {
                    var w = Words(rest); if (w.Length < 3) { dbg.Print(T("Gebruik: fill adres lengte byte")); break; }
                    ushort a = Addr(w[0]); int n = Number(w[1]); byte v = (byte)Number(w[2]); int ok = 0;
                    for (int i = 0; i < n; i++) if (dbg.Poke((ushort)(a + i), v)) ok++;
                    dbg.Print(F("{0} byte(s) gevuld met {1}", ok, v.ToString("X2")));
                }
                break;
            case "find":
                {
                    var w = ParseFindArgs(rest, out var pattern); if (pattern.Count == 0) { dbg.Print(T("Gebruik: find adres lengte byte... of 'tekst'")); break; }
                    ushort a = Addr(w[0]); int n = Number(w[1]); int found = 0;
                    for (int i = 0; i + pattern.Count <= n && found < 100; i++)
                    {
                        bool match = true;
                        for (int k = 0; k < pattern.Count && match; k++) match = dbg.Peek((ushort)(a + i + k)) == pattern[k];
                        if (match) { found++; dbg.Print($"  {(a + i) & 0xFFFF:X4}" + (dbg.Symbols.Describe((ushort)(a + i)) is { } d ? "  <" + d + ">" : "")); }
                    }
                    dbg.Print(found == 0 ? T("Niet gevonden.") : found >= 100 ? T("(eerste 100 treffers)") : F("{0} treffer(s).", found));
                }
                break;
            case "load":
                {
                    var (file, addrText) = SplitFileArg(rest); ushort a = Addr(addrText);
                    var data = File.ReadAllBytes(file); int ok = 0;
                    for (int i = 0; i < data.Length && a + i <= 0xFFFF; i++) if (dbg.Poke((ushort)(a + i), data[i])) ok++;
                    dbg.Print(F("{0} van {1} byte(s) geladen op {2}.", ok, data.Length, a.ToString("X4")));
                }
                break;
            case "save":
                {
                    var (file, args) = SplitFileArg(rest); var w = Words(args); if (w.Length < 2) { dbg.Print(T("Gebruik: save bestand adres lengte")); break; }
                    ushort a = Addr(w[0]); int n = Number(w[1]);
                    var data = new byte[n]; for (int i = 0; i < n; i++) data[i] = dbg.Peek((ushort)(a + i)) ?? 0xFF;
                    File.WriteAllBytes(file, data); dbg.Print(F("{0} byte(s) opgeslagen vanaf {1} in {2}", n, a.ToString("X4"), file));
                }
                break;

            // ---- symbols ----
            case "label": case "sym":
                { var w = Words(rest); if (w.Length < 2) { dbg.Print(T("Gebruik: label naam adres")); break; } ushort a = Addr(w[1]); dbg.Symbols.Set(w[0], a); dbg.Print($"{w[0]} = {a:X4}"); }
                break;
            case "labels": case "syms":
                { int n = 0; foreach (var (a, name) in dbg.Symbols.All) if (rest.Length == 0 || name.Contains(rest, StringComparison.OrdinalIgnoreCase)) { dbg.Print($"  {a:X4}  {name}"); n++; } dbg.Print(F("{0} label(s).", n)); }
                break;
            case "unlabel": dbg.Print(T(dbg.Symbols.Remove(rest.Trim()) ? "Label gewist." : "Onbekend label.")); break;
            case "loadsym": { int n = dbg.Symbols.LoadText(File.ReadAllText(rest.Trim('"'))); dbg.Print(F("{0} label(s) gelezen.", n)); } break;
            case "savesym": { File.WriteAllText(rest.Trim('"'), dbg.Symbols.ToText()); dbg.Print(T("Labels opgeslagen.")); } break;
            case "comment": { var (a, t) = Split(rest); dbg.Symbols.SetComment(Addr(a), t); } break;

            // ---- history, call stack, trace ----
            case "hist": case "history":
                {
                    int n = rest.Length > 0 ? Number(rest) : 20; n = Math.Min(n, dbg.HistoryLength);
                    for (int i = n - 1; i >= 0; i--) dbg.Print(dbg.FormatTrace(dbg.HistoryAt(i)));
                    if (n == 0) dbg.Print(T("Nog geen geschiedenis."));
                }
                break;
            case "calls": case "bt":
                if (dbg.CallStack.Count == 0) dbg.Print(T("Call-stack is leeg."));
                for (int i = dbg.CallStack.Count - 1; i >= 0; i--)
                {
                    var f = dbg.CallStack[i];
                    dbg.Print($"  {(f.IsInterrupt ? "IRQ " : "CALL")} {Name(f.Target)} {T("vanaf")} {Name(f.CallerPc)} {T("terug naar")} {Name(f.ReturnAddress)}  SP={f.Sp:X4}");
                }
                break;
            case "trace":
                if (rest.Equals("off", StringComparison.OrdinalIgnoreCase) || rest.Length == 0) { dbg.StopTrace(); dbg.Print(T("Tracebestand gesloten.")); }
                else { dbg.StartTrace(rest.Trim('"')); dbg.Print(F("Elke uitgevoerde instructie wordt naar {0} geschreven.", rest)); }
                break;

            // ---- calculator ----
            case "eval": case "p": case "print": case "calc":
                { long v = dbg.Evaluate(rest); dbg.Print($"{rest} = {v:X} = {v} = %{Convert.ToString(v & 0xFFFFFFFF, 2)}" + (v is >= 32 and < 127 ? $" = '{(char)v}'" : "")); }
                break;
            default:
                dbg.Print(F("Onbekend commando '{0}'. Typ help.", cmd));
                break;
        }
    }

    private string Name(ushort a) => dbg.Symbols.Describe(a, 16) is { } d ? $"{a:X4} <{d}>" : a.ToString("X4");

    private string[] ParseFindArgs(string rest, out List<byte> pattern)
    {
        pattern = new List<byte>();
        var parts = new List<string>(); int i = 0;
        while (i < rest.Length)
        {
            while (i < rest.Length && (char.IsWhiteSpace(rest[i]) || rest[i] == ',')) i++;
            if (i >= rest.Length) break;
            if (rest[i] is '\'' or '"') { char q = rest[i]; int j = rest.IndexOf(q, i + 1); if (j < 0) j = rest.Length; foreach (char ch in rest[(i + 1)..j]) pattern.Add((byte)ch); i = Math.Min(rest.Length, j + 1); continue; }
            int s = i; while (i < rest.Length && !char.IsWhiteSpace(rest[i]) && rest[i] != ',') i++;
            parts.Add(rest[s..i]);
        }
        var head = parts.Take(2).ToArray();
        if (head.Length < 2) { pattern.Clear(); return new[] { "0", "0" }; }
        foreach (var p in parts.Skip(2)) pattern.Add((byte)Number(p));
        return head;
    }

    private static (string File, string Tail) SplitFileArg(string rest)
    {
        rest = rest.Trim();
        if (rest.StartsWith('"')) { int j = rest.IndexOf('"', 1); if (j > 0) return (rest[1..j], rest[(j + 1)..].Trim()); }
        var (f, r) = Split(rest); return (f, r);
    }

    private void PrintRegisters()
    {
        var s = dbg.State;
        dbg.Print($"  A={s.A:X2}  B={s.B:X2}  C={s.C:X2}  D={s.D:X2}  E={s.E:X2}  H={s.H:X2}  L={s.L:X2}   BC={(s.B << 8) | s.C:X4}  DE={(s.D << 8) | s.E:X4}  HL={(s.H << 8) | s.L:X4}");
        dbg.Print($"  SP={s.Sp:X4}  PC={s.Pc:X4}  F={DaiDebugger.FlagString(s.Flags)}  IE={(s.InterruptsEnabled ? 1 : 0)}{(s.Halted ? "  HLT" : "")}   {T("cycli")}={s.Cycles}  {T("beeld")}={s.Frame}");
        dbg.Print("  " + FormatLine(dbg.Disassemble(s.Pc)));
    }

    /// <summary>"> 1234  3E 2A     MVI A,2Ah   ; commentaar" as printed by "d".</summary>
    public string FormatLine(Instruction ins)
    {
        var st = dbg.State;
        string mark = ins.Address == st.Pc ? ">" : dbg.HasBreakpointAt(ins.Address) ? "*" : " ";
        string label = dbg.Symbols.NameAt(ins.Address) is { } n ? n + ":" : "";
        string comment = dbg.Symbols.CommentAt(ins.Address) is { } c ? "   ; " + c : "";
        return $"{mark} {ins.Address:X4}  {dbg.HexBytes(ins),-8}  {(label.Length > 0 ? label.PadRight(10) : "")}{ins.Text}{comment}";
    }

    /// <summary>Runs a saved session (see <see cref="DaiDebugger.SaveSession"/>) without echoing every line.</summary>
    public void LoadSession(string text)
    {
        var symbolLines = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ');
            if (line.Length == 0) continue;
            if (line.StartsWith(';')) { symbolLines.AppendLine(line); continue; }      // '; @1234 comment' lines belong to the symbols
            var (cmd, _) = Split(line);
            if (cmd.ToLowerInvariant() is "bp" or "wp" or "watch" or "bpoff")
            { try { Run(line); } catch (Exception ex) when (ex is DebugExpressionException or FormatException) { dbg.Print(T("Sessie: ") + line + " -> " + ex.Message); } }
            else symbolLines.AppendLine(line);
        }
        dbg.Symbols.LoadSession(symbolLines.ToString());
    }
}
