namespace DAI.Emulator.Core;

/// <summary>Floppy disk controller of the disk unit, modelled after the WD1771 (FM only): register 0 = command/status,
/// 1 = track, 2 = sector, 3 = data. Works on the raw FM bit cells of a <see cref="DaiHfeImage"/> and is driven by the
/// unit's cycle counter. One FM byte is 32 image bits (64 us); the disk turns at 300 rpm.</summary>
public sealed class Wd1771
{
    private bool mfm;
    private int BitsPerByte => mfm ? 16 : 32;
    /// <summary>Density select (DDEN pin): true = MFM, false = FM, null = detect from the track.</summary>
    public bool? Dden { get; set; }
    private static readonly ushort MfmCrcInit = 0xCDB4;      // CRC after A1 A1 A1
    private ushort CrcInit => mfm ? MfmCrcInit : (ushort)0xFFFF;
    private readonly DaiDiskBoard board;
    public Wd1771(DaiDiskBoard board) => this.board = board;

    private byte trackReg, sectorReg, dataReg, cmd;
    private bool busy, drq, intrq, typeI = true, crcErr, seekErr, rnf, lost, recType, headLoaded;
    private int side;
    private long next = long.MaxValue;
    private enum Ph { None, Step, VerifyId, SearchId, ReadByte, WriteByte, AddrByte, TrackByte, WTrackByte }
    private Ph ph;
    private bool stepDirIn;
    private int restoreSteps;
    private long searchLimit, cursor, markBit;
    private int idLen, count;
    private byte[] buf = new byte[1024];
    private ushort crc;
    private bool deleted, shortId;
    private byte lastWritten;

    public bool Intrq => intrq;
    public bool Drq => drq;
    public bool Busy => busy;
    public long NextEventTime => next;
    public void Reset() { trackReg = sectorReg = dataReg = cmd = 0; busy = drq = intrq = crcErr = seekErr = rnf = lost = recType = headLoaded = false; typeI = true; ph = Ph.None; next = long.MaxValue; }

    // ---- geometry ----------------------------------------------------------------------------------------------------

    private DaiDiskDrive? Drv => board.Selected;
    private DaiHfeImage? Img => Drv?.Image;
    private int Trk => Math.Min(Drv!.Track, Img!.Tracks - 1);
    private int N => Img is null ? 0 : Img.BitCount(Trk, side);
    private static long Rev => DaiDiskBoard.RevCycles;
    private long BitAt(long t) => N == 0 ? 0 : (long)((double)t * N / Rev);
    private long TimeOf(long bit) => N == 0 ? 0 : (long)Math.Ceiling((double)bit * Rev / N);
    private static long Ms(double ms) => (long)(ms * DaiDiskBoard.ClockHz / 1000);

