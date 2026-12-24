namespace DAI.Emulator.Core;

/// <summary>The optional AM9511 arithmetic processing unit (maths processor) of the DAI.
/// The firmware finds it at FB00 (data port) and FB02 (command write / status read); FB01 and FB03 mirror them.
/// Without the chip the bus floats high (FF): bit 7 (busy) is set, so BASIC keeps using its software arithmetic.
/// The chip is modelled at command level: a command is carried out at once with 64-bit floating point and the
/// result is delivered after the datasheet execution time (busy flag). Rounding follows the nearest value; the
/// chip's own digit-by-digit algorithms are not reproduced.</summary>
public sealed class DaiAm9511 : IMemoryMappedDevice
{
    public const ushort Start = 0xFB00, End = 0xFB03;

    // status bits
    public const byte Busy = 0x80, Sign = 0x40, Zero = 0x20, ErrDivZero = 0x10, ErrNegative = 0x08, ErrTooLarge = 0x18,
        Underflow = 0x04, Overflow = 0x02, Carry = 0x01;

    /// <summary>Switch for the expansion: without it the chip is simply not there.</summary>
    public bool Enabled { get; set; }
    private readonly byte[] st = new byte[16];            // the 16-byte data stack, top at index 0
    private byte flags;
    private long busyCycles;
    public long Commands { get; private set; }

    public void Reset() { Array.Clear(st); flags = 0; busyCycles = 0; }

    public byte Status => (byte)(flags | (busyCycles > 0 ? Busy : 0));

    public void Tick(int cycles) { if (busyCycles > 0) busyCycles = Math.Max(0, busyCycles - cycles); }

    public byte Read(ushort address)
    {
        if (!Enabled) return 0xFF;
        return (address & 2) != 0 ? Status : PopByte();
    }

    public void Write(ushort address, byte value)
    {
        if (!Enabled) return;
        if ((address & 2) == 0) { PushByte(value); return; }
        if (busyCycles > 0) return;                         // commands are not accepted while busy
        Execute((byte)(value & 0x7F));
    }

    // ---- stack ---------------------------------------------------------------------------------------------------

    private void PushByte(byte b) { Array.Copy(st, 0, st, 1, 15); st[0] = b; }
    private byte PopByte() { byte b = st[0]; Array.Copy(st, 1, st, 0, 15); st[15] = b; return b; }

    private uint Pop32() { uint v = 0; for (int i = 0; i < 4; i++) v = v << 8 | PopByte(); return v; }
    private ushort Pop16() { return (ushort)(PopByte() << 8 | PopByte()); }
    private void Push32(uint v) { for (int i = 0; i < 4; i++) { PushByte((byte)v); v >>= 8; } }
    private void Push16(ushort v) { PushByte((byte)v); PushByte((byte)(v >> 8)); }
    private uint Peek32(int slot) { int o = slot * 4; return (uint)(st[o] << 24 | st[o + 1] << 16 | st[o + 2] << 8 | st[o + 3]); }
    private ushort Peek16(int slot) { int o = slot * 2; return (ushort)(st[o] << 8 | st[o + 1]); }

    // ---- number formats ------------------------------------------------------------------------------------------

    /// <summary>The AM9511 floating point format: bit 31 sign, bits 30-24 exponent (two's complement, -64..63),
    /// bits 23-0 mantissa with the binary point left of bit 23 (so 0.5 &lt;= m &lt; 1); zero is all zeros.</summary>
    public static double FloatToDouble(uint f)
    {
        uint mant = f & 0xFFFFFF;
        if ((mant & 0x800000) == 0) return 0;
        int exp = (int)(f >> 24 & 0x7F); if (exp >= 64) exp -= 128;
        double v = Math.ScaleB((double)mant, exp - 24);
        return (f & 0x80000000) != 0 ? -v : v;
    }

    public static uint DoubleToFloat(double d, out byte error)
    {
        error = 0;
        if (d == 0 || double.IsNaN(d)) return 0;
        uint sign = d < 0 ? 0x80000000u : 0;
        double a = Math.Abs(d);
        if (double.IsInfinity(a)) { error = Overflow; return sign | 63u << 24 | 0xFFFFFF; }
        int e = Math.ILogB(a) + 1;                           // a = m * 2^e with 0.5 <= m < 1
        long mant = (long)Math.Round(Math.ScaleB(a, 24 - e), MidpointRounding.ToEven);
        if (mant >= 1L << 24) { mant >>= 1; e++; }
        if (e > 63) { error = Overflow; return sign | 63u << 24 | 0xFFFFFF; }
        if (e < -64) { error = Underflow; return 0; }
        return sign | (uint)(e & 0x7F) << 24 | (uint)mant;
    }

