# DAI Emulator

An emulator of the **DAI Personal Computer**, the Belgian home computer from 1978 (Intel 8080A), written in C# / .NET 10 with an Avalonia window. It runs on Windows and Linux.

It runs the original DAI firmware, with video, keyboard, sound, cassette, the DAI disk drive and the SD-DOS SD-card interface.

> This application was generated entirely with AI: the project was started with Copilot and continued with Claude (Anthropic). Every version was tested by hand by the author.

![DAI Emulator](src/DAI.Emulator.Desktop/screenshot/Screenshot%202026-12-24%20102415.png)

Watch a demo on YouTube: https://youtu.be/7zFfuESy-Rw

## Features

- Boots the original DAI ROMs: BASIC, video, keyboard, sound (8253 and sound generator) through OpenAL.
- **Cassette:** load and save as WAV or `.dai` files, fast loading, optional cassette sound. Real, noisy tape digitisations are cleaned up before loading. Text listings are recognised and typed straight into the DAI.
- **Disk drive:** the disk unit runs its own firmware (8085 with WD279x controller). 160K (FM) and 640K (MFM) disks as HFE images, two drives, disk sound.
- **SD-DOS:** the SD-card interface for the X-bus (Arduino + ROM). The "SD card" is a normal folder with `NAME.BAS`, `NAME.BIN` and `NAME.TAB` files. Cannot be used together with the disk drive, as on a real DAI.
- **AM9511** maths processor (optional), **CPU speed** 1x to 25x, **paste text** with Ctrl+V.
- **Keyboard:** automatic mapping by character (Belgian/French AZERTY, QWERTY, QWERTZ ...) or the fixed DAI positions.
- **Languages:** English (default), Dutch and French, switchable while running.
- Status LEDs (cassette, two disks, SD-DOS) with an amber ring while a device is still busy, and a log window with plain-language messages.

## Quick start