    private bool GetBit(long b) => Img!.GetBit(Trk, side, (int)(b % N));
    private byte DecodeByte(long b)
    {
        int v = 0;
        if (mfm) { for (int i = 0; i < 8; i++) v = (v << 1) | (GetBit(b + i * 2 + 1) ? 1 : 0); return (byte)v; }
        for (int i = 0; i < 8; i++) v = (v << 1) | (GetBit(b + i * 4 + 2) ? 1 : 0);
        return (byte)v;
    }
    private void SetCell(long p, bool v) => Img!.SetBit(Trk, side, (int)(p % N), v);
    /// <summary>MFM byte: clock bits follow from the neighbouring data bits (no clock between two 0 bits... a clock when both are 0).</summary>
    private void EncodeMfm(long b, byte data)
    {
        bool prev = GetBit(b - 1 + N);
        for (int i = 0; i < 8; i++)
        {
            bool d = ((data >> (7 - i)) & 1) != 0;
            SetCell(b + i * 2, !prev && !d);
            SetCell(b + i * 2 + 1, d);
            prev = d;
        }
    }
    private void EncodeMfmRaw(long b, ushort cells)
    {
        for (int i = 0; i < 16; i++) SetCell(b + i, ((cells >> (15 - i)) & 1) != 0);
    }
    private bool IsSyncAt(long p)
    {
        const ushort S = 0x4489;
        for (int i = 0; i < 16; i++) if (GetBit(p + i) != (((S >> (15 - i)) & 1) != 0)) return false;
        return true;
    }
    /// <summary>The track holds MFM when a run of three A1 sync marks exists.</summary>
    private bool AutoMfm()
    {
        if (N == 0) return false;
        for (long p = 0; p + 48 < N; p++)
            if (GetBit(p) == false && GetBit(p + 1) && IsSyncAt(p) && IsSyncAt(p + 16) && IsSyncAt(p + 32)) return true;
        return false;
    }
    private void SelectDensity() { mfm = Dden ?? AutoMfm(); }
    private void EncodeByte(long b, byte data, byte clock)
    {
        if (mfm) { EncodeMfm(b, data); return; }
        for (int i = 0; i < 8; i++)
        {
            long p = b + i * 4;
            Img!.SetBit(Trk, side, (int)(p % N), ((clock >> (7 - i)) & 1) != 0);
            Img.SetBit(Trk, side, (int)((p + 1) % N), false);
            Img.SetBit(Trk, side, (int)((p + 2) % N), ((data >> (7 - i)) & 1) != 0);
            Img.SetBit(Trk, side, (int)((p + 3) % N), false);
        }
    }
    private bool MatchMark(long b, byte data)
    {
        if (mfm) return IsSyncAt(b - 48) && IsSyncAt(b - 32) && IsSyncAt(b - 16) && DecodeByte(b) == data;
        for (int i = 0; i < 8; i++)
        {
            long p = b + i * 4;
            if (GetBit(p) != (((0xC7 >> (7 - i)) & 1) != 0)) return false;
            if (GetBit(p + 1)) return false;
            if (GetBit(p + 2) != (((data >> (7 - i)) & 1) != 0)) return false;
            if (GetBit(p + 3)) return false;
        }
        return true;
    }
    /// <summary>First address mark starting in [from, limit); returns its first bit (absolute) or -1.</summary>
    private long FindMark(long from, long limit, bool id, out byte mark)
    {
        mark = 0;
        if (N == 0) return -1;
        if (mfm)
        {
            for (long p = from; p + 64 < limit + 64 && p < limit; p++)
            {
                if (GetBit(p) || !GetBit(p + 1) || !IsSyncAt(p) || !IsSyncAt(p + 16) || !IsSyncAt(p + 32)) continue;
                byte m = DecodeByte(p + 48);
                if (id ? m == 0xFE : (m >= 0xF8 && m <= 0xFB)) { mark = m; return p + 48; }
            }
            return -1;
        }
        for (long p = from; p < limit; p++)
        {
            if (!GetBit(p)) continue;
            if (id) { if (MatchMark(p, 0xFE)) { mark = 0xFE; return p; } }
            else foreach (byte m in new byte[] { 0xFB, 0xF8, 0xF9, 0xFA })
                    if (MatchMark(p, m)) { mark = m; return p; }
        }
        return -1;
    }
    private bool IndexPulse() => N != 0 && BitAt(board.Now) % N < N / 50;

    public static ushort Crc(ushort crc, byte value)
    {
        crc ^= (ushort)(value << 8);
        for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        return crc;
    }

    // ---- registers -----------------------------------------------------------------------------------------------------

    public byte Read(int reg)
    {
        Advance(board.Now);
        switch (reg & 3)
        {
            case 0: intrq = false; return Status();
            case 1: return trackReg;
            case 2: return sectorReg;
            default: drq = false; return dataReg;
        }
    }

    public void Write(int reg, byte v)
    {
        Advance(board.Now);
        switch (reg & 3)
        {
            case 0: Command(v); break;
            case 1: trackReg = v; break;
            case 2: sectorReg = v; break;
            default: dataReg = v; drq = false; break;
        }
    }

