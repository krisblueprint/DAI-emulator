using System.Text;

namespace DAI.Emulator.Core;

/// <summary>
/// The "SD-DOS" card by Pierre Durant: an Arduino Mega with an SD card, connected to the DCE port (the 8255 at FE00-FE03)
/// of the DAI, plus an EPROM with the SD-DOS commands at F000-F7FF (X-bus).
/// This class is the Arduino: it follows the sketch DCE_DAI_SD_BOARD_V15 pin by pin, so that the original, unchanged SD-DOS ROM runs on it.
/// The "SD card" is a folder on the host computer (files NAME.BAS, NAME.BIN and NAME.TAB).
/// Pins: port A = data DAI to Arduino, port B = data Arduino to DAI, port C bits 0-3 = ORDER (DAI to Arduino), bits 4-7 = ANSWER (Arduino to DAI).
/// The Arduino reacts instantly to a change on the port (it is much faster than the DAI); its delay() calls take emulated time.
/// </summary>
public sealed class DaiSdCard : IPioPins
{
    /// <summary>The DAI processor runs at 2 MHz: cycles per millisecond.</summary>
    public const int CyclesPerMs = 2000;

    private const int Save = 3, FinSave = 14, Load = 4, FinLoad = 14, Dir = 1, Delete = 2, Copy = 6, Rename = 7, About = 9, FinPar = 14, IndxAuto = 5;

    private readonly Dai8255 ppi;
    private IEnumerator<bool>? program;
    private bool pumping;
    private long progress;
    private long delayCycles;

    // Pins driven by the Arduino.
    private bool aOut, bOut, ansOut;
    private byte aVal, bVal, ans;           // ans = the 4 ANSWER bits (port C bits 4-7 in the DAI)

    private string fileName = "", parameter = "";
    private string? filePath;
    private int index, orderSent;
    private bool byteDone;

    public DaiSdCard(Dai8255 ppi)
    {
        this.ppi = ppi;
        ppi.Changed += Pump;
    }

    /// <summary>The folder that acts as SD card. Without a (existing) folder the card is "not recognised" (white LED) and stays silent.</summary>
    public string? Folder { get; set; }
    /// <summary>The 2 KB of the SD-DOS EPROM (F000-F7FF).</summary>
    public byte[]? Rom { get; private set; }
    public DaiLog? Log { get; set; }
    /// <summary>The last file the DAI loaded or saved (for the status line).</summary>
    public string? LastActivity { get; private set; }

    public (byte Mask, byte Value) DriveA => (aOut ? (byte)0xFF : (byte)0, aVal);
    public (byte Mask, byte Value) DriveB => (bOut ? (byte)0xFF : (byte)0, bVal);
    private int portCReads;
    /// <summary>Counts how often the DAI looks at the answer bits (reads port C); the card uses it to know when the DAI has checked for the end of a line.</summary>
    public (byte Mask, byte Value) DriveC { get { portCReads++; return (ansOut ? (byte)0xF0 : (byte)0, (byte)(ans << 4)); } }