    // ---- commands ------------------------------------------------------------------------------------------------

    private void Execute(byte cmd)
    {
        Commands++;
        int f = 0; int cycles = 16;
        switch (cmd)
        {
            case 0x00: cycles = 4; break;                                         // NOP
            // 16-bit fixed point (B op A, A = top of stack)
            case 0x6C: case 0x6D: case 0x6E: case 0x76: case 0x6F:
            {
                int a = (short)Pop16(), b = (short)Pop16(); long r; cycles = cmd switch { 0x6C => 17, 0x6D => 31, _ => 89 };
                if (cmd == 0x6F && a == 0) { Push16((ushort)b); Push16((ushort)a); f = ErrDivZero; break; }
                r = cmd switch { 0x6C => b + a, 0x6D => b - a, 0x6E => (long)b * a, 0x76 => (long)(ushort)b * (ushort)a >> 16, _ => b / a };
                if (cmd == 0x76) r = (short)(r & 0xFFFF);
                if (r > short.MaxValue || r < short.MinValue) f |= Overflow | (cmd == 0x6C || cmd == 0x6D ? Carry : 0);
                ushort res = (ushort)(cmd == 0x76 ? r : (short)(r & 0xFFFF)); Push16(res);
                f |= (byte)((res & 0x8000) != 0 ? Sign : 0) | (byte)(res == 0 ? Zero : 0);
                break;
            }
            // 32-bit fixed point
            case 0x2C: case 0x2D: case 0x2E: case 0x36: case 0x2F:
            {
                long a = (int)Pop32(), b = (int)Pop32(); cycles = cmd switch { 0x2C => 21, 0x2D => 39, 0x2E => 202, 0x36 => 200, _ => 203 };
                if (cmd == 0x2F && a == 0) { Push32((uint)b); Push32((uint)a); f = ErrDivZero; break; }
                System.Numerics.BigInteger r = cmd switch { 0x2C => b + a, 0x2D => b - a, 0x2E => b * a, 0x36 => ((System.Numerics.BigInteger)(uint)b * (uint)a) >> 32, _ => b / a };
                if (cmd != 0x36 && (r > int.MaxValue || r < int.MinValue)) f |= Overflow | (cmd == 0x2C || cmd == 0x2D ? Carry : 0);
                uint res = (uint)(ulong)(r & 0xFFFFFFFF); Push32(res);
                f |= (byte)((res & 0x80000000) != 0 ? Sign : 0) | (byte)(res == 0 ? Zero : 0);
                break;
            }
            // floating point arithmetic
            case 0x10: case 0x11: case 0x12: case 0x13:
            {
                double a = FloatToDouble(Pop32()), b = FloatToDouble(Pop32());
                cycles = cmd switch { 0x10 => 211, 0x11 => 220, 0x12 => 157, _ => 169 };
                if (cmd == 0x13 && a == 0) { Push32(DoubleToFloat(b, out _)); Push32(DoubleToFloat(a, out _)); f = ErrDivZero; break; }
                double r = cmd switch { 0x10 => b + a, 0x11 => b - a, 0x12 => b * a, _ => b / a };
                f = PushFloat(r);
                break;
            }
            // functions
            case 0x01: case 0x02: case 0x03: case 0x04: case 0x05: case 0x06: case 0x07: case 0x08: case 0x09: case 0x0A:
            {
                uint raw = Peek32(0); double a = FloatToDouble(raw);
                cycles = cmd switch { 0x01 => 826, 0x02 => 4300, 0x03 => 4360, 0x04 => 5390, 0x05 => 7084, 0x06 => 7294, 0x07 => 5764, 0x08 => 5800, 0x09 => 5600, _ => 4336 };
                if ((cmd == 0x01 || cmd == 0x08 || cmd == 0x09) && (cmd == 0x01 ? a < 0 : a <= 0)) { f = ErrNegative; break; }
                if ((cmd == 0x05 || cmd == 0x06) && Math.Abs(a) > 1) { f = ErrTooLarge; break; }
                double r = cmd switch { 0x01 => Math.Sqrt(a), 0x02 => Math.Sin(a), 0x03 => Math.Cos(a), 0x04 => Math.Tan(a), 0x05 => Math.Asin(a),
                    0x06 => Math.Acos(a), 0x07 => Math.Atan(a), 0x08 => Math.Log10(a), 0x09 => Math.Log(a), _ => Math.Exp(a) };
                Pop32(); f = PushFloat(r);
                break;
            }
            case 0x0B:                                                              // PWR: B ** A
            {
                double a = FloatToDouble(Peek32(0)), b = FloatToDouble(Peek32(1)); cycles = 10160;
                if (b <= 0) { f = ErrNegative; break; }
                Pop32(); Pop32(); f = PushFloat(Math.Pow(b, a));
                break;
            }
            // conversions
            case 0x1F: case 0x1E:                                                    // FIXS / FIXD
            {
                double a = Math.Truncate(FloatToDouble(Pop32()));
                if (cmd == 0x1F)
                {
                    cycles = 152; if (a > short.MaxValue || a < short.MinValue) { f = Overflow; a = a > 0 ? short.MaxValue : short.MinValue; }
                    ushort v = (ushort)(short)a; Push16(v); f |= (byte)((v & 0x8000) != 0 ? Sign : 0) | (byte)(v == 0 ? Zero : 0);
                }
                else
                {
                    cycles = 213; if (a > int.MaxValue || a < int.MinValue) { f = Overflow; a = a > 0 ? int.MaxValue : int.MinValue; }
                    uint v = (uint)(int)a; Push32(v); f |= (byte)((v & 0x80000000) != 0 ? Sign : 0) | (byte)(v == 0 ? Zero : 0);
                }
                break;
            }
            case 0x1D: cycles = 109; f = PushFloat((short)Pop16()); break;           // FLTS
            case 0x1C: cycles = 199; f = PushFloat((int)Pop32()); break;             // FLTD
            // sign change, copy, pop, exchange
            case 0x74: { cycles = 23; ushort v = Pop16(); if (v != 0) v = (ushort)-(short)v; Push16(v); f = FlagsOf16(v); break; }
            case 0x34: { cycles = 27; uint v = Pop32(); if (v != 0) v = (uint)-(int)v; Push32(v); f = FlagsOf32(v); break; }
            case 0x15: { cycles = 18; uint v = Pop32(); if ((v & 0x800000) != 0) v ^= 0x80000000; Push32(v); f = FlagsOfFloat(v); break; }
            case 0x77: { cycles = 16; ushort v = Peek16(0); Push16(v); f = FlagsOf16(v); break; }
            case 0x37: { cycles = 20; uint v = Peek32(0); Push32(v); f = FlagsOf32(v); break; }
            case 0x17: { cycles = 20; uint v = Peek32(0); Push32(v); f = FlagsOfFloat(v); break; }
            case 0x78: { cycles = 10; Pop16(); f = FlagsOf16(Peek16(0)); break; }
            case 0x38: { cycles = 12; Pop32(); f = FlagsOf32(Peek32(0)); break; }
            case 0x18: { cycles = 12; Pop32(); f = FlagsOfFloat(Peek32(0)); break; }
            case 0x79: { cycles = 18; ushort a = Pop16(), b = Pop16(); Push16(a); Push16(b); f = FlagsOf16(Peek16(0)); break; }
            case 0x39: { cycles = 26; uint a = Pop32(), b = Pop32(); Push32(a); Push32(b); f = FlagsOf32(Peek32(0)); break; }
            case 0x19: { cycles = 26; uint a = Pop32(), b = Pop32(); Push32(a); Push32(b); f = FlagsOfFloat(Peek32(0)); break; }
            case 0x1A: { cycles = 16; f = PushFloat(Math.PI); break; }              // PUPI
            default: cycles = 4; break;                                              // unknown command: ignored
        }
        flags = (byte)f; busyCycles = cycles;
    }

    private int PushFloat(double r)
    {
        uint v = DoubleToFloat(r, out byte err); Push32(v);
        return err | FlagsOfFloat(v);
    }
    private static byte FlagsOf16(ushort v) => (byte)(((v & 0x8000) != 0 ? Sign : 0) | (v == 0 ? Zero : 0));
    private static byte FlagsOf32(uint v) => (byte)(((v & 0x80000000) != 0 ? Sign : 0) | (v == 0 ? Zero : 0));
    private static byte FlagsOfFloat(uint v) => (byte)(((v & 0x80000000) != 0 ? Sign : 0) | ((v & 0x800000) == 0 ? Zero : 0));
}