    private byte Status()
    {
        byte s = 0;
        if (busy) s |= 1;
        if (typeI)
        {
            if (IndexPulse()) s |= 2;
            if (Drv?.Track0 == true) s |= 4;
            if (crcErr) s |= 8;
            if (seekErr) s |= 0x10;
            if (headLoaded) s |= 0x20;
        }
        else
        {
            if (drq) s |= 2;
            if (lost) s |= 4;
            if (crcErr) s |= 8;
            if (rnf) s |= 0x10;
            if (recType) s |= 0x20;
        }
        if (!(Drv?.Ready ?? false)) s |= 0x80;
        return s;
    }

    private int diskNo => board.Drives[0] == Drv ? 0 : board.Drives[1] == Drv ? 1 : board.Drives[2] == Drv ? 2 : 3;

    /// <summary>Writes the outcome of a command to the user log: errors as errors, normal transfers as detail.</summary>
    /// <summary>Number of finished read/write/format commands (drives the sector tick sound).</summary>
    public long Transfers { get; private set; }

    private void LogFinish()
    {
        var log = board.Log;
        if (log is null) return;
        if (Drv is null || Img is null || !Drv.Ready) {
            if (diskNo == 0) log.Error("Disk 0", $"Commando {cmd:X2}: geen diskette in drive 0.");
            else log.Detail($"Disk {diskNo}", $"Commando {cmd:X2}: geen diskette (de firmware controleert ook lege drives).");
            return;
        }
        string src = $"Disk {diskNo}";
        string where = $"spoor {Trk}, kant {side}, sector {sectorReg}";
        string name = (cmd & 0xF0) switch
        {
            0x00 => "Restore (naar spoor 0)", 0x10 => $"Seek naar spoor {dataReg}", 0x20 or 0x30 => "Stap", 0x40 or 0x50 => "Stap in", 0x60 or 0x70 => "Stap uit",
            0x80 or 0x90 => $"Sector lezen ({where})", 0xA0 or 0xB0 => $"Sector schrijven ({where})",
            0xC0 => "Sector-ID lezen", 0xE0 => $"Spoor lezen (spoor {Trk}, kant {side})", 0xF0 => $"Spoor formatteren (spoor {Trk}, kant {side})", _ => $"Commando {cmd:X2}"
        };
        if (cmd < 0x80)
        {
            if (seekErr) log.Error(src, name + ": mislukt (spoor niet gevonden of verificatie fout).");
            else log.Detail(src, name);
            return;
        }
        if (rnf) log.Error(src, name + ": sector niet gevonden (RNF).");
        else if (crcErr) log.Error(src, name + ": CRC-fout (beschadigde data).");
        else if (lost) log.Error(src, name + ": data verloren (de unit was te traag).");
        else if (cmd >= 0xA0 && (cmd & 0xF0) != 0xC0) log.Info(src, name);
        else log.Detail(src, name);
    }

    private void Finish()
    {
        if (cmd >= 0x80) Transfers++;
        LogFinish();
        busy = false; drq = false; intrq = true; ph = Ph.None; next = long.MaxValue;
    }

    // ---- commands ------------------------------------------------------------------------------------------------------

