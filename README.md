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
- The Memocom card is not emulated.
- The window is tested on Windows; Linux is expected to work but has not been tried in practice. macOS is not supported yet.

## License

The source code is licensed under the **MIT License** (see [LICENSE](LICENSE)). The license applies to the code only, not to the ROMs (see [NOTICE.txt](NOTICE.txt)).

The code was fully written from scratch in C# by Claude and Copilot AI. Not a single line of code was made by human intervention. The MAME driver for the DAI was consulted as a reference for how the hardware behaves; no MAME source files are included.
