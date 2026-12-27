using System.Runtime.InteropServices;
using Avalonia.Input;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

/// <summary>One game controller state, axes -1..1 (stick up and left are negative), four face buttons.</summary>
internal struct PadState
{
    public string Name;
    public double LX, LY, RX, RY;
    public bool A, B, X, Y;
}

/// <summary>Reads game controllers without extra packages: XInput (Xbox and compatible) and winmm (other pads) on Windows, /dev/input/js* on Linux.</summary>
internal static class GamepadReader
{
    // ---- Windows: XInput ----
    [StructLayout(LayoutKind.Sequential)] private struct XGamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] private struct XState { public uint Packet; public XGamepad Pad; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint XInputGetState14(uint index, out XState state);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint XInputGetState910(uint index, out XState state);
    private static int xinputVersion = 0;                     // 0 = not tried, 1 = 1.4, 2 = 9.1.0, -1 = none

    // ---- Windows: winmm ----
    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2; }
    [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref JoyInfoEx info);
    [DllImport("winmm.dll", CharSet = CharSet.Auto)] private static extern uint joyGetDevCaps(uint id, IntPtr caps, uint size);
    private static bool winmmBroken;

    private static double Norm(short v, int dead)
    {
        if (Math.Abs(v) < dead) return 0;
        return Math.Clamp(v / (v < 0 ? 32768.0 : 32767.0), -1, 1);
    }
    private static double Norm16(uint v)
    {
        double x = (v - 32767.5) / 32767.5;
        return Math.Abs(x) < 0.1 ? 0 : Math.Clamp(x, -1, 1);
    }

    /// <summary>Fills the array with the controllers that are connected; returns how many.</summary>
    public static int Read(PadState[] pads)
    {
        int n = 0;
        try
        {
            if (OperatingSystem.IsWindows()) n = ReadWindows(pads);
            else if (OperatingSystem.IsLinux()) n = LinuxJoysticks.Read(pads);
        }
        catch { n = 0; }
        return n;
    }

    private static int ReadWindows(PadState[] pads)
    {
        int n = 0;
        if (xinputVersion >= 0)
        {
            for (uint i = 0; i < 4 && n < pads.Length; i++)
            {
                XState s; uint r;
                try
                {
                    if (xinputVersion == 2) r = XInputGetState910(i, out s);
                    else { r = XInputGetState14(i, out s); xinputVersion = 1; }
                }
                catch (DllNotFoundException)
                {
                    if (xinputVersion == 0) { xinputVersion = 2; try { r = XInputGetState910(i, out s); } catch (DllNotFoundException) { xinputVersion = -1; break; } }
                    else { xinputVersion = -1; break; }
                }
                catch (EntryPointNotFoundException) { xinputVersion = -1; break; }
                if (r != 0) continue;                                              // 0 = ERROR_SUCCESS: a controller is connected
                var g = s.Pad;
                double lx = Norm(g.LX, 7849), ly = -Norm(g.LY, 7849), rx = Norm(g.RX, 8689), ry = -Norm(g.RY, 8689);
                if ((g.Buttons & 4) != 0) lx = -1; if ((g.Buttons & 8) != 0) lx = 1;                    // d-pad left / right
                if ((g.Buttons & 1) != 0) ly = -1; if ((g.Buttons & 2) != 0) ly = 1;                    // up / down
                pads[n++] = new PadState { Name = $"Xbox {i + 1}", LX = lx, LY = ly, RX = rx, RY = ry,
                    A = (g.Buttons & 0x1000) != 0, B = (g.Buttons & 0x2000) != 0, X = (g.Buttons & 0x4000) != 0, Y = (g.Buttons & 0x8000) != 0 };
            }
        }
        if (n == 0 && !winmmBroken)
        {
            try
            {
                uint devices = Math.Min(joyGetNumDevs(), 16u);
                for (uint id = 0; id < devices && n < pads.Length; id++)
                {
                    var info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = 0xFF };       // JOY_RETURNALL
                    if (joyGetPosEx(id, ref info) != 0) continue;                                              // 0 = JOYERR_NOERROR
                    double lx = Norm16(info.X), ly = Norm16(info.Y), rx = Norm16(info.Z), ry = Norm16(info.R);
                    uint pov = info.Pov;
                    if (pov != 0xFFFF)
                    {
                        if (pov >= 22500 || pov <= 4500) ly = -1;                  // up
                        if (pov >= 4500 && pov <= 13500) lx = 1;                   // right
                        if (pov >= 13500 && pov <= 22500) ly = 1;                  // down
                        if (pov >= 22500 && pov <= 31500) lx = -1;                 // left
                    }
                    pads[n++] = new PadState { Name = $"Joystick {id + 1}", LX = lx, LY = ly, RX = rx, RY = ry,
                        A = (info.Buttons & 1) != 0, B = (info.Buttons & 2) != 0, X = (info.Buttons & 4) != 0, Y = (info.Buttons & 8) != 0 };
                }
            }
            catch (DllNotFoundException) { winmmBroken = true; }
            catch (EntryPointNotFoundException) { winmmBroken = true; }
        }
        return n;
    }
}