    private void Command(byte c)
    {
        if ((c & 0xF0) == 0xD0)
        {                                                          // force interrupt
            if (!busy) typeI = true;                                  // an interrupted type II/III command keeps its status format
            busy = false; drq = false; ph = Ph.None; next = long.MaxValue;
            if ((c & 8) != 0) intrq = true; else intrq = false;
            return;
        }
        if (busy) return;
        cmd = c; busy = true; intrq = false; drq = false;
        crcErr = seekErr = rnf = lost = recType = false;
        long now = board.Now;
        if (c < 0x80)
        {
            typeI = true; headLoaded = (c & 8) != 0; restoreSteps = 0;
            switch (c >> 4)
            {
                case 0: trackReg = 0xFF; dataReg = 0; break;
                case 4: case 5: stepDirIn = true; break;
                case 6: case 7: stepDirIn = false; break;
            }
            ph = Ph.Step; next = now + 6;
            return;
        }
        typeI = false;
        if (!(Drv?.Ready ?? false)) { busy = false; intrq = true; return; }
        side = (c & 2) != 0 ? 1 : 0; SelectDensity();
        long start = now + ((c & 4) != 0 ? Ms(30) : 6);
        cursor = 0; searchLimit = 0;
        switch (c & 0xF0)
        {
            case 0x80: case 0x90: case 0xA0: case 0xB0:
                BeginIdSearch(start, 5);
                break;
            case 0xC0:
                BeginIdSearch(start, 5);
                break;
            case 0xE0:                                             // read track: from the next index
                {
                    if (N == 0) { rnf = true; Finish(); return; }
                    long b = BitAt(start) / N * N + N;
                    count = 0; cursor = b; ph = Ph.TrackByte; next = TimeOf(b + BitsPerByte);
                }
                break;
            case 0xF0:                                             // write track
                {
                    if (N == 0) { rnf = true; Finish(); return; }
                    drq = true; count = 0;
                    cursor = BitAt(start) / N * N + N;
                    ph = Ph.WTrackByte; next = TimeOf(cursor);
                    crc = 0xFFFF;
                }
                break;
        }
    }

    private void BeginIdSearch(long startTime, int revolutions)
    {
        if (N == 0) { rnf = true; Finish(); return; }
        cursor = BitAt(startTime);
        searchLimit = cursor + (long)revolutions * N;
        ph = Ph.SearchId;
        ScheduleNextId();
    }

    /// <summary>Looks for the next ID mark and schedules the event at the end of its 6 field bytes.</summary>
    private void ScheduleNextId()
    {
        long p = FindMark(cursor, searchLimit, true, out _);
        if (p < 0) { SearchFailed(); return; }
        markBit = p;
        // the single-density DAI disks have a short ID field (FE, track, sector, CRC); IBM style disks have six bytes
        byte b1 = DecodeByte(p + BitsPerByte), b2 = DecodeByte(p + 2 * BitsPerByte);
        ushort c3 = Crc(Crc(Crc(0xFFFF, 0xFE), b1), b2);
        shortId = !mfm && c3 == (ushort)((DecodeByte(p + 3 * BitsPerByte) << 8) | DecodeByte(p + 4 * BitsPerByte));
        next = TimeOf(p + (shortId ? 5 : 7) * BitsPerByte);
        if (ph != Ph.VerifyId) ph = Ph.SearchId;
    }

    private void SearchFailed()
    {
        if (typeI) seekErr = true; else rnf = true;
        Finish();
    }

    // ---- time ----------------------------------------------------------------------------------------------------------

    public void Advance(long now)
    {
        int guard = 0;
        while (now >= next && guard++ < 1_000_000)
        {
            long t = next;
            switch (ph)
            {
                case Ph.Step: DoStep(t); break;
                case Ph.VerifyId: case Ph.SearchId: OnIdField(t); break;
                case Ph.ReadByte: OnReadByte(t); break;
                case Ph.WriteByte: OnWriteByte(t); break;
                case Ph.AddrByte: OnAddrByte(t); break;
                case Ph.TrackByte: OnTrackByte(t); break;
                case Ph.WTrackByte: OnWTrackByte(t); break;
                default: next = long.MaxValue; break;
            }
        }
    }