1. Install the [.NET 10 runtime](https://dotnet.microsoft.com/download) (or SDK to build it yourself).
2. Start `DAI.Emulator.Desktop`. The folder `ROMs` next to the program holds the ROMs and is read automatically.
3. Click **Start**, then press a key at the DAI start-up screen to reach BASIC.

The full user guide (what to reset and when, cassettes, disks, SD-DOS, keyboard, LEDs, pitfalls, how the program was made) is in the folder `about`:
`about/index.en.html` (English), `index.nl.html` (Nederlands), `index.fr.html` (Français). In the program: **About > User guide**.

## Folders next to the program

| Folder | Contents |
|---|---|
| `ROMs` | The DAI ROM set (a subfolder per firmware version, default `Firmware1.1`), the character set, the disk firmware and the SD-DOS ROM. |
| `about` | The user guide in three languages. |
| `SD-kaart` | The "SD card" for SD-DOS (created when needed). |

Settings are kept in `settings.ini` in `%APPDATA%\DAI.Emulator` (Windows) or `~/.config/DAI.Emulator` (Linux).

## Build and test

```sh
dotnet run  --project src/DAI.Emulator.Desktop/DAI.Emulator.Desktop.csproj
dotnet test tests/DAI.Emulator.Tests/DAI.Emulator.Tests.csproj
```

- `src/DAI.Emulator.Core`: the emulator itself (CPU, memory, 8255, 8253, TMS5501, video, cassette, disk unit, AM9511, SD-DOS card, translations), independent of the user interface.
- `src/DAI.Emulator.Desktop`: the Avalonia window, sound and log window.
- `tests/DAI.Emulator.Tests`: xUnit tests of the Core.

## Known limitations

- The 8 KB disk firmware (SDOS 3.0, 320K model) and writing or formatting MFM disks are not tested.
- The parallel printer interface of the DAI-DOS 1541 card is not emulated; the printer works on the serial (RS232) output only, and sending to a real printer has not been tested on every system.
- Memocom: the real DAI's way of starting the ROM is undocumented, so the emulator uses the DCE-bus autostart; the reverse tape speed is estimated.
- The window is tested on Windows; Linux is expected to work but has not been tried in practice. macOS is not supported yet.

## CRT scan lines (1.27)

Options > CRT scan lines shows dark lines between the picture lines, like a picture tube. Only the looks change; the choice is saved as `scanlines=1` in `settings.ini` (off by default).

## Printer (1.28)

Printer > Printer connected (RS232) puts a virtual printer on the serial output of the DAI. Everything the DAI sends to RS232 (by default everything that appears on the screen; `/D` switches this off, `/S` on again) appears as text in the **Paper** window. From there you can clear the paper, **save it as text**, or **print** it: on Windows through PowerShell (`Out-Printer`), on Linux and macOS through CUPS (`lp`). To use another printer than the default, add `printerName=NAME` to `settings.ini`. The choice of switching the printer on is saved as `printer=1`.

## Memocom MDCR-D (1.29)

Memocom > Memocom connected adds the Memocom MDCR-D (Philips mini cassette recorder, one recorder): its ROM (2 KB at F000, X-bus) and the recorders on the DCE bus. The Memocom ROM is **not** included: put `MEMOCOM.BIN` (or `.HEX`) in the ROMs folder or use Options > ROMs > Load Memocom ROM. It cannot be combined with the disk drive or SD-DOS. Tapes are `.mdcr` files (`DAIMDCR1`, 570 000 bit cells = 95 s at 6000 bit/s); load, create, save as and eject them in the Memocom menu. The commands `SAVE`, `LOAD`, `VERIFY`, `LOOK`, `REWIND [n]`, `SKIP n`, `DCR n` and `CAS` come from the ROM itself. The real DAI's way of starting the ROM is undocumented, so the emulator uses the DCE-bus autostart (as with SD-DOS), and the reverse tape speed is estimated.

## Keyboard

The dead key ^ (Belgian/French keyboards) is typed directly as the DAI ^ key; a following letter is typed plain (^ then e gives ^ and e).

## Debugger (1.30)

Open it with **F12** (menu Machine > Debugger). The debugger works like the one in MAME:

- **Disassembly** with breakpoint dots, PC arrow, jump/call following (Enter), back (Backspace), labels and comments. Hex style 12h / $12 / 0x12.
- **Registers and flags** (editable while paused), **stack**, **call stack**, **watch expressions**.
- **Memory windows** (hex dump, any number of them): CPU address space, RAM, ROM, the four ROM banks, stack RAM; changed bytes shown in red; edit bytes while paused.
- **Breakpoints** (conditional, ignore count, log message that keeps running), **watchpoints** (read / write / both, with condition on `value`, `old`, `addr`), break on interrupt and on HLT.
- **Stepping**: step into (F11), over (F10), out (Shift+F11), run to cursor (Ctrl+F10), one frame (F8), until next interrupt. F5 = run, F6 = break, F9 = toggle breakpoint, Ctrl+G = go to.
- **History** of the last 100,000 executed instructions, instruction trace to file, code coverage marks.
- **Command line** (type `help`): `g s n out gt fr cyc irq bp wp watch r set d m e fill find load save label comment hist calls trace eval ...`
- **Load a binary at an address**: menu Load into RAM... or the command `load file addr`.
- **Expressions**: registers (`a hl sp pc`), flags (`z cy`), `[addr]` byte, `{addr}` word, labels, `+ - * / & | ^ << >> == != < > && ||`. Numbers are hex (`1A2B`, `$1A2B`, `1A2Bh`); decimal as `#123`.
- Labels can be loaded from `.sym`/`.lst`/`.txt` files (`NAME 1A2B`, `NAME EQU 1A2Bh`, ...). Breakpoints, labels and comments are saved between sessions.

The command line, its help text and its messages follow the language chosen under Options > Language (English, Dutch, French) (1.32).

Without a debugger window open there is no speed penalty.

## Paddles and joysticks (1.31)

The six paddle inputs of the DAI (sheet 8 of the schematic) are emulated: the 556 timers, the multiplexer (select lines PS0-PS2 in bits 0-2 of FD06, bit 3 = paddle enable), the trigger (any access to FD01), the gate of 8253 counter 0 and the two fire buttons (bits 4 and 5 of FD00). The firmware routine for `PDL(n)` works unchanged. Select 0 and 1 are the X and Y of the first connector, 3 and 4 of the second.

Menu **Paddles**: **gamepad/joystick** (Xbox and other pads on Windows through XInput/winmm, `/dev/input/js*` on Linux; no extra packages; not on macOS). The first pad's left stick is joystick 1, its right stick (or the left stick of a second pad) is joystick 2; A/X = button A, B/Y = button B. D-pad works as a stick.

Also fixed: the 8253 registers are at FC00, FC02, FC04 and FC06 (address lines A1 and A2 go to the chip), as the firmware uses them.

## Random generator (1.32)

Bit 6 of port FD00 is the random generator of the DAI (sheet 7 of the schematic: a noise source sampled by a flip-flop). It now returns a new random bit at every read. Games use it for random numbers; in Phoenix, for example, the enemies never attacked or fired without it.

## License

The source code is licensed under the **MIT License** (see [LICENSE](LICENSE)). The license applies to the code only, not to the ROMs (see [NOTICE.txt](NOTICE.txt)).

The code was fully written from scratch in C# by Claude and Copilot AI. Not a single line of code was made by human intervention. The MAME driver for the DAI was consulted as a reference for how the hardware behaves; no MAME source files are included.