/// <summary>The Linux joystick interface: /dev/input/js0..js3, read by a thread per device (8-byte events: time, value, type, number).</summary>
internal static class LinuxJoysticks
{
    private sealed class Device
    {
        public string Path = "";
        public readonly double[] Axes = new double[16];
        public readonly bool[] Buttons = new bool[16];
        public volatile bool Alive = true;
    }
    private static readonly Device?[] devices = new Device?[4];
    private static DateTime lastScan = DateTime.MinValue;

    public static int Read(PadState[] pads)
    {
        if ((DateTime.UtcNow - lastScan).TotalSeconds > 2) { lastScan = DateTime.UtcNow; Scan(); }
        int n = 0;
        foreach (var d in devices)
        {
            if (d is null || !d.Alive || n >= pads.Length) continue;
            double hatX = d.Axes[6], hatY = d.Axes[7];
            double lx = d.Axes[0], ly = d.Axes[1];
            if (hatX != 0) lx = hatX; if (hatY != 0) ly = hatY;
            pads[n++] = new PadState { Name = System.IO.Path.GetFileName(d.Path), LX = lx, LY = ly, RX = d.Axes[3], RY = d.Axes[4],
                A = d.Buttons[0], B = d.Buttons[1], X = d.Buttons[2], Y = d.Buttons[3] };
        }
        return n;
    }

    private static void Scan()
    {
        for (int i = 0; i < devices.Length; i++)
        {
            if (devices[i] is { Alive: false }) devices[i] = null;
            if (devices[i] is not null) continue;
            string path = $"/dev/input/js{i}";
            if (!File.Exists(path)) continue;
            try
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8, false);
                var dev = new Device { Path = path };
                devices[i] = dev;
                var thread = new Thread(() => Pump(stream, dev)) { IsBackground = true, Name = "joystick " + i };
                thread.Start();
            }
            catch { }
        }
    }

    private static void Pump(FileStream stream, Device dev)
    {
        var buffer = new byte[8];
        try
        {
            while (true)
            {
                int got = 0;
                while (got < 8) { int r = stream.Read(buffer, got, 8 - got); if (r <= 0) return; got += r; }
                short value = BitConverter.ToInt16(buffer, 4);
                int type = buffer[6] & 0x7F, number = buffer[7];
                if (number >= 16) continue;
                if (type == 1) dev.Buttons[number] = value != 0;
                else if (type == 2)
                {
                    double v = Math.Clamp(value / 32767.0, -1, 1);
                    dev.Axes[number] = Math.Abs(v) < 0.12 ? 0 : v;
                }
            }
        }
        catch { }
        finally { dev.Alive = false; stream.Dispose(); }
    }
}

/// <summary>How the paddles of the DAI are driven.</summary>
internal enum PaddleMode { Off, Gamepad }

/// <summary>Turns game controllers into the six paddle positions and the two fire buttons of the emulated DAI.
/// Joystick 1 (X, Y) is paddle select 0 and 1 on the first connector, joystick 2 is select 3 and 4 on the second.</summary>
internal sealed class PaddleController
{
    private readonly DaiPaddles paddles;
    public PaddleMode Mode { get; set; } = PaddleMode.Off;
    public bool InvertY { get; set; }
    public int PadsFound { get; private set; }
    public string PadNames { get; private set; } = "";

    private readonly PadState[] pads = new PadState[4];

    public PaddleController(DaiPaddles paddles) { this.paddles = paddles; }

    public void ReleaseAll() { paddles.ButtonA = paddles.ButtonB = false; }

    private static byte ToByte(double unit) => (byte)Math.Round(Math.Clamp(unit, 0, 1) * 255);
    private byte Y(double unit) => ToByte(InvertY ? 1 - unit : unit);

    private void SetBoth(int first, byte x, byte y)
    {
        paddles.Set(first, x); paddles.Set(first + 1, y);
    }

    /// <summary>Called once per frame.</summary>
    public void Poll()
    {
        switch (Mode)
        {
            case PaddleMode.Off:
                paddles.ButtonA = paddles.ButtonB = false;
                return;
            case PaddleMode.Gamepad:
            {
                int n = GamepadReader.Read(pads);
                PadsFound = n;
                PadNames = string.Join(", ", pads.Take(n).Select(p => p.Name));
                bool a = false, b = false;
                for (int i = 0; i < n; i++) { a |= pads[i].A || pads[i].X; b |= pads[i].B || pads[i].Y; }
                paddles.ButtonA = a; paddles.ButtonB = b;
                if (n == 0) return;
                var p0 = pads[0];
                SetBoth(0, ToByte((p0.LX + 1) / 2), Y((p0.LY + 1) / 2));
                if (n > 1) SetBoth(3, ToByte((pads[1].LX + 1) / 2), Y((pads[1].LY + 1) / 2));
                else SetBoth(3, ToByte((p0.RX + 1) / 2), Y((p0.RY + 1) / 2));
                return;
            }
        }
    }
}