    private void DoStep(long t)
    {
        int family = cmd >> 4;
        var d = Drv;
        bool verify = (cmd & 4) != 0;
        long rate = Ms(new[] { 6, 12, 20, 30 }[cmd & 3]);
        bool done = false;
        switch (family)
        {
            case 0:
                if (d?.Track0 == true) { trackReg = 0; done = true; }
                else if (restoreSteps++ >= 255) { seekErr = true; Finish(); return; }
                else { stepDirIn = false; d?.Step(false); next = t + rate; }
                break;
            case 1:
                if (trackReg == dataReg) done = true;
                else { bool inward = dataReg > trackReg; stepDirIn = inward; d?.Step(inward); trackReg = (byte)(trackReg + (inward ? 1 : -1)); next = t + rate; }
                break;
            default:
                d?.Step(stepDirIn);
                if ((cmd & 0x10) != 0) trackReg = (byte)(trackReg + (stepDirIn ? 1 : -1));
                done = true;
                break;
        }
        if (!done) return;
        if (verify && (Drv?.Ready ?? false) && N != 0)
        {
            SelectDensity(); ph = Ph.VerifyId; cursor = BitAt(t + Ms(15)); searchLimit = cursor + 5L * N;
            ScheduleNextId();
            return;
        }
        Finish();
    }

    /// <summary>Sector length from the ID's length code. L (command bit 3) = 1: 128/256/512/1024; L = 0: 256/512/1024/128.</summary>
    private int SectorBytes(byte code)
    {
        int n = code & 3;
        if ((cmd & 8) != 0) return 128 << n;
        return n == 3 ? 128 : 256 << n;
    }

    private void OnIdField(long t)
    {
        byte tr, sd, sec, len; bool crcOk; int fieldBytes;
        if (shortId)
        {
            tr = DecodeByte(markBit + BitsPerByte); sd = 0; sec = DecodeByte(markBit + 2 * BitsPerByte); len = 0; crcOk = true; fieldBytes = 5;
        }
        else
        {
            tr = DecodeByte(markBit + BitsPerByte); sd = DecodeByte(markBit + 2 * BitsPerByte);
            sec = DecodeByte(markBit + 3 * BitsPerByte); len = DecodeByte(markBit + 4 * BitsPerByte);
            byte c1 = DecodeByte(markBit + 5 * BitsPerByte), c2 = DecodeByte(markBit + 6 * BitsPerByte);
            ushort calc = CrcInit;
            foreach (var bb in new[] { (byte)0xFE, tr, sd, sec, len }) calc = Crc(calc, bb);
            crcOk = calc == (ushort)((c1 << 8) | c2); fieldBytes = 7;
            buf[4] = c1; buf[5] = c2;
        }
        buf[0] = tr; buf[1] = sd; buf[2] = sec; buf[3] = len;
        cursor = markBit + BitsPerByte;
        if (ph == Ph.VerifyId)
        {
            if (tr == trackReg) { if (!crcOk) crcErr = true; Finish(); return; }
            ScheduleNextId(); return;
        }
        int op = cmd & 0xF0;
        if (op == 0xC0)
        {                                                          // read address: the six field bytes are handed over
            sectorReg = tr; if (!crcOk) crcErr = true;
            count = 0; ph = Ph.AddrByte; next = TimeOf(markBit + BitsPerByte * 2);
            return;
        }
        if (tr != trackReg || sec != sectorReg || !crcOk) { ScheduleNextId(); return; }
        // matching ID: find the data mark
        idLen = shortId ? 128 : SectorBytes(len);
        long endId = markBit + fieldBytes * BitsPerByte;
        long dm = FindMark(endId, endId + (mfm ? 60 : 30) * BitsPerByte, false, out byte mk);
        if (dm < 0) { rnf = true; Finish(); return; }
        markBit = dm; deleted = mk != 0xFB; count = 0;
        crc = Crc(CrcInit, mk);
        if (op >= 0xA0)
        {
            drq = true; ph = Ph.WriteByte; next = TimeOf(dm + BitsPerByte);
            EncodeByte(dm, (byte)((cmd & 1) != 0 ? 0xF8 : 0xFB), 0xC7);
            crc = Crc(CrcInit, (byte)((cmd & 1) != 0 ? 0xF8 : 0xFB));
        }
        else
        {
            recType = deleted;
            ph = Ph.ReadByte; next = TimeOf(dm + 2 * BitsPerByte);
        }
    }