    /// <summary>Takes the EPROM contents from a file: a 64 KB image (the code at F000, as the assembler writes it) or the 2 KB EPROM itself.</summary>
    public void LoadRom(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length < 0x800 || image.Length > 0x10000) throw new ArgumentException($"Een SD-DOS-ROM is 2 KB (of een image tot 64 KB met de code op F000); dit bestand is {image.Length} bytes.");
        // The code sits at the start of a 2 KB / 4 KB EPROM file, or at the end of an image that ends at FFFF (the 64 KB image has it at F000).
        foreach (int offset in new[] { image.Length - 0x1000, 0 })
        {
            if (offset < 0 || offset + 0x800 > image.Length) continue;
            // the ROM starts with its jump table: JMP F0xx..F7xx
            if (image[offset] != 0xC3 || image[offset + 2] < 0xF0 || image[offset + 2] > 0xF7) continue;
            var rom = new byte[0x800];
            Array.Copy(image, offset, rom, 0, 0x800);
            Rom = rom;
            return;
        }
        throw new ArgumentException($"Dit is geen SD-DOS-ROM: de ROM moet beginnen met een sprong naar F0xx-F7xx (C3 xx Fx), dit bestand begint met {BitConverter.ToString(image, 0, 4)}.");
    }

    /// <summary>The DAI resets: the card (already powered) starts again with the autostart, where it waits for the DAI.</summary>
    public void Reset()
    {
        aOut = bOut = ansOut = false; aVal = bVal = ans = 0;
        fileName = parameter = ""; filePath = null; index = 0; orderSent = 0; byteDone = false; delayCycles = 0;
        AutostartDone = false;
        program = Program();
        Pump();
    }

    /// <summary>Emulated time passes (cycles of the DAI processor): the Arduino's delay() calls.</summary>
    private bool pollOnTick;
    public void Tick(int cycles)
    {
        if (pollOnTick) { Pump(); return; }
        if (delayCycles <= 0) return;
        delayCycles -= cycles;
        if (delayCycles <= 0) { delayCycles = 0; Pump(); }
    }

    private void Pump()
    {
        if (pumping || program is null) return;
        pumping = true;
        try
        {
            long before;
            int guard = 0;
            do
            {
                before = progress;
                if (!program.MoveNext()) { program = null; break; }
            } while (progress != before && ++guard < 100000);
        }
        finally { pumping = false; }
    }

    private void Progress() => progress++;
    /// <summary>True once the card has handed the autostart instructions to the DAI (set at every reset of the card).</summary>
    public bool AutostartDone { get; private set; }
    public string DebugState() => $"order={Order():X} ans={ans:X} b={bVal:X2} cMask={ppi.DriveC.Mask:X2} cVal={ppi.DriveC.Value:X2} aOut={aOut} orderSent={orderSent}";

    // ---- the pins as the Arduino sees them -------------------------------------------------------------------------------------------------

    /// <summary>ORDER: the DAI's port C bits 0-3 (inputs with pull-up resistors on the Arduino: 1 when the DAI does not drive them).</summary>
    private int Order()
    {
        var c = ppi.DriveC;
        return (c.Value | ~c.Mask) & 0x0F;
    }
    private bool OrderBit(int bit) => (Order() & (1 << bit)) != 0;
    /// <summary>Data from the DAI (port A).</summary>
    private byte DataFromDai() { var a = ppi.DriveA; return (byte)(a.Value | ~a.Mask); }
    /// <summary>Port B bit 0 of the DAI (undriven: low), which the autostart uses.</summary>
    private bool DaiPortB0() { var b = ppi.DriveB; return (b.Value & b.Mask & 1) != 0; }

    private void SetAnswer(int value) { ans = (byte)(value & 0x0F); }
    private void AnswerBit(int bit, bool high) { if (high) ans |= (byte)(1 << bit); else ans &= (byte)~(1 << bit); }
    private void SendChar(int value) { bVal = (byte)value; Transfers++; }
    /// <summary>Counts the bytes that went to or came from the DAI (the activity LED flickers with it).</summary>
    public long Transfers { get; private set; }
    /// <summary>True while the card is busy with a command (DIR, LOAD, SAVE, ...), also in the pauses between bytes.</summary>
    public bool Busy => orderSent != 0;

    // ---- waiting ----------------------------------------------------------------------------------------------------------------------------

    private IEnumerable<bool> Until(Func<bool> condition)
    {
        while (!condition()) yield return false;
        Progress();
    }

    private IEnumerable<bool> Delay(double milliseconds)
    {
        delayCycles = (long)(milliseconds * CyclesPerMs);
        while (delayCycles > 0) yield return false;
        Progress();
    }

    // ---- the Arduino program (setup and loop of the sketch) ---------------------------------------------------------------------------------

    private IEnumerator<bool> Program()
    {
        if (Folder is null || !Directory.Exists(Folder))
        {
            Log?.Warn("SD-DOS", "Geen map voor de SD-kaart: de DAI start wel op, maar bestanden zijn niet beschikbaar. Kies een map in het menu SD-DOS.");
        }

        // setup(): the Arduino drives port A and the ANSWER lines, the DAI drives port B and ORDER. (The LEDs blink first: the card is already powered.)
        aOut = true; aVal = 0; bOut = false; ansOut = true; ans = 0;
        foreach (var _ in Until(DaiPortB0)) yield return false;      // the DAI has started its autostart routine (port B bit 0)
        AnswerBit(1, true);

        // Autostart: the instructions CALL F000 / RET go to the DAI, one byte at a time, which the DAI keeps at F800 and then executes.
        byte[] instructions = { 205, 0, 240, 201 };
        for (int i = 0; i <= 3; i++)
        {
            foreach (var _ in Until(() => OrderBit(2))) yield return false;
            aVal = instructions[i];
            AnswerBit(3, true);
            foreach (var _ in Delay(100)) yield return false;
            foreach (var _ in Until(() => !OrderBit(2))) yield return false;
            if (i == 3) AnswerBit(1, false);
            AnswerBit(3, false);
        }
        foreach (var _ in Delay(100)) yield return false;
        AnswerBit(1, true);
        aVal = 0;
        foreach (var _ in Delay(0.3)) yield return false;            // the Arduino needs some 100 us for its pinMode() calls: the DAI sees this pulse on ANSWER bit 1
        aOut = false; bOut = true;                                  // from now on the DAI drives A, the Arduino drives B
        SetAnswer(0); SendChar(0);
        Progress();

        AutostartDone = true;

        // loop()
        while (true)
        {
            index = 0;
            foreach (var _ in Delay(15)) yield return false;
            int command = Order();
            switch (command)
            {
                case Save: foreach (var _ in SaveOrLoadCommand(Save)) yield return false; break;
                case Load: foreach (var _ in SaveOrLoadCommand(Load)) yield return false; break;
                case Delete: foreach (var _ in ParameterCommand(Delete)) yield return false; break;
                case Rename: foreach (var _ in ParameterCommand(Rename)) yield return false; break;
                case Copy: foreach (var _ in ParameterCommand(Copy)) yield return false; break;
                case IndxAuto: foreach (var _ in ParameterCommand(IndxAuto)) yield return false; break;
                case About:
                    orderSent = About; SetAnswer(1);
                    foreach (var _ in AboutSdDos()) yield return false;
                    orderSent = 0; SetAnswer(0); SendChar(0);
                    break;
                case Dir:
                    orderSent = Dir; SetAnswer(1);
                    foreach (var _ in PrintDirectory()) yield return false;
                    orderSent = 0; SetAnswer(0); SendChar(0);
                    break;
            }
        }
    }

    private IEnumerable<bool> SaveOrLoadCommand(int command)
    {
        orderSent = command; SetAnswer(1);
        foreach (var _ in Until(() => Order() == 1)) yield return false;
        SetAnswer(0);
        foreach (var _ in GetName()) yield return false;
        foreach (var _ in Until(() => Order() == 0)) yield return false;
        SetAnswer(0);
        if (command == Save) { foreach (var _ in SaveFile()) yield return false; }
        else { foreach (var _ in LoadFile()) yield return false; }
        orderSent = 0; SetAnswer(0); SendChar(0);
        fileName = "";
    }

    private IEnumerable<bool> ParameterCommand(int command)
    {
        orderSent = command; SetAnswer(1);
        foreach (var _ in Until(() => Order() == 1)) yield return false;
        SetAnswer(0);
        foreach (var _ in GetParameter()) yield return false;
        foreach (var _ in Until(() => Order() == 0)) yield return false;
        SetAnswer(0);
        string p = parameter;
        switch (command)
        {
            case Delete: foreach (var _ in DeleteFile(p)) yield return false; break;
            case Rename: foreach (var _ in RenameFile(p)) yield return false; break;
            case Copy: foreach (var _ in CopyFile(p)) yield return false; break;
            default: foreach (var _ in ManageAutoIndex(p)) yield return false; break;
        }
        orderSent = 0; SetAnswer(0); SendChar(0);
        parameter = "";
    }

    // ---- receiving bytes from the DAI (Get_Name, Save, Get_Parameter: the same handshake) ----------------------------------------------------

    /// <summary>Receives bytes until the DAI sends order 14. ENVOI = ORDER bit 0, acknowledge = ANSWER bit 0.
    /// The sketch lowers the acknowledge while ENVOI is low and raises it after processing a byte while ENVOI is high.</summary>
    private IEnumerable<bool> ReceiveBytes(Action<byte> onByte)
    {
        byteDone = false;
        while (true)
        {
            bool changed = false;
            bool envoi = OrderBit(0);
            if (!envoi)
            {
                if (byteDone) { byteDone = false; changed = true; }
                if ((ans & 1) != 0) { AnswerBit(0, false); changed = true; }
            }
            else
            {
                if (!byteDone)
                {
                    // ENVOI may already be high from the order that was sent just before (the first byte): the real Arduino is slow enough for the DAI to have put the byte on port A by then
                    foreach (var _ in Delay(0.2)) yield return false;
                    onByte(DataFromDai()); Transfers++; byteDone = true; changed = true;
                }
                if ((ans & 1) == 0) { AnswerBit(0, true); changed = true; }
            }
            if (Order() == FinSave) yield break;
            if (changed) Progress(); else yield return false;
        }
    }

    private IEnumerable<bool> GetName()
    {
        var name = new StringBuilder();
        int carCounter = 0, longName = 0, fileType = 0;
        foreach (var _ in ReceiveBytes(car =>
        {
            if (carCounter > 3 && carCounter <= 3 + longName) name.Append((char)car);
            else if (carCounter == 2) longName = car;
            else if (carCounter == 0) fileType = car;
            carCounter++;
        })) yield return false;

        fileName = name.ToString();
        if (fileName == "") GetNameAuto();
        fileName += fileType switch { 48 => ".BAS", 49 => ".BIN", 50 => ".TAB", _ => ".BAD" };
        AnswerBit(1, true);                                          // NOMFINI
    }

    private IEnumerable<bool> GetParameter()
    {
        var text = new StringBuilder();
        foreach (var _ in Delay(100)) yield return false;
        foreach (var _ in ReceiveBytes(car => text.Append((char)car))) yield return false;
        parameter = text.ToString();
        AnswerBit(1, true);                                          // PARFINI
    }

    private void GetNameAuto()
    {
        string indexFile = orderSent == Save ? "INDXSAVE" : "INDXLOAD";
        var path = Find(indexFile);
        index = 0;
        if (path is not null) { try { var b = File.ReadAllBytes(path); if (b.Length > 0) index = b[0]; } catch (IOException) { } }
        fileName = "AUTO" + index;
        index++;
    }

    // ---- the SD card (a folder) -------------------------------------------------------------------------------------------------------------

    /// <summary>A name that may only point to a file in the card's folder.</summary>
    private static bool ValidName(string name) =>
        name.Length > 0 && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0;

    /// <summary>The file with this name (FAT does not look at upper or lower case), or null.</summary>
    private string? Find(string name)
    {
        if (Folder is null || !ValidName(name)) return null;
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(Folder))
                if (string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)) return path;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private string? NewPath(string name) => Folder is null || !ValidName(name) ? null : Path.Combine(Folder, name);

    private void WriteIndexFile(string name)
    {
        try { File.WriteAllBytes(Find(name) ?? NewPath(name)!, new[] { (byte)index }); } catch (Exception) { }
    }

    private IEnumerable<bool> SaveFile()
    {
        FileStream? file = null;
        try
        {
            var path = Find(fileName) ?? NewPath(fileName);
            if (path is not null) { try { file = new FileStream(path, FileMode.Create, FileAccess.Write); } catch (Exception) { file = null; } }
        }
        catch (Exception) { file = null; }
        if (file is null)
        {
            Log?.Warn("SD-DOS", $"SAVE: '{fileName}' kon niet geopend worden op de SD-kaart.");
            foreach (var _ in Delay(2000)) yield return false;       // LED_Error
            yield break;
        }
        long bytes = 0;
        try
        {
            foreach (var _ in ReceiveBytes(car => { file.WriteByte(car); bytes++; })) yield return false;
        }
        finally { file.Dispose(); }
        LastActivity = $"SD-DOS: {fileName} opgeslagen ({bytes} bytes)";
        Log?.Info("SD-DOS", LastActivity);
        if (index > 0) WriteIndexFile("INDXSAVE");
    }

    private IEnumerable<bool> LoadFile()
    {
        var path = Find(fileName);
        byte[]? data = null;
        if (path is not null && File.Exists(path)) { try { data = File.ReadAllBytes(path); } catch (Exception) { data = null; } }
        if (data is null)
        {
            Log?.Warn("SD-DOS", $"LOAD: '{fileName}' niet gevonden op de SD-kaart.");
            AnswerBit(3, true);                                      // LERROR
            AnswerBit(0, true);                                      // ENVOI
            foreach (var _ in Delay(2000)) yield return false;       // LED_Error
            yield break;
        }
        // BUSY: when the DAI has taken the previous byte (ORDER bit 0 low) the next one goes onto port B and ENVOI (ANSWER bit 0) is raised;
        // READY: when the DAI raises ORDER bit 0, ENVOI goes low again.
        int position = 0;
        bool busy = true;
        while (true)
        {
            if (busy)
            {
                if (!OrderBit(0))
                {
                    if (position < data.Length)
                    {
                        SendChar(data[position++]);
                        AnswerBit(0, true);                          // ACK
                        busy = false;
                        Progress();
                        continue;
                    }
                    SetAnswer(FinLoad);
                    foreach (var _ in Delay(50)) yield return false;
                    break;
                }
            }
            else if (OrderBit(0))
            {
                AnswerBit(0, false);
                busy = true;
                Progress();
                continue;
            }
            yield return false;
        }
        LastActivity = $"SD-DOS: {fileName} geladen ({data.Length} bytes)";
        Log?.Info("SD-DOS", LastActivity);
        if (index > 0) WriteIndexFile("INDXLOAD");
    }

    // ---- lines of text to the DAI (DIR and messages) ----------------------------------------------------------------------------------------

    private IEnumerable<bool> SendMessageLine(string line, bool final = false)
    {
        // ENVOI = ANSWER bit 0, acknowledge from the DAI = ORDER bit 0, end of line = ANSWER bit 1 (a short pulse).
        // FINLIGNE goes high together with the strobe of the last character, so the DAI always sees the end of the line right after it has read
        // that byte (the real Arduino is slow enough for the DAI to see the pulse; here it must not depend on timing).
        int length = Math.Max(line.Length, 1), i = 0;          // (an empty line still sends one 0 byte)
        bool busy = true;
        while (true)
        {
            if (busy)
            {
                if (!OrderBit(0))
                {
                    // the real Arduino is slow: the DAI has already printed the previous character and checked FINLIGNE (its first read of port C) by now
                    if (i > 0) { int reads = portCReads; pollOnTick = true; foreach (var _ in Until(() => portCReads != reads)) yield return false; pollOnTick = false; }
                    bool last = i >= length - 1;
                    if (last) { AnswerBit(1, true); if (final) AnswerBit(2, true); }      // ENVOIFIN together with the end of the very last line: the DAI checks it right after that line
                    SendChar(i < line.Length ? line[i] : 0);
                    AnswerBit(0, true);
                    i++;
                    busy = false;
                    Progress();
                    if (last) { foreach (var _ in Until(() => OrderBit(0))) yield return false; AnswerBit(0, false); Progress(); break; }
                    continue;
                }
            }
            else if (OrderBit(0))
            {
                AnswerBit(0, false);
                busy = true;
                Progress();
                continue;
            }
            yield return false;
        }
        foreach (var _ in Until(() => !OrderBit(0))) yield return false;
        foreach (var _ in Delay(10)) yield return false;
        AnswerBit(1, false);
    }

    private IEnumerable<bool> PrintDirectory()
    {
        var lines = new List<string> { " " };
        try
        {
            if (Folder is not null)
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(Folder).OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(path);
                    if (Directory.Exists(path)) lines.Add(name + "/  DIR");
                    else
                    {
                        if ((File.GetAttributes(path) & FileAttributes.Hidden) != 0 || name.StartsWith('.')) continue;
                        lines.Add(name + "  " + new FileInfo(path).Length);
                    }
                }
            }
        }
        catch (Exception) { }
        for (int i = 0; i < lines.Count; i++)
            foreach (var _ in SendMessageLine(lines[i], final: i == lines.Count - 1)) yield return false;
        AnswerBit(2, true);                                          // ENVOIFIN
        foreach (var _ in Delay(100)) yield return false;
    }

    private IEnumerable<bool> AboutSdDos()
    {
        var about = new[] { " ", "SD-DOS for DAI 1.5", "By Pierre Durant - 2019 - 2020", "(https://www.facebook.com/groups/431058947356275/)", " ",
                            "TESTMEM program By Bruno Vivien", "(//bruno.vivien.pagesperso-orange.fr/DAI/index.htm)", " " };
        for (int i = 0; i < about.Length; i++)
            foreach (var _ in SendMessageLine(about[i], final: i == about.Length - 1)) yield return false;
        AnswerBit(2, true);
        foreach (var _ in Delay(100)) yield return false;
    }

    private IEnumerable<bool> SendMessage(string message)
    {
        AnswerBit(2, true);                                          // ENVOIMESSAGE
        foreach (var _ in SendMessageLine(message)) yield return false;
        AnswerBit(2, false);
    }

    // ---- file commands ----------------------------------------------------------------------------------------------------------------------

    private IEnumerable<bool> DeleteFile(string param)
    {
        param = param.Trim();
        string message;
        if (param != "")
        {
            var path = Find(param);
            try
            {
                if (path is not null && File.Exists(path)) { File.Delete(path); message = "OK, file deleted"; }
                else message = "ERROR, no file deleted";
            }
            catch (Exception) { message = "ERROR, no file deleted"; }
        }
        else message = "ERROR, missing parameter";
        foreach (var _ in SendMessage(message)) yield return false;
    }

    private static (string, string) SplitParameter(string param)
    {
        int sep = param.IndexOf('>');
        return sep == -1 ? (param.Trim(), "") : (param[..sep].Trim(), param[(sep + 1)..].Trim());
    }

    private IEnumerable<bool> RenameFile(string param)
    {
        var (from, to) = SplitParameter(param);
        string message;
        if (from != "" && to != "")
        {
            var source = Find(from);
            if (source is not null && File.Exists(source))
            {
                if (Find(to) is null && NewPath(to) is { } target)
                {
                    try { File.Move(source, target); message = "OK, file renamed !"; }
                    catch (Exception) { message = "ERROR: rename failed"; }
                }
                else message = "ERROR: a destination file with such name already exist";
            }
            else message = "ERROR, no source file with such name";
        }
        else message = "ERROR, missing parameter(s)";
        foreach (var _ in SendMessage(message)) yield return false;
    }

    private IEnumerable<bool> CopyFile(string param)
    {
        var (from, to) = SplitParameter(param);
        string message;
        if (from != "" && to != "")
        {
            var source = Find(from);
            if (source is null || !File.Exists(source)) message = "ERROR: opening source file failed";
            else if (Find(to) is not null) message = "ERROR: a file with the same name already exist";
            else if (NewPath(to) is not { } target) message = "ERROR: opening copy file for write failed";
            else
            {
                try { File.Copy(source, target); message = "OK, file copied !"; }
                catch (Exception) { message = "ERROR: opening copy file for write failed"; }
            }
        }
        else message = "ERROR, missing parameter(s)";
        foreach (var _ in SendMessage(message)) yield return false;
    }

    private IEnumerable<bool> ManageAutoIndex(string param)
    {
        var (which, newValue) = SplitParameter(param);
        string? indexName = which == "L" ? "INDXLOAD" : which == "S" ? "INDXSAVE" : null;
        string? kind = which == "L" ? "LOAD" : which == "S" ? "SAVE" : null;
        string message;
        int current = 0;
        if (indexName is not null)
        {
            var path = Find(indexName);
            if (path is not null) { try { var b = File.ReadAllBytes(path); if (b.Length > 0) current = b[0]; } catch (IOException) { } }
            else { try { File.WriteAllBytes(NewPath(indexName)!, new byte[] { 0 }); } catch (Exception) { } }
            message = "INDEX for AUTO " + kind + ": " + current;
        }
        else message = "ERROR: parameter(s) not correct !";
        if (newValue != "")
        {
            if (indexName is not null && int.TryParse(newValue, out int value) && value >= 0 && value <= 255)
            {
                try { File.WriteAllBytes(Find(indexName) ?? NewPath(indexName)!, new[] { (byte)value }); } catch (Exception) { }
                message = "Index for AUTO " + kind + " : " + current + " => " + value;
            }
            else message = "ERROR: second Parameter NOT numerical";
        }
        foreach (var _ in SendMessage(message)) yield return false;
    }
}