    private void OnReadByte(long t)
    {
        long b = markBit + BitsPerByte * (1 + count);
        byte v = DecodeByte(b);
        if (count < idLen)
        {
            if (drq) lost = true;
            dataReg = v; drq = true; crc = Crc(crc, v);
            count++; next = TimeOf(markBit + BitsPerByte * (2 + count));
            return;
        }
        // CRC bytes
        if (count == idLen) { crc = Crc(crc, v); count++; next = TimeOf(markBit + BitsPerByte * (2 + count)); return; }
        crc = Crc(crc, v);
        if (crc != 0) crcErr = true;
        if ((cmd & 0x10) != 0 && !lost && !crcErr)
        {
            sectorReg++; BeginIdSearchAt(t);
            return;
        }
        Finish();
    }

    private void BeginIdSearchAt(long t)
    {
        cursor = BitAt(t); searchLimit = cursor + 5L * N; ph = Ph.SearchId; ScheduleNextId();
    }

    private void OnWriteByte(long t)
    {
        long b = markBit + BitsPerByte * (1 + count);
        if (count < idLen)
        {
            if (drq) { lost = true; Finish(); return; }
            EncodeByte(b, dataReg, 0xFF); crc = Crc(crc, dataReg);
            count++; drq = count < idLen; next = TimeOf(markBit + BitsPerByte * (1 + count));
            return;
        }
        if (count == idLen) { EncodeByte(b, (byte)(crc >> 8), 0xFF); count++; next = TimeOf(markBit + BitsPerByte * (1 + count)); return; }
        EncodeByte(b, (byte)crc, 0xFF);
        EncodeByte(b + BitsPerByte, 0xFF, 0xFF);
        if ((cmd & 0x10) != 0) { sectorReg++; BeginIdSearchAt(t); return; }
        Finish();
    }

    private void OnAddrByte(long t)
    {
        if (drq) lost = true;
        dataReg = buf[count]; drq = true; count++;
        if (count >= 6) { Finish(); drq = true; busy = false; return; }
        next = TimeOf(markBit + BitsPerByte * (2 + count));
    }

    private void OnTrackByte(long t)
    {
        byte v = DecodeByte(cursor + BitsPerByte * count);
        if (drq) lost = true;
        dataReg = v; drq = true; count++;
        if ((count + 1) * BitsPerByte > N) { Finish(); drq = true; return; }
        next = TimeOf(cursor + BitsPerByte * (count + 1));
    }

    private void OnWTrackByte(long t)
    {
        if (drq) { lost = true; Finish(); return; }
        byte v = dataReg;
        long b = cursor + BitsPerByte * count;
        switch (v)
        {
            case 0xF7:
                EncodeByte(b, (byte)(crc >> 8), 0xFF);
                count++; b += BitsPerByte;
                EncodeByte(b, (byte)crc, 0xFF);
                break;
            case 0xF5 when mfm:                                    // A1 with a missing clock; the CRC starts over before the first one
                EncodeMfmRaw(b, 0x4489);
                if (lastWritten != 0xF5) crc = 0xFFFF;
                crc = Crc(crc, 0xA1); break;
            case 0xF6 when mfm:                                    // C2 with a missing clock
                EncodeMfmRaw(b, 0x5224); break;
            case 0xF8: case 0xF9: case 0xFA: case 0xFB: case 0xFE:
                if (mfm) { EncodeByte(b, v, 0xFF); crc = Crc(crc, v); }
                else { EncodeByte(b, v, 0xC7); crc = Crc(0xFFFF, v); }
                break;
            case 0xFC when !mfm:
                EncodeByte(b, v, 0xD7); break;
            default:
                EncodeByte(b, v, 0xFF); crc = Crc(crc, v); break;
        }
        lastWritten = v;
        count++;
        if ((count + 1) * BitsPerByte > N) { Finish(); return; }
        drq = true; next = TimeOf(cursor + BitsPerByte * count);
    }
}
