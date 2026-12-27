using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DAI.Emulator.Core;

namespace DAI.Emulator.Desktop;

public sealed class MainWindow : Window
{
    private readonly DaiMachine machine = new();
    private readonly DaiRunner runner;
    private readonly DaiDebugger debugger;
    private readonly DebugCommands debugCommands;
    private readonly DaiVideo video = new();
    private readonly DispatcherTimer runTimer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 4) };
    private readonly WriteableBitmap bitmap = new(new PixelSize(DaiVideo.Width, DaiVideo.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
    // With CRT scan lines the picture has twice the number of rows: a full row and a darker row for every line of the DAI.
    private readonly WriteableBitmap scanBitmap = new(new PixelSize(DaiVideo.Width, DaiVideo.Height * 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
    private readonly int[] darkRow = new int[DaiVideo.Width];
    private MenuItem scanBox = null!;
    // 4:3 picture; the surrounding Viewbox scales it with the window.
    private readonly PaddleController paddleInput;
    private readonly List<(PaddleMode Mode, string Name, MenuItem Item)> paddleItems = new();
    private MenuItem? paddleInvertItem;
    private readonly Image screen = new() { Width = 704, Height = 528, Stretch = Stretch.Fill };

    public MainWindow()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version;                  // from <Version> in the .csproj
        Title = "DAI Emulator " + (version is null ? "" : version.Major + "." + version.Minor.ToString("00"));
        DaiText.Language = DaiText.FromCode(Settings().GetValueOrDefault("language"));          // English unless another language was chosen earlier
        Width = 900; Height = 780; MinWidth = 480; MinHeight = 360;
        runner = new DaiRunner(machine);
        paddleInput = new PaddleController(machine.Paddles);
        debugger = new DaiDebugger(machine); debugCommands = new DebugCommands(debugger);
        debugger.Stopped += OnDebuggerStopped;
        debugger.RunRequested += OnDebuggerRunRequested;
        screen.Source = bitmap;

        var root = new DockPanel(); Content = root;
        var toolbar = new WrapPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        var bottom = new DockPanel();
        var leds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(leds, Dock.Right); bottom.Children.Add(leds);
        cassetteLed = AddLed(leds, "Cassette"); diskLeds[0] = AddLed(leds, "Disk 0"); diskLeds[1] = AddLed(leds, "Disk 1"); sdLed = AddLed(leds, "SD-DOS"); memoLed = AddLed(leds, "Memocom");
        bottom.Children.Add(status);
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        root.Children.Add(new Border { Background = Brushes.Black, Child = new Viewbox { Stretch = Stretch.Uniform, Child = screen } });

        // The actions are shared by the toolbar buttons and the menu items.
        Action doStart = () => { if (machine.Rom is not null) machine.Reset(); StartRun(); };      // a stopped DAI is off: starting boots it with the current settings
        Action doStop = () => {
            StopRun(); typer.Clear(machine.Keyboard); machine.Reset(); ClearScreen(); UpdateSaveButton();      // the DAI is switched off: full reset, no restart
            StatusText = "Gestopt. Klik op Start om opnieuw op te starten.";
        };
        Action doReset = () => {
            if (machine.Rom is null) { StatusText = "Laad eerst de ROM's."; return; }
            bool wasRunning = runTimer.IsEnabled;
            StopRun(); typer.Clear(machine.Keyboard); ClearScreen();                       // the screen goes black first
            machine.Reset(); UpdateSaveButton();
            if (wasRunning) StartRun(); else StatusText = "Machine gereset. Klik op Start om op te starten.";
        };
        startButton = AddButton(toolbar, "Start", doStart);
        stopButton = AddButton(toolbar, "Stop", doStop);
        resetButton = AddButton(toolbar, "Reset", doReset);

        // ---- menu bar ----
        var menu = new Menu { Focusable = false };
        DockPanel.SetDock(menu, Dock.Top); root.Children.Insert(0, menu);

        var machineMenu = AddMenu(menu, "Machine"); machineHeader = machineMenu;
        startItem = AddItem(machineMenu, "Start", doStart);
        stopItem = AddItem(machineMenu, "Stop", doStop);
        resetItem = AddItem(machineMenu, "Reset", doReset);
        machineMenu.Items.Add(new Separator());
        logItem = AddItem(machineMenu, "Log", () => ToggleLog());
        AddItem(machineMenu, "Debugger (F12)", () => ToggleDebugger());
        machineMenu.Items.Add(new Separator());
        AddItem(machineMenu, "Tekst plakken (Ctrl+V)", async () => await PasteTextAsync());

        var tapeMenu = AddMenu(menu, "Cassette");
        AddItem(tapeMenu, "Laden (WAV of DAI)...", async () => await LoadCassetteAsync());
        rewindButton = AddItem(tapeMenu, "Terugspoelen", () => { machine.Cassette.Rewind(); StatusText = "Cassette teruggespoeld."; });
        rewindButton.IsEnabled = false;
        saveTapeButton = AddItem(tapeMenu, "Opslaan (WAV of DAI)...", async () => await SaveCassetteAsync());
        saveTapeButton.IsEnabled = false;
        const string saveTip = "Beschikbaar zodra de DAI iets op cassette heeft opgenomen (SAVE) en de cassettemotor stilstaat.";
        saveTapeButton.SetValue(ToolTip.TipProperty, T(saveTip)); relabels.Add(() => saveTapeButton.SetValue(ToolTip.TipProperty, T(saveTip)));

        var diskMenu = AddMenu(menu, "Disk");
        diskBox = AddCheck(diskMenu, "Diskdrive aangesloten", false,
            "Schakelaar voor de diskdrive. Klik daarna op Reset (of Stop en Start) om opnieuw op te starten.");
        diskMenu.Items.Add(new Separator());
        for (int d = 0; d < 2; d++)
        {
            int drive = d;
            AddItem(diskMenu, $"Disk {drive} laden (HFE)...", async () => await LoadDiskImageAsync(drive));
            ejectButtons[drive] = AddItem(diskMenu, $"Disk {drive} uitwerpen", async () => await EjectDiskAsync(drive));
            ejectButtons[drive].IsEnabled = false;
        }

        var sdMenu = AddMenu(menu, "SD-DOS");
        sdBox = AddCheck(sdMenu, "SD-DOS aangesloten", false,
            "SD-kaartinterface op de X-bus (Arduino + SD-DOS-ROM op F000). Kan niet tegelijk met de diskdrive. Klik daarna op Reset om opnieuw op te starten.");
        sdMenu.Items.Add(new Separator());
        AddItem(sdMenu, "SD-kaart (map) kiezen...", async () => await ChooseSdFolderAsync());
        AddItem(sdMenu, "SD-kaart (map) openen", () => OpenSdFolder());

        var memoMenu = AddMenu(menu, "Memocom");
        memoBox = AddCheck(memoMenu, "Memocom aangesloten", false,
            "Memocom MDCR-D (Philips mini-cassetterecorder): ROM op de X-bus (F000) en recorder via de DCE-bus. Kan niet tegelijk met de diskdrive of SD-DOS. Klik daarna op Reset om opnieuw op te starten.");
        memoMenu.Items.Add(new Separator());
        AddItem(memoMenu, "Tape laden...", async () => await LoadMdcrTapeAsync(0));
        AddItem(memoMenu, "Tape nieuw (leeg)", () => NewMdcrTape(0));
        AddItem(memoMenu, "Tape opslaan als...", async () => await SaveMdcrTapeAsAsync(0));
        mdcrEject[0] = AddItem(memoMenu, "Tape uitwerpen", () => EjectMdcrTape(0));
        mdcrEject[0].IsEnabled = false;

        var printerMenu = AddMenu(menu, "Printer");
        printerBox = AddCheck(printerMenu, "Printer aangesloten (RS232)", Settings().GetValueOrDefault("printer") == "1",
            "Een printer op de seriële RS232-uitgang. Alles wat de DAI naar RS232 stuurt verschijnt op het papier (standaard is dat alles wat op het scherm komt; /D zet het uit, /S weer aan).");
        machine.Printer.Connected = printerBox.IsChecked;
        printerMenu.Items.Add(new Separator());
        AddItem(printerMenu, "Papier tonen...", ShowPaper);

        var paddleMenu = AddMenu(menu, "Paddles");
        var savedPaddle = Settings().GetValueOrDefault("paddles");
        paddleInput.Mode = savedPaddle == "gamepad" ? PaddleMode.Gamepad : PaddleMode.Off;
        paddleInput.InvertY = Settings().GetValueOrDefault("paddleInvertY") == "1";
        foreach (var (pmode, pname, pkey) in new[] { (PaddleMode.Off, "Uit", "off"), (PaddleMode.Gamepad, "Gamepad of joystick", "gamepad") })
        {
            var pItem = new MenuItem { Focusable = false };
            PaddleMode chosenMode = pmode; string chosenKey = pkey;
            pItem.Click += (_, _) =>
            {
                paddleInput.ReleaseAll(); paddleInput.Mode = chosenMode; MarkPaddles(); SaveSetting("paddles", chosenKey);
                if (chosenMode == PaddleMode.Gamepad) { paddleInput.Poll(); StatusText = paddleInput.PadsFound > 0 ? $"Gamepad gevonden: {paddleInput.PadNames}." : "Geen gamepad gevonden. Sluit er een aan; hij wordt vanzelf herkend."; }
            };
            paddleItems.Add((chosenMode, pname, pItem)); paddleMenu.Items.Add(pItem);
        }
        paddleMenu.Items.Add(new Separator());
        const string invertTip = "Draait de verticale richting om: omhoog geeft dan de grote waarde in plaats van de kleine.";
        paddleInvertItem = AddCheck(paddleMenu, "Verticale as omdraaien", paddleInput.InvertY, invertTip);
        paddleInvertItem.PropertyChanged += (_, e) =>
        {
            if (e.Property != MenuItem.IsCheckedProperty) return;
            paddleInput.InvertY = paddleInvertItem.IsChecked == true; SaveSetting("paddleInvertY", paddleInput.InvertY ? "1" : "0");
        };
        MarkPaddles();

        var optionsMenu = AddMenu(menu, "Opties");
        fastBox = AddCheck(optionsMenu, "Snel laden (cassette en disk)", false,
            "Laat de emulator zo snel mogelijk draaien zolang de cassettemotor loopt of de diskdrive bezig is.");
        optionsMenu.Items.Add(new Separator());
        var cpuMenu = AddItem(optionsMenu, "CPU", () => { });
        foreach (int speed in new[] { 1, 2, 5, 10, 25 })
        {
            int sp = speed;
            var item = new MenuItem { Focusable = false };
            item.Click += (_, _) => SetCpuSpeed(sp);
            cpuItems.Add((sp, item)); cpuMenu.Items.Add(item);
        }
        SetCpuSpeed(1);
        optionsMenu.Items.Add(new Separator());
        apuBox = AddCheck(optionsMenu, "AM9511 rekenprocessor", false,
            "De optionele AM9511 rekenchip (FB00-FB03). BASIC gebruikt hem voor kommagetallen. Klik daarna op Reset om opnieuw op te starten.");
        optionsMenu.Items.Add(new Separator());
        optionsMenu.Items.Add(firmwareMenu);
        optionsMenu.Items.Add(new Separator());
        scanBox = AddCheck(optionsMenu, "CRT-rasterlijnen", Settings().GetValueOrDefault("scanlines") == "1",
            "Toont de donkere lijnen tussen de beeldlijnen van een beeldbuis. Alleen het uiterlijk verandert.");
        optionsMenu.Items.Add(new Separator());
        daiSoundBox = AddCheck(optionsMenu, "DAI-geluid", true,
            "Het geluid van de DAI zelf (SOUND, piepjes). Het cassettegeluid heeft voorrang tijdens het laden.");
        diskSoundBox = AddCheck(optionsMenu, "Diskettegeluid", true,
            "Het getik van de diskdrive tijdens het laden: kopstappen en sectoren (gesynthetiseerd, zonder motorgeluid).");
        soundBox = AddCheck(optionsMenu, "Cassettegeluid", true,
            "Speelt het cassettesignaal af tijdens het laden (niet bij snel laden). Ook het motor- en datageluid van de Memocom-recorder.");

        optionsMenu.Items.Add(new Separator());
        var keyboardMenu = new MenuItem { Header = T("Toetsenbord"), Focusable = false };
        const string keyboardTip = "Automatisch: de toets geeft het teken dat erop staat, ongeacht de indeling van je toetsenbord (AZERTY, QWERTY, QWERTZ ...). DAI: de toetsen liggen vast zoals op het DAI-toetsenbord (QWERTY-plaats).";
        keyboardMenu.SetValue(ToolTip.TipProperty, T(keyboardTip));
        relabels.Add(() => { keyboardMenu.Header = T("Toetsenbord"); keyboardMenu.SetValue(ToolTip.TipProperty, T(keyboardTip)); });
        autoKeyboard = Settings().GetValueOrDefault("keyboard") != "dai";                      // automatic unless the DAI keyboard was chosen
        foreach (var (auto, name) in new[] { (true, "Automatisch"), (false, "DAI") })
        {
            var kbItem = new MenuItem { Focusable = false };
            bool chosenAuto = auto;
            kbItem.Click += (_, _) => { autoKeyboard = chosenAuto; ClearAutoKeys(); MarkKeyboard(); SaveSetting("keyboard", chosenAuto ? "auto" : "dai"); };
            keyboardItems.Add((chosenAuto, name, kbItem)); keyboardMenu.Items.Add(kbItem);
        }
        optionsMenu.Items.Add(keyboardMenu);
        MarkKeyboard();
        var languageMenu = new MenuItem { Header = "Language / Taal / Langue", Focusable = false };
        foreach (var (lang, name) in new[] { (DaiLanguage.English, "English"), (DaiLanguage.Dutch, "Nederlands"), (DaiLanguage.French, "Français") })
        {
            var langItem = new MenuItem { Focusable = false };
            DaiLanguage chosen = lang; string shown = name;
            langItem.Click += (_, _) => { DaiText.Language = chosen; SaveSetting("language", DaiText.Code(chosen)); };
            languageItems.Add((chosen, shown, langItem)); languageMenu.Items.Add(langItem);
        }
        optionsMenu.Items.Add(languageMenu);
        optionsMenu.Items.Add(new Separator());
        var romMenu = AddItem(optionsMenu, "ROM's", () => { });
        AddItem(romMenu, "Laad ROM-set (BIN/HEX)...", async () => await OpenRomSetAsync());
        AddItem(romMenu, "Laad tekenset...", async () => await OpenCharacterRomAsync());
        AddItem(romMenu, "Laad disk-firmware...", async () => await LoadDiskFirmwareAsync());
        AddItem(romMenu, "Laad SD-DOS-ROM...", async () => await LoadSdRomAsync());
        AddItem(romMenu, "Laad Memocom-ROM...", async () => await LoadMemocomRomAsync());

        MarkLanguage();
        DaiText.LanguageChanged += ApplyLanguage;

        var aboutMenu = AddMenu(menu, "Over");
        AddItem(aboutMenu, "Over", ShowAbout);
        AddItem(aboutMenu, "Gebruiksaanwijzing", OpenUserGuide);


        void OnCheck(MenuItem item, Action action) =>
            item.PropertyChanged += (_, e) => { if (e.Property == MenuItem.IsCheckedProperty) action(); };
        screen.Source = scanBox.IsChecked ? scanBitmap : bitmap;
        OnCheck(scanBox, () =>
        {
            screen.Source = scanBox.IsChecked ? scanBitmap : bitmap;
            SaveSetting("scanlines", scanBox.IsChecked ? "1" : "0");
            Present();
        });
        OnCheck(soundBox, () => { if (soundBox.IsChecked != true) cassetteSound.Silence(); });
        OnCheck(daiSoundBox, () => { if (daiSoundBox.IsChecked != true) cassetteSound.Silence(); });
        OnCheck(diskSoundBox, () => { if (diskSoundBox.IsChecked != true) cassetteSound.Silence(); });
        OnCheck(apuBox, () =>
        {
            machine.Apu.Enabled = apuBox.IsChecked == true;
            SaveSetting("am9511", machine.Apu.Enabled ? "1" : "0");
            if (restoringSettings) return;
            StatusText = machine.Apu.Enabled ? "AM9511 aangesloten. Klik op Reset om op te starten." : "AM9511 losgekoppeld. Klik op Reset om op te starten.";
        });
        OnCheck(diskBox, () =>
        {
            if (diskBox.IsChecked == true && machine.Disk is null)
            {
                diskBox.IsChecked = false; StatusText = "Laad eerst de disk-firmware.";
                return;
            }
            machine.DiskConnected = diskBox.IsChecked == true;
            if (machine.DiskConnected && sdBox.IsChecked == true) sdBox.IsChecked = false;      // only one X-bus storage method at a time
            if (machine.DiskConnected && memoBox.IsChecked == true) memoBox.IsChecked = false;
            if (!restoringSettings) bootedWithoutDisk = false;            // switching the drive on a running DAI: no red LED
            SaveSetting("diskConnected", machine.DiskConnected ? "1" : "0");
            if (restoringSettings) return;
            StatusText = machine.DiskConnected ? "Diskdrive aangesloten. Klik op Reset om op te starten." : "Diskdrive losgekoppeld. Klik op Reset om op te starten.";
        });

        OnCheck(sdBox, () =>
        {
            if (sdBox.IsChecked == true && machine.Sd.Rom is null) FindSdRomInRomFolders();
            if (sdBox.IsChecked == true && machine.Sd.Rom is null)
            {
                sdBox.IsChecked = false;
                StatusText = "Geen SD-DOS-ROM gevonden in de map ROMs. Laad hem via het menu ROM's > Laad SD-DOS-ROM...";
                machine.Log.Warn("SD-DOS", "Geen SD-DOS-ROM gevonden (gezocht in: " + string.Join("; ", SdRomSearchFolders()) + ")");
                return;
            }
            if (sdBox.IsChecked == true && diskBox.IsChecked == true) diskBox.IsChecked = false;   // only one X-bus storage method at a time
            if (sdBox.IsChecked == true && memoBox.IsChecked == true) memoBox.IsChecked = false;
            machine.SdConnected = sdBox.IsChecked == true;
            if (machine.SdConnected) EnsureSdFolder();
            SaveSetting("sdConnected", machine.SdConnected ? "1" : "0");
            if (restoringSettings) return;
            StatusText = machine.SdConnected ? "SD-DOS aangesloten (kaart = map " + machine.Sd.Folder + "). Klik op Reset om op te starten." : "SD-DOS losgekoppeld. Klik op Reset om op te starten.";
        });

        OnCheck(memoBox, () =>
        {
            if (memoBox.IsChecked == true && machine.Memocom.Rom is null) FindMemocomRomInRomFolders();
            if (memoBox.IsChecked == true && machine.Memocom.Rom is null)
            {
                memoBox.IsChecked = false;
                StatusText = "Geen Memocom-ROM gevonden in de map ROMs. Laad hem via het menu ROM's > Laad Memocom-ROM...";
                machine.Log.Warn("Memocom", "Geen Memocom-ROM gevonden (gezocht in: " + string.Join("; ", SdRomSearchFolders()) + ")");
                return;
            }
            if (memoBox.IsChecked == true && diskBox.IsChecked == true) diskBox.IsChecked = false;
            if (memoBox.IsChecked == true && sdBox.IsChecked == true) sdBox.IsChecked = false;
            machine.MemocomConnected = memoBox.IsChecked == true;
            SaveSetting("memocomConnected", machine.MemocomConnected ? "1" : "0");
            if (restoringSettings) return;
            StatusText = machine.MemocomConnected ? "Memocom aangesloten. Klik op Reset om op te starten." : "Memocom losgekoppeld. Klik op Reset om op te starten.";
        });

        OnCheck(printerBox, () =>
        {
            machine.Printer.Connected = printerBox.IsChecked == true;
            SaveSetting("printer", machine.Printer.Connected ? "1" : "0");
            paperWindow?.SetConnected(machine.Printer.Connected);
            if (restoringSettings) return;
            if (machine.Printer.Connected) { ShowPaper(); StatusText = "Printer aangesloten. Wat de DAI naar de seriële poort stuurt verschijnt op het papier."; }
            else StatusText = "Printer losgekoppeld.";
        });

        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty && !relabelling && statusSource is { Length: > 0 } t) LogStatus(t); };
        machine.Log.Added += (_, _) => UpdateLogButton();
        runTimer.Tick += (_, _) => RunSlice();
        Closed += (_, _) => { logWindow?.Close(); paperWindow?.Close(); debuggerWindow?.Close(); runTimer.Stop(); cassetteSound.Dispose(); SaveDirtyDisks(); SaveDirtyMdcr(); };
        Deactivated += (_, _) => { machine.Keyboard.ReleaseAll(); autoKeys.Clear(); paddleInput.ReleaseAll(); };
        AddHandler(KeyDownEvent, (_, e) => OnDaiKey(e, true), RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => OnDaiKey(e, false), RoutingStrategies.Tunnel);
        StatusText = "Laad de ROM-set en de tekenset.";
        UpdateButtons();
        Opened += async (_, _) => await AutoLoadRomsAsync();
    }

    private const string DefaultFirmware = "Firmware1.1";
    // ---- Linux and macOS: file names are case sensitive there (Windows is not) ----

    /// <summary>File dialog patterns for both cases: "*.wav" and "*.WAV" (Linux looks at upper and lower case).</summary>
    private static string[] Pat(params string[] extensions) => extensions.SelectMany(e => new[] { "*." + e, "*." + e.ToUpperInvariant() }).ToArray();

    /// <summary>The subfolder with this name, whatever its upper or lower case (ROMs, roms, Roms ...), or null.</summary>
    private static string? FindFolderIgnoreCase(string parent, string name)
    {
        try
        {
            var exact = Path.Combine(parent, name);
            if (Directory.Exists(exact)) return exact;
            return Directory.EnumerateDirectories(parent).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return null; }
    }

    /// <summary>Where a ROMs folder may be: next to the program, in the working directory, or in the settings folder of the user
    /// (handy when the program itself sits in a folder that cannot be written to).</summary>
    private static IEnumerable<string> RomFolderCandidates() =>
        new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory(), SettingsDir }
            .Select(d => FindFolderIgnoreCase(d, "ROMs")).Where(d => d is not null).Select(d => d!).Distinct();

    private string? romFolder;

    // Settings (last firmware, drive switch, inserted disks) are remembered between runs in a small text file
    // (key=value per line) in the user's application-data folder.
    private static string SettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DAI.Emulator");
    private static string SettingsFile => Path.Combine(SettingsDir, "settings.ini");
    private Dictionary<string, string>? settings;

    private Dictionary<string, string> Settings()
    {
        if (settings is not null) return settings;
        settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(SettingsFile))
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) settings[line[..i].Trim()] = line[(i + 1)..].Trim();
                }
            else if (File.Exists(Path.Combine(SettingsDir, "firmware.txt")))       // version 0.74
                settings["firmware"] = File.ReadAllText(Path.Combine(SettingsDir, "firmware.txt")).Trim();
        }
        catch (Exception) { }
        return settings;
    }

    private void SaveSetting(string key, string? value)
    {
        var all = Settings();
        if (value is null) all.Remove(key); else all[key] = value;
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllLines(SettingsFile, all.Select(kv => kv.Key + "=" + kv.Value));
        }
        catch (Exception ex) { machine.Log.Warn("Instellingen", "Instellingen niet bewaard: " + ex.Message); }
    }

    private string? LoadSavedFirmware() => Settings().GetValueOrDefault("firmware") is { Length: > 0 } f ? f : null;
    private void SaveFirmware(string name) => SaveSetting("firmware", name);

    /// <summary>Puts back the disks and the drive switch of the previous session (after the disk firmware is loaded).</summary>
    private void RestoreDiskSettings()
    {
        restoringSettings = true;
        try
        {
            for (int d = 0; d < 2; d++)
            {
                if (Settings().GetValueOrDefault($"disk{d}") is not { Length: > 0 } path) continue;
                if (!File.Exists(path)) { machine.Log.Warn("Disk", $"Diskette van vorige sessie niet gevonden (drive {d}): {path}"); continue; }
                try
                {
                    var image = DaiHfeImage.Parse(File.ReadAllBytes(path));
                    image.Name = Path.GetFileName(path);
                    diskImages[d] = image; diskPaths[d] = path;
                    machine.Disk?.Drives[d].Insert(image, image.Name);
                    machine.Log.Info("Disk", $"Diskette van vorige sessie in drive {d}: {image.Name}");
                }
                catch (Exception ex) { machine.Log.Warn("Disk", $"Diskette in drive {d} niet geladen ({Path.GetFileName(path)}): {ex.Message}"); }
            }
            UpdateEjectButtons();
            if (Settings().GetValueOrDefault("diskConnected") == "1")
            {
                if (machine.Disk is null) machine.Log.Warn("Disk", "Diskdrive was aangesloten in de vorige sessie, maar er is geen disk-firmware geladen.");
                else diskBox.IsChecked = true;
            }
        }
        finally { restoringSettings = false; }
    }
    private bool restoringSettings;

    private readonly MenuItem firmwareMenu = new() { Header = "Firmware", IsEnabled = false };
    private const string ManualFirmware = "(handmatig)";
    private List<string> firmwareSets = new();
    private readonly List<(string Name, MenuItem Item)> firmwareItems = new();

    /// <summary>Marks one firmware version in the menu (or "(handmatig)" after a ROM set chosen with the menu).</summary>
    private string? firmwareSelected;
    private void MarkFirmware(string? selected)
    {
        firmwareSelected = selected;
        foreach (var (name, item) in firmwareItems)
            item.Header = (name == selected ? "\u25CF " : "    ") + (name == ManualFirmware ? T(name) : name);
    }

    /// <summary>After a ROM set was chosen by hand, the menu says so instead of showing the old version.</summary>
    private void ShowManualFirmware()
    {
        if (firmwareItems.Count == 0) return;
        MarkFirmware(ManualFirmware);
    }

    private void BuildFirmwareMenu(List<string> sets, string? chosen)
    {
        firmwareSets = sets;
        firmwareItems.Clear(); firmwareMenu.Items.Clear();
        foreach (var name in sets)
        {
            var item = new MenuItem();
            string n = name;
            item.Click += async (_, _) => await FirmwareChangedAsync(n);
            firmwareItems.Add((name, item)); firmwareMenu.Items.Add(item);
        }
        var manual = new MenuItem { IsEnabled = false };
        firmwareItems.Add((ManualFirmware, manual)); firmwareMenu.Items.Add(manual);
        MarkFirmware(chosen);
        firmwareMenu.IsEnabled = sets.Count > 0;
    }

    private static async Task<List<DaiRomFile>> ReadFolderAsync(string folder)
    {
        var files = new List<DaiRomFile>();
        foreach (var path in Directory.EnumerateFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try { files.Add(new DaiRomFile(Path.GetFileName(path), await File.ReadAllBytesAsync(path))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return files;
    }

    /// <summary>Loads the ROM set and character ROM from a folder named ROMs, next to the program or in the
    /// working directory. Subfolders of ROMs are firmware versions (DAI ROM sets); the default is Firmware1.1.
    /// The character ROM and the disk firmware may sit in ROMs itself or in the chosen subfolder.
    /// No folder, no message: the ROMs are then opened with the buttons.</summary>
    private async Task AutoLoadRomsAsync()
    {
        try
        {
            romOrigin = "map ROMs";
            romFolder = RomFolderCandidates().FirstOrDefault();
            if (romFolder is null) return;
            var sets = Directory.EnumerateDirectories(romFolder).Select(d => Path.GetFileName(d)!)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var saved = LoadSavedFirmware();
            string? chosen = sets.FirstOrDefault(n => n.Equals(saved, StringComparison.OrdinalIgnoreCase))
                ?? sets.FirstOrDefault(n => n.Equals(DefaultFirmware, StringComparison.OrdinalIgnoreCase)) ?? sets.FirstOrDefault();
            if (sets.Count > 0)
            {
                BuildFirmwareMenu(sets, chosen);
                if (saved is not null && chosen is not null && !chosen.Equals(saved, StringComparison.OrdinalIgnoreCase))
                    machine.Log.Warn("ROM", $"Bewaarde firmware '{saved}' niet gevonden in ROMs: '{chosen}' wordt gebruikt.");
                else if (saved is null && chosen is not null && !chosen.Equals(DefaultFirmware, StringComparison.OrdinalIgnoreCase))
                    machine.Log.Warn("ROM", $"Map {DefaultFirmware} niet gevonden in ROMs: '{chosen}' wordt gebruikt.");
            }
            await LoadRomFolderAsync(chosen, initial: true);
            romOrigin = "handmatig gekozen";
            RestoreDiskSettings();
            RestoreSdSettings();
            RestoreMemocomSettings();
            restoringSettings = true;
            try { if (Settings().GetValueOrDefault("am9511") == "1") apuBox.IsChecked = true; } finally { restoringSettings = false; }
            if (machine.Rom is not null) { machine.Reset(); StartRun(); }          // the DAI boots straight away
        }
        catch (Exception ex) { StatusText = "Map ROMs niet gelezen: " + ex.Message; }
    }

    /// <summary>Loads the ROM chips (and character ROM / disk firmware) for one firmware version.</summary>
    private async Task LoadRomFolderAsync(string? setName, bool initial)
    {
        if (romFolder is null) return;
        var rootFiles = await ReadFolderAsync(romFolder);
        var setFiles = setName is null ? new List<DaiRomFile>() : await ReadFolderAsync(Path.Combine(romFolder, setName));
        // All disk firmware files are taken out of the lists (so they are never mistaken for DAI ROM chips);
        // the 4 KB firmware (160K and 640K images) is the one that is loaded.
        var diskFws = new List<DaiRomFile>();
        foreach (var list in new[] { rootFiles, setFiles })
        {
            var fws = list.Where(f => (f.Data.Length == 4096 || f.Data.Length == 8192) && IsDiskFirmwareName(f.Name)).ToList();
            foreach (var f in fws) list.Remove(f);
            diskFws.AddRange(fws);
        }
        // the SD-DOS EPROM (2 KB, or a 64 KB image with the code at F000) is user-supplied: never mistaken for a DAI ROM chip
        foreach (var list in new[] { rootFiles, setFiles })
        {
            var sdFiles = list.Where(f => IsSdDosName(f.Name) && f.Data.Length >= 2048 && f.Data.Length <= 65536).ToList();
            foreach (var f in sdFiles) list.Remove(f);
            if (initial && machine.Sd.Rom is null) foreach (var f in sdFiles) if (AttachSdRom(f.Data, f.Name)) break;
        }
        foreach (var list in new[] { rootFiles, setFiles })
        {
            var memoFiles = list.Where(f => IsMemocomName(f.Name) && f.Data.Length >= 2048 && f.Data.Length <= 65536).ToList();
            foreach (var f in memoFiles) list.Remove(f);
            if (initial && machine.Memocom.Rom is null) foreach (var f in memoFiles) if (AttachMemocomRom(f.Data, f.Name)) break;
        }
        var notes = new List<string>();
        if (initial)
        {
            var diskFw = diskFws.OrderBy(f => f.Data.Length).FirstOrDefault();
            if (diskFw is not null) AttachDiskFirmware(diskFw.Data, diskFw.Name);
            if (diskFws.Count > 1) machine.Log.Info("Disk", "Meerdere disk-firmwares in ROMs: de kleinste (4 KB) is geladen; de andere kun je met 'Disk-firmware laden' kiezen.");
            if (diskFw is not null) notes.Add($"disk-firmware {diskFw.Name} geladen" + (machine.DiskFirmwareNote is null ? "" : " (" + machine.DiskFirmwareNote + ")"));
        }
        var fromRoot = DaiRomFolderContents.Classify(rootFiles);
        var fromSet = DaiRomFolderContents.Classify(setFiles);
        var chars = fromSet.CharacterRoms.Count > 0 ? fromSet.CharacterRoms : fromRoot.CharacterRoms;
        var chips = fromSet.Chips.Count > 0 ? fromSet.Chips : fromRoot.Chips;
        if (chars.Count == 1 && (initial || fromSet.CharacterRoms.Count > 0))
        {
            video.LoadCharacterRom(chars[0].Data);
            LogRom("Tekenset", chars[0].Name, chars[0].Data.Length, charRomName, $" (SHA256 {ShortHash(chars[0].Data)})");
            charRomName = chars[0].Name;
            notes.Add($"tekenset {chars[0].Name} geladen");
        }
        else if (chars.Count > 1) notes.Add("meerdere tekenset-bestanden gevonden, kies er één met de knop");
        if (chips.Count == 3)
        {
            if (setName is not null) machine.Log.Info("ROM", $"Firmware '{setName}' gekozen.");
            notes.Add(await MountChipsAsync(chips.Select(f => f.Name).ToList(), chips.Select(f => f.Data).ToList()));
        }
        else if (chips.Count > 0)
            notes.Add($"{chips.Count} ROM-chips gevonden{(setName is null ? "" : " in " + setName)}, er zijn er drie nodig; kies de ROM-set met de knop");
        else if (setName is not null)
            notes.Add($"geen ROM-chips gevonden in {setName}");
        if (notes.Count > 0) StatusText = "Map ROMs: " + string.Join("; ", notes);
    }

    /// <summary>The firmware dropdown changed: load that set and reset the DAI.</summary>
    private async Task FirmwareChangedAsync(string name)
    {
        MarkFirmware(name); SaveFirmware(name);
        bool wasRunning = runTimer.IsEnabled;
        StopRun(); ClearScreen();
        romOrigin = "map ROMs";
        try { await LoadRomFolderAsync(name, initial: false); }
        catch (Exception ex) { StatusText = "Firmware niet geladen: " + ex.Message; }
        romOrigin = "handmatig gekozen";
        if (machine.Rom is null) return;
        machine.Reset(); UpdateSaveButton();
        StartRun();                                   // the DAI boots straight away with the new firmware
    }

    private static Button AddButton(Panel panel, string text, Action action)
    {
        // Not focusable, so Space and Enter always go to the DAI.
        var button = new Button { Content = T(text), Margin = new Thickness(4), Focusable = false };
        relabels.Add(() => button.Content = T(text));
        button.Click += (_, _) => action(); panel.Children.Add(button);
        return button;
    }

    // ---- Status LEDs -------------------------------------------------------------------------------------------

    private static readonly IBrush LedOn = new SolidColorBrush(Color.FromRgb(0x2E, 0xE6, 0x4A));
    private static readonly IBrush LedRed = new SolidColorBrush(Color.FromRgb(0xFF, 0x30, 0x30));
    private static readonly IBrush LedOff = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));
    private static readonly IBrush RingBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x00));
    private Avalonia.Controls.Shapes.Ellipse cassetteLed = null!, sdLed = null!, memoLed = null!;
    private long ledSdTransfers;
    private readonly long[] diskLastActive = new long[2];
    private const long RingHoldMs = 5000;                       // the DOS leaves the drive motor running after a load: the ring only stays while the drive was recently busy
    private readonly Avalonia.Controls.Shapes.Ellipse[] diskLeds = new Avalonia.Controls.Shapes.Ellipse[2];
    private long ledInEdges, ledOutEdges, ledSteps0, ledSteps1, ledTransfers;

    private static Avalonia.Controls.Shapes.Ellipse AddLed(StackPanel panel, string label)
    {
        var led = new Avalonia.Controls.Shapes.Ellipse { Width = 14, Height = 14, Fill = LedOff, Stroke = Brushes.Black, StrokeThickness = 1,
            VerticalAlignment = VerticalAlignment.Center };
        var caption = new TextBlock { Text = T(label), Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        relabels.Add(() => caption.Text = T(label));
        panel.Children.Add(caption);
        panel.Children.Add(led);
        return led;
    }

    private int ledFrame;
    /// <summary>True when the DAI was started (or reset) with the drive switched on and no diskette in drive 0:
    /// only then does the disk LED flicker red. Ticking the drive switch on a running DAI does not arm it.</summary>
    private bool bootedWithoutDisk;

    /// <summary>The amber ring around a LED: the device has not finished yet (tape or drive motor running, SD card busy with a command),
    /// also in the pauses between two bursts of data when the LED itself is dark.</summary>
    private static void SetRing(Avalonia.Controls.Shapes.Ellipse led, bool busy)
    {
        var brush = busy ? RingBrush : Brushes.Black;
        if (!ReferenceEquals(led.Stroke, brush)) { led.Stroke = brush; led.StrokeThickness = busy ? 3 : 1; }
    }

    private static void SetLed(Avalonia.Controls.Shapes.Ellipse led, bool on, bool red = false)
    {
        var brush = on ? (red ? LedRed : LedOn) : LedOff;
        if (!ReferenceEquals(led.Fill, brush)) led.Fill = brush;
    }

    /// <summary>Cassette: flickers green with the signal changes while data is read or written.
    /// Disk: lit while that drive is busy (head steps, sector transfers); it flickers with the sectors.</summary>
    private void UpdateLeds(bool running = true)
    {
        var cassette = machine.Cassette;
        long inE = cassette.InputEdges, outE = cassette.OutputEdges;
        bool writing = outE != ledOutEdges, reading = inE != ledInEdges;
        ledInEdges = inE; ledOutEdges = outE;
        bool tape = running && cassette.MotorOn && (writing || reading) && cassette.SignalLevel(writing);
        SetLed(cassetteLed, tape);
        SetRing(cassetteLed, running && cassette.MotorOn);

        bool[] disk = new bool[2];
        bool[] noDisk = new bool[2];
        if (running && machine.DiskConnected && machine.Disk is { } dk)
        {
            long s0 = dk.Drives[0].Steps, s1 = dk.Drives[1].Steps, tr = dk.Fdc.Transfers;
            bool moved0 = s0 != ledSteps0, moved1 = s1 != ledSteps1, xfer = tr != ledTransfers;
            ledSteps0 = s0; ledSteps1 = s1; ledTransfers = tr;
            var sel = dk.Selected;
            for (int d = 0; d < 2; d++)
            {
                bool selected = ReferenceEquals(sel, dk.Drives[d]) && dk.MotorOn;
                disk[d] = selected && (dk.Fdc.Busy || xfer || (d == 0 ? moved0 : moved1));
                noDisk[d] = d == 0 && bootedWithoutDisk && selected && !dk.Drives[0].Ready;       // the DAI tries to use a drive without a diskette
            }
        }
        // Red, flickering fast (every frame), while the DAI waits on a selected drive that has no diskette.
        bool blink = (++ledFrame & 1) == 0;
        for (int d = 0; d < 2; d++)
        {
            if (noDisk[d]) SetLed(diskLeds[d], blink, red: true); else SetLed(diskLeds[d], disk[d]);
            long now = Environment.TickCount64;
            if (disk[d]) diskLastActive[d] = now;
            SetRing(diskLeds[d], running && machine.DiskConnected && machine.Disk is { } rd && ReferenceEquals(rd.Selected, rd.Drives[d]) && (rd.MotorOn || rd.Fdc.Busy)
                && now - diskLastActive[d] < RingHoldMs);
        }

        bool sdOn = false, sdBusy = false;
        if (running && machine.SdConnected && machine.Sd.Rom is not null)
        {
            long tx = machine.Sd.Transfers;
            sdOn = tx != ledSdTransfers; ledSdTransfers = tx;
            sdBusy = machine.Sd.Busy;
        }
        bool memoOn = false, memoBusy = false;
        if (running && machine.MemocomConnected && machine.Memocom.Rom is not null)
        {
            long reads = machine.Memocom.NoTapeReads;
            if (reads - lastNoTapeReads > 200 && machine.Memocom.Drives[0].Tape is null) StatusText = "Memocom: er zit geen tape in de recorder. Laad een tape of kies 'Tape nieuw (leeg)' (druk op BREAK om het commando af te breken).";
            lastNoTapeReads = reads;
            long bits = machine.Memocom.Drives.Sum(x => x.BitsWritten);
            memoOn = bits != ledMdcrBits; ledMdcrBits = bits;
            memoBusy = machine.Memocom.Drives.Any(x => x.Moving);
        }
        SetLed(memoLed, memoOn);
        SetRing(memoLed, memoBusy);
        SetLed(sdLed, sdOn);
        SetRing(sdLed, sdBusy);
    }

    // ---- Language: the texts are written in Dutch and translated by DaiText; everything that shows text registers how to redo it ----

    private static readonly List<Action> relabels = new();
    private readonly List<(DaiLanguage Language, string Name, MenuItem Item)> languageItems = new();

    /// <summary>Opens the user guide for the chosen language (about\index.en.html, index.nl.html or index.fr.html) in the browser.</summary>
    private void OpenUserGuide()
    {
        string dir = FindFolderIgnoreCase(AppContext.BaseDirectory, "about") ?? Path.Combine(AppContext.BaseDirectory, "about");
        string code = DaiText.Code(DaiText.Language);
        string[] present = Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>();
        string? file = new[] { $"index.{code}.html", "index.en.html", "index.html" }
            .Select(n => present.FirstOrDefault(f => string.Equals(Path.GetFileName(f), n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f is not null);
        if (file is null) { StatusText = "Gebruiksaanwijzing niet gevonden in de map about: " + dir; return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true }); }
        catch (Exception ex) { StatusText = "Gebruiksaanwijzing niet geopend: " + ex.Message; }
    }

    private async void ShowAbout()
    {
        var ok = new Button { Content = T("Sluiten"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(20, 4) };
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 8, MaxWidth = 440 };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = T("Een emulator van de DAI Personal Computer (1978), de Belgische thuiscomputer met Intel 8080A."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = T("Deze applicatie is volledig met AI gegenereerd. Het project is begonnen met Copilot en daarna voortgezet met Claude van Anthropic."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(ok);
        var window = new Window { Title = T("Over DAI Emulator"), Content = panel, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ok.Click += (_, _) => window.Close();
        await window.ShowDialog(this);
    }

    private bool autoKeyboard = true;
    private readonly List<(bool Auto, string Name, MenuItem Item)> keyboardItems = new();
    private void MarkKeyboard()
    {
        foreach (var (auto, name, item) in keyboardItems) item.Header = (auto == autoKeyboard ? "\u25CF " : "    ") + T(name);
    }

    private void MarkPaddles()
    {
        foreach (var (mode, name, item) in paddleItems) item.Header = (mode == paddleInput.Mode ? "\u25CF " : "    ") + T(name);
    }

    private void MarkLanguage()
    {
        foreach (var (lang, name, item) in languageItems) item.Header = (lang == DaiText.Language ? "\u25CF " : "    ") + name;
    }

    /// <summary>The language was changed: every text is redone, also the ones that are already on the screen.</summary>
    private void ApplyLanguage()
    {
        relabelling = true;
        try
        {
            foreach (var relabel in relabels) relabel();
            MarkLanguage(); MarkKeyboard(); MarkPaddles();
            bool was = restoringSettings; restoringSettings = true;
            try { SetCpuSpeed(cpuSpeed); } finally { restoringSettings = was; }
            if (firmwareItems.Count > 0) MarkFirmware(firmwareSelected);
            status.Text = DaiText.Tr(statusSource);
        }
        finally { relabelling = false; }
    }
    private static string T(string nl) => DaiText.Tr(nl);
    private bool relabelling;
    private string statusSource = "";
    private string StatusText { set { statusSource = value; status.Text = DaiText.Tr(value); } }

    private static MenuItem AddMenu(Menu menu, string header)
    {
        var item = new MenuItem { Header = T(header), Focusable = false };
        relabels.Add(() => item.Header = T(header));
        menu.Items.Add(item); return item;
    }

    private static MenuItem AddItem(ItemsControl parent, string header, Action action)
    {
        var item = new MenuItem { Header = T(header), Focusable = false };
        relabels.Add(() => item.Header = T(header));
        item.Click += (_, _) => action();
        parent.Items.Add(item); return item;
    }

    private static MenuItem AddCheck(MenuItem parent, string header, bool isChecked, string tip)
    {
        // No native check glyph: Avalonia keeps the icon column reserved after unchecking, leaving blank space. A text mark never does.
        var item = new MenuItem { IsChecked = isChecked, Focusable = false };
        void Label() => item.Header = (item.IsChecked ? "\u2713 " : "    ") + T(header);
        Label();
        item.Click += (_, _) => item.IsChecked = !item.IsChecked;
        item.PropertyChanged += (_, e) => { if (e.Property == MenuItem.IsCheckedProperty) Label(); };
        item.SetValue(ToolTip.TipProperty, T(tip));
        relabels.Add(() => { Label(); item.SetValue(ToolTip.TipProperty, T(tip)); });
        parent.Items.Add(item); return item;
    }

    private MenuItem rewindButton = null!, startItem = null!, stopItem = null!, resetItem = null!, logItem = null!, machineHeader = null!;

    /// <summary>Rewind only makes sense when a tape (WAV) is loaded.</summary>
    private void UpdateRewindButton()
    {
        bool has = machine.Cassette.HasTape;
        if (rewindButton.IsEnabled != has) rewindButton.IsEnabled = has;
    }

    private readonly MenuItem[] ejectButtons = new MenuItem[2];

    /// <summary>A drive's eject button is only enabled when a disk is in it.</summary>
    private void UpdateEjectButtons()
    {
        for (int d = 0; d < 2; d++)
            if (ejectButtons[d] is { } b) { bool has = diskImages[d] is not null; if (b.IsEnabled != has) b.IsEnabled = has; }
    }

    private Button startButton = null!, stopButton = null!, resetButton = null!;
    private MenuItem saveTapeButton = null!;

    /// <summary>The save button is only enabled when a finished recording is waiting (and the tape motor is off).</summary>
    private void UpdateSaveButton()
    {
        bool ready = machine.Cassette.HasRecording && !machine.Cassette.MotorOn;
        if (saveTapeButton.IsEnabled != ready) saveTapeButton.IsEnabled = ready;
    }
    private MenuItem printerBox = null!;
    private PaperWindow? paperWindow;

    /// <summary>Opens the window with the paper of the virtual printer.</summary>
    private void ShowPaper()
    {
        if (paperWindow is not null) { paperWindow.Activate(); return; }
        paperWindow = new PaperWindow(machine.Printer, on => printerBox.IsChecked = on, async () => await SavePaperAsync(), async () => await PrintPaperAsync());
        paperWindow.Closed += (_, _) => paperWindow = null;
        paperWindow.Show(this);
    }

    private async Task SavePaperAsync()
    {
        try
        {
            if (machine.Printer.IsEmpty) { StatusText = "Er staat niets op het papier."; return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = T("Papier opslaan"), SuggestedFileName = "dai-papier.txt", DefaultExtension = "txt",
                FileTypeChoices = new[] { new FilePickerFileType(T("Tekstbestand")) { Patterns = Pat("txt") } } });
            if (file is null) return;
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(machine.Printer.Text.Replace("\f", "\n").Replace("\n", Environment.NewLine));
            await using var output = await file.OpenWriteAsync();
            output.SetLength(0);
            await output.WriteAsync(bytes);
            StatusText = $"Papier opgeslagen: {file.Name}";
        }
        catch (Exception ex) { StatusText = "Opslaan mislukt: " + ex.Message; }
    }

    private async Task PrintPaperAsync()
    {
        if (machine.Printer.IsEmpty) { StatusText = "Er staat niets op het papier."; return; }
        string? error = await PrinterService.PrintAsync(machine.Printer.Text, Settings().GetValueOrDefault("printerName"));
        StatusText = error is null ? "Naar de printer gestuurd." : "Afdrukken mislukt: " + error;
    }

    private LogWindow? logWindow;
    private bool lastCassetteMotor, lastDiskMotor;

    private void ToggleLog()
    {
        if (logWindow is not null) { logWindow.Activate(); return; }
        logWindow = new LogWindow(machine.Log);
        logWindow.Closed += (_, _) => logWindow = null;
        logWindow.Show(this);
    }

    /// <summary>The menu item "Log" turns red as soon as the log holds an error.</summary>
    private void UpdateLogButton()
    {
        // No errors: remove the local value so the theme colour applies (a local null makes the text invisible).
        // The Log item is inside the Machine menu, so with errors both turn red: the menu bar still shows that something went wrong.
        foreach (var item in new[] { logItem, machineHeader })
        {
            if (machine.Log.ErrorCount > 0) item.Foreground = Brushes.Red;
            else item.ClearValue(MenuItem.ForegroundProperty);
        }
    }

    /// <summary>Every status line is also written to the log; the wording decides the level.</summary>
    private void LogStatus(string text)
    {
        if (text.StartsWith("ROM-set geladen") || text == "Tekenset geladen." || text.StartsWith("Disk-firmware '") || text.StartsWith("Map ROMs:")
            || text == "ROM's worden herkend...") return;       // these have their own, more detailed log lines
        bool warn = text.StartsWith("Laad eerst") || text.Contains("niet getest") || text.Contains("kunnen niet bewaard");
        bool error = !warn && (text.Contains("niet geladen") || text.Contains("niet opgeslagen") || text.Contains("niet bewaard")
            || text.Contains("niet gelezen") || text.StartsWith("Uitvoering gestopt"));
        machine.Log.Add(error ? DaiLogLevel.Error : warn ? DaiLogLevel.Warning : DaiLogLevel.Info, "Emulator", text);
    }

    /// <summary>What the DAI is going to do at power-on, so the user sees at once whether the disk setup is complete.</summary>
    private void LogStartState()
    {
        var log = machine.Log;
        if (machine.DiskConnected)
        {
            var d0 = machine.Disk?.Drives[0].Image;
            if (d0 is null) log.Warn("Disk", "Diskdrive aangesloten, maar er zit geen diskette in drive 0: de DAI wacht op de drive.");
            else log.Info("Disk", $"Opstarten van diskette '{d0.Name}' ({(d0.IsMfm ? "MFM, 640K-type" : "FM, 160K-type")}).");
        }
        else log.Info("DAI", "Start zonder diskdrive (BASIC).");
    }

    /// <summary>Notes motor start/stop of the cassette and the drive.</summary>
    private void LogMotors()
    {
        bool c = machine.Cassette.MotorOn;
        if (c != lastCassetteMotor) { lastCassetteMotor = c; machine.Log.Detail("Cassette", c ? "Motor aan" : "Motor uit"); }
        bool d = machine.DiskConnected && machine.Disk is { MotorOn: true };
        if (d != lastDiskMotor) { lastDiskMotor = d; machine.Log.Detail("Disk", d ? "Motor aan" : "Motor uit"); }
    }

    private void UpdateButtons()
    {
        startButton.IsEnabled = !runTimer.IsEnabled;
        stopButton.IsEnabled = runTimer.IsEnabled;
        startItem.IsEnabled = startButton.IsEnabled; stopItem.IsEnabled = stopButton.IsEnabled;
        resetButton.IsEnabled = resetItem.IsEnabled = runTimer.IsEnabled;                  // Reset only makes sense while the DAI runs
        UpdateSaveButton();
        UpdateEjectButtons();
        UpdateRewindButton();
    }

    private void StartRun()
    {
        if (machine.Rom is null) { StatusText = "Laad eerst de ROM's."; return; }
        bootedWithoutDisk = machine.DiskConnected && machine.Disk is { } bootDisk && !bootDisk.Drives[0].Ready;
        runTimer.Start(); UpdateButtons();
        LogStartState();
        if (bootedWithoutDisk && diskSoundBox.IsChecked == true)
        {
            var clip = DriveErrorSound.Create();                         // once: the drive does not find a diskette
            cassetteSound.Play(clip, clip.Length, DaiSound.SampleRate);
        }
        StatusText = "Emulator loopt.";
    }

    private void ClearScreen()
    {
        Array.Fill(video.Pixels, unchecked((int)0xFF000000));
        Present();
    }

    /// <summary>Puts the pixels of the video on the screen: normal, or with dark lines between the lines (CRT).</summary>
    private void Present()
    {
        if (scanBox is not null && scanBox.IsChecked)
        {
            using var buffer = scanBitmap.Lock();
            for (int y = 0; y < DaiVideo.Height; y++)
            {
                Marshal.Copy(video.Pixels, y * DaiVideo.Width, buffer.Address + 2 * y * buffer.RowBytes, DaiVideo.Width);
                for (int x = 0; x < DaiVideo.Width; x++)
                {
                    uint c = unchecked((uint)video.Pixels[y * DaiVideo.Width + x]);
                    darkRow[x] = unchecked((int)(0xFF000000u | (((c >> 16 & 0xFF) * 45 / 100) << 16) | (((c >> 8 & 0xFF) * 45 / 100) << 8) | ((c & 0xFF) * 45 / 100)));
                }
                Marshal.Copy(darkRow, 0, buffer.Address + (2 * y + 1) * buffer.RowBytes, DaiVideo.Width);
            }
        }
        else
        {
            using var buffer = bitmap.Lock();
            for (int y = 0; y < DaiVideo.Height; y++)
                Marshal.Copy(video.Pixels, y * DaiVideo.Width, buffer.Address + y * buffer.RowBytes, DaiVideo.Width);
        }
        screen.InvalidateVisual();
    }

    private async Task OpenRomSetAsync()
    {
        StopRun();
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Selecteer de drie ROM-bestanden (volgorde maakt niet uit; BIN of Intel HEX)"), AllowMultiple = true });
            if (files.Count == 0) return;
            if (files.Count != 3) { StatusText = $"Selecteer precies drie ROM-bestanden (je koos er {files.Count})."; return; }
            var chips = new List<byte[]>();
            foreach (var file in files)
            {
                await using var input = await file.OpenReadAsync();
                using var buffer = new MemoryStream();
                await input.CopyToAsync(buffer);
                chips.Add(DaiRomSetLoader.Decode(buffer.ToArray()));
            }
            StatusText = await MountChipsAsync(files.Select(f => f.Name).ToList(), chips);
            ShowManualFirmware();
        }
        catch (Exception ex) { StatusText = "ROM-set niet geladen: " + ex.Message; }
    }

    /// <summary>Works out which chip is which, mounts the set and says what it did.</summary>
    private async Task<string> MountChipsAsync(IReadOnlyList<string> names, IReadOnlyList<byte[]> chips)
    {
        StatusText = "ROM's worden herkend...";
        var match = await Task.Run(() => DaiRomChips.Identify(chips));
        var rom = DaiRomChips.Assemble(match.Ic73, match.Ic71, match.Ic72);
        machine.MountRom(rom); DrawScreen();
        string setNames = string.Join(", ", names);
        if (match.Verified)
            LogRom("ROM-set", setNames, chips.Sum(c => c.Length), romSetNames, $" (IC73 = {names[match.Ic73Source]}, IC71 = {names[match.Ic71Source]}, IC72 = {names[match.Ic72Source]}; SHA256 {rom.Sha256[..12]})");
        else
            machine.Log.Warn("ROM", $"ROM-set ({romOrigin}): {setNames} is geladen, maar met geen enkele volgorde start de DAI op. Controleer de bestanden.");
        romSetNames = setNames;
        return (match.Verified
                ? "ROM-set geladen en herkend: "
                : "WAARSCHUWING: met geen enkele volgorde start de DAI op, de ROM's staan in de gekozen volgorde. ")
            + $"{names[match.Ic73Source]} = vast deel (IC73), {names[match.Ic71Source]} = bank 0/1 (IC71), "
            + $"{names[match.Ic72Source]} = bank 2/3 (IC72). SHA256: {rom.Sha256}";
    }

    private string romOrigin = "handmatig gekozen";
    private string? romSetNames, charRomName, diskFwName;

    private static string ShortHash(byte[] data) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..12].ToLowerInvariant();

    /// <summary>Writes a line to the log whenever a ROM is selected or loaded: which file, how big, where from, and what it replaces.</summary>
    private void LogRom(string kind, string name, int size, string? replaces, string extra = "")
    {
        string msg = $"{kind} geladen ({romOrigin}): {name}, {size} bytes{extra}.";
        if (replaces is not null && replaces != name) msg += $" Vervangt: {replaces}.";
        machine.Log.Info("ROM", msg);
    }

    private void StopRun()
    {
        runTimer.Stop(); cassetteSound.Silence();
        machine.Keyboard.ReleaseAll(); autoKeys.Clear();
        UpdateButtons();
        UpdateLeds(false);
    }

    private MenuItem fastBox = null!, soundBox = null!, diskBox = null!, apuBox = null!, sdBox = null!, memoBox = null!;
    private readonly CassetteSound cassetteSound = new();
    private readonly float[] audioBuffer = new float[8192];
    private readonly float[] daiAudio = new float[8192];
    private readonly DaiKeyboardTyper typer = new();
    private bool pasteKeyHeld;
    private int cpuSpeed = 1;
    private readonly List<(int Speed, MenuItem Item)> cpuItems = new();

    private void RunFrame()
    {
        paddleInput.Poll();
        debugger.Run(DaiClock.CyclesPerPalFrame);           // runs the CPU; does nothing while the debugger holds the machine
        if (debugger.Running) typer.Step(machine.Keyboard, machine);
    }

    // ---- debugger ----
    private DebuggerWindow? debuggerWindow;
    private static string DebuggerSessionFile => Path.Combine(SettingsDir, "debugger.txt");

    private void ToggleDebugger()
    {
        if (debuggerWindow is not null) { debuggerWindow.Activate(); return; }
        debuggerWindow = new DebuggerWindow(machine, debugger, debugCommands, DebuggerSessionFile, null);
        debuggerWindow.Closed += (_, _) => debuggerWindow = null;
        debuggerWindow.Show(this);
    }

    /// <summary>The debugger stopped the machine (breakpoint, watchpoint, error ...): the window opens by itself.</summary>
    private void OnDebuggerStopped(StopInfo info)
    {
        bool notable = info.Reason is StopReason.Breakpoint or StopReason.Watchpoint or StopReason.Error or StopReason.Halt or StopReason.Interrupt;
        if (!notable) return;                       // plain steps and user pauses come from the window itself
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            StatusText = info.Message.Length > 0 ? "Debugger: " + info.Message : "Debugger: gestopt.";
            if (debuggerWindow is null) ToggleDebugger(); else debuggerWindow.Activate();
        });
    }

    /// <summary>A debugger command wants the machine to run: the DAI is started when it was stopped.</summary>
    private void OnDebuggerRunRequested()
    {
        if (!runTimer.IsEnabled && machine.Rom is not null) StartRun();
    }

    /// <summary>Chooses the CPU speed (1x = the real DAI). Only the number of emulated frames per timer tick changes.</summary>
    private void SetCpuSpeed(int speed)
    {
        cpuSpeed = speed;
        foreach (var (sp, item) in cpuItems) item.Header = (sp == speed ? "\u25CF " : "    ") + (sp == 1 ? T("1x (standaard)") : sp + "x");
        if (speed > 1) cassetteSound.Silence();
        if (!restoringSettings && status is not null && machine.Rom is not null) StatusText = speed == 1 ? "CPU-snelheid: 1x (standaard)." : $"CPU-snelheid: {speed}x (zonder geluid).";
    }

    /// <summary>Types the text from the clipboard on the DAI keyboard.</summary>
    private async Task PasteTextAsync()
    {
        try
        {
            if (!runTimer.IsEnabled) { StatusText = "Start eerst de DAI om tekst te plakken."; return; }
            string? text = Clipboard is null ? null : await Clipboard.GetTextAsync();
            if (string.IsNullOrEmpty(text)) { StatusText = "Er staat geen tekst op het klembord."; return; }
            PasteText(text);
        }
        catch (Exception ex) { StatusText = "Plakken mislukt: " + ex.Message; }
    }

    /// <summary>Enters text on the DAI as if typed (fast through the firmware keyboard buffer).</summary>
    private void PasteText(string text)
    {
        try
        {
            machine.Keyboard.SetKey(5, 6, false);                       // Ctrl of the shortcut itself must not reach the DAI
            typer.Enqueue(machine.CanInjectKeys ? text : "1\r" + text);                                // "1" + Enter first: the first typed line is then a throw-away (found by testing: this keeps the real first line correct)
            machine.Log.Info("Toetsenbord", $"Tekst geplakt: {typer.Remaining} tekens worden getypt.");
        }
        catch (Exception ex) { StatusText = "Plakken mislukt: " + ex.Message; }
    }

    private bool lastDaiSilent = true;
    private readonly DaiDiskSound diskSound = new();
    private readonly DaiMdcrSound mdcrSound = new();
    private long lastSteps, lastTransfers;
    private MenuItem diskSoundBox = null!;
    private MenuItem daiSoundBox = null!;

    private void RunSlice()
    {
        try
        {
            var cassette = machine.Cassette;
            bool fast = fastBox.IsChecked == true;
            RunFrame();
            bool turbo = cpuSpeed > 1;
            bool pasting = typer.Busy;
            if (pasting)
            {
                // Pasted text: run frames for up to 25 ms of real time, so a listing is entered in moments (no sound).
                var pasteClock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 2000 && typer.Busy && pasteClock.ElapsedMilliseconds < 25; i++) RunFrame();
                turbo = true;
            }
            else if (turbo)
            {
                var turboClock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 1; i < cpuSpeed && turboClock.ElapsedMilliseconds < 30; i++) RunFrame();
            }
            bool diskBusy = fast && machine.Disk is { } disk && disk.Drives[0].Ready && (disk.Fdc.Busy || (machine.Cpu.PC >= 0xF800 && machine.Cpu.PC < 0xF900));
            if (fast && (cassette.MotorOn || diskBusy))
            {
                // Fast loading: keep running frames for up to 15 ms of real time while the motor runs.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 400 && (cassette.MotorOn || machine.Disk is { } d2 && d2.Drives[0].Ready && (d2.Fdc.Busy || (machine.Cpu.PC >= 0xF800 && machine.Cpu.PC < 0xF900))) && clock.ElapsedMilliseconds < 15; i++) RunFrame();
                cassette.DiscardAudio(); machine.Sound.TakeAudio(daiAudio);
                if (machine.Disk is { } d3) lastSteps = d3.TotalSteps;
                cassetteSound.Silence();
            }
            else if (turbo)
            {
                cassette.DiscardAudio(); machine.Sound.TakeAudio(daiAudio);       // no sound at a higher CPU speed
                if (machine.Disk is { } d4) { lastSteps = d4.TotalSteps; lastTransfers = d4.Fdc.Transfers; }
            }
            else
            {
                int n = cassette.TakeAudio(audioBuffer);
                int m = machine.Sound.TakeAudio(daiAudio);
                if (n > 0) { if (soundBox.IsChecked == true) cassetteSound.Play(audioBuffer, n, cassette.SampleRate); }
                else
                {
                    if (daiSoundBox.IsChecked != true) Array.Clear(daiAudio, 0, m);
                    bool diskActive = false;
                    if (machine.DiskConnected && machine.Disk is { } dk)
                    {
                        long total = dk.TotalSteps;
                        int steps = (int)Math.Min(total - lastSteps, 20); lastSteps = total;
                        if (diskSoundBox.IsChecked == true)
                        {
                            int count = m > 0 ? m : 882;
                            long xfers = dk.Fdc.Transfers;
                            int sectors = (int)Math.Min(xfers - lastTransfers, 12); lastTransfers = xfers;
                            diskSound.Mix(daiAudio, count, dk.MotorOn, steps, 1f, dk.Fdc.Busy, sectors);
                            m = count; diskActive = steps > 0 || sectors > 0 || dk.Fdc.Busy;
                        }
                    }
                    if (soundBox.IsChecked == true && machine.MemocomConnected && machine.Memocom.Rom is not null)
                    {
                        var mdrv = machine.Memocom.Drives[0];
                        if (mdrv.Moving || mdcrSound.Audible)
                        {
                            int count = m > 0 ? m : 882;
                            bool onData = false;
                            if (mdrv.Tape is { } mt)
                            {
                                int p0 = (int)mdrv.Position;
                                for (int k = 0; k < 120 && !onData; k += 6) { int q = mdrv.Forward ? p0 + k : p0 - k; if (q >= 0 && q < mt.Data.Length && mt.Data[q] != DaiMdcrTape.Gap) onData = true; }
                            }
                            if (m == 0) Array.Clear(daiAudio, 0, count);
                            mdcrSound.Mix(daiAudio, count, mdrv.Moving, !mdrv.Forward, onData, mdrv.Writing);
                            m = count; diskActive = true;
                        }
                    }
                    if (m > 0)
                    {
                        bool silent = !diskActive;
                        for (int i = 0; i < m && silent; i++) if (Math.Abs(daiAudio[i]) > 1e-4f) silent = false;
                        if (!silent || !lastDaiSilent) cassetteSound.Play(daiAudio, m, DaiSound.SampleRate);
                        lastDaiSilent = silent;
                    }
                }
            }
            DrawScreen();
            UpdateLeds();
            LogMotors();
            UpdateSaveButton();
            if (++diskCheckCounter >= 100) { diskCheckCounter = 0; if (machine.Disk is { Fdc.Busy: false }) SaveDirtyDisks(); if (!machine.Memocom.Drives.Any(x => x.Moving)) SaveDirtyMdcr(); }
        }
        catch (Exception ex)
        {
            StopRun();
            StatusText = "Uitvoering gestopt: " + ex.Message;
        }
    }

    private void OnDaiKey(KeyEventArgs e, bool down)
    {
        if (down && e.Key == Key.F12) { e.Handled = true; ToggleDebugger(); return; }
        if (down && e.Key == Key.V && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            e.Handled = true;
            if (!pasteKeyHeld && !typer.Busy) _ = PasteTextAsync();      // key repeat of a held Ctrl+V must not paste again
            pasteKeyHeld = true;
            return;
        }
        if (!down && e.Key == Key.V) pasteKeyHeld = false;
        // While text is being pasted, the physical keys are ignored: a held Ctrl (Windows repeats it) would change the case of the first line.
        if (down && typer.Busy) { e.Handled = true; return; }
        if (runTimer.IsEnabled && autoKeyboard && HandleAutoKey(e, down)) return;
        if (!runTimer.IsEnabled || !DaiKeys.TryMap(e.Key, out int row, out int column)) return;
        machine.Keyboard.SetKey(row, column, down);
        e.Handled = true;
    }

    // ---- Keyboard "Automatisch": the character that the PC key gives (in the layout of the PC) is looked up on the DAI keyboard ----

    private readonly Dictionary<PhysicalKey, (int Row, int Column, bool Shift)> autoKeys = new();
    private const int DaiShiftRow = 7, DaiShiftColumn = 6;
    private bool deadKeyTyped;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);

    /// <summary>True when this OEM key is a dead key in the current Windows layout; <paramref name="c"/> is its (unshifted) character.</summary>
    private static bool TryGetDeadKeyChar(Key key, out char c)
    {
        c = '\0';
        if (!OperatingSystem.IsWindows()) return false;
        uint vk = key switch
        {
            Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE,
            Key.OemQuestion => 0xBF, Key.OemTilde => 0xC0, Key.OemOpenBrackets => 0xDB, Key.OemPipe => 0xDC,
            Key.OemCloseBrackets => 0xDD, Key.OemQuotes => 0xDE, Key.Oem8 => 0xDF, Key.OemBackslash => 0xE2,
            _ => 0u };
        if (vk == 0) return false;
        try
        {
            uint r = MapVirtualKeyW(vk, 2);                         // MAPVK_VK_TO_CHAR: bit 31 is set for a dead key
            if ((r & 0x80000000u) == 0) return false;
            c = (char)(r & 0xFFFF);
            return c > ' ';
        }
        catch { return false; }
    }

    private void ClearAutoKeys()
    {
        foreach (var (row, column, _) in autoKeys.Values) machine.Keyboard.SetKey(row, column, false);
        autoKeys.Clear(); machine.Keyboard.SetKey(DaiShiftRow, DaiShiftColumn, false);
    }

    private void ApplyAutoShift() => machine.Keyboard.SetKey(DaiShiftRow, DaiShiftColumn, autoKeys.Values.Any(k => k.Shift));

    /// <summary>Handles a key press or release in automatic mode; false when the old (positional) handling must take over.</summary>
    private bool HandleAutoKey(KeyEventArgs e, bool down)
    {
        var physical = e.PhysicalKey;
        if (e.Key is Key.LeftShift or Key.RightShift) { e.Handled = true; return true; }       // the DAI shift follows from the character
        if (!down)
        {
            if (!autoKeys.Remove(physical, out var old)) return false;
            machine.Keyboard.SetKey(old.Row, old.Column, false); ApplyAutoShift();
            e.Handled = true; return true;
        }
        if (autoKeys.ContainsKey(physical)) { e.Handled = true; return true; }                  // key repeat
        bool pcShift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        string? symbol = e.KeySymbol;
        // Dead keys (^ on a Belgian/French keyboard): Windows gives no character until a second key is pressed. The DAI has a plain ^ key,
        // so the dead character is typed at once; the accented result of the next key is then reduced to its plain letter.
        if (string.IsNullOrEmpty(symbol) && TryGetDeadKeyChar(e.Key, out char dead))
        {
            if (!pcShift) { symbol = dead.ToString(); deadKeyTyped = true; }
            else { e.Handled = true; return true; }                      // shifted dead key (the diaeresis): not on the DAI
        }
        else if (deadKeyTyped && down)
        {
            deadKeyTyped = false;
            if (e.Key == Key.Space) { e.Handled = true; return true; }   // dead key + space = the character itself, already typed
            if (symbol is { Length: > 0 })
            {
                string d = symbol.Normalize(System.Text.NormalizationForm.FormD);
                symbol = symbol.Length == 1 && char.IsLetter(symbol[0]) ? d[..1] : symbol[^1..];   // ê -> e, "^1" -> 1
            }
        }
        if (symbol is { Length: 1 } && symbol[0] > ' ' && symbol[0] != '\u007f')
        {
            char c = symbol[0];
            int row, column; bool shift;
            if (char.IsLetter(c))
            {
                // the DAI shows capitals unshifted and lower case with shift: shift (not Caps Lock) decides, as on the real DAI
                if (c > 'z' || !DaiKeyboardTyper.TryLookup(char.ToUpperInvariant(c), out row, out column, out _)) { e.Handled = true; return true; }
                shift = pcShift;
            }
            else if (!DaiKeyboardTyper.TryLookup(c, out row, out column, out shift)) { e.Handled = true; return true; }   // the DAI does not have this character
            autoKeys[physical] = (row, column, shift);
            machine.Keyboard.SetKey(row, column, true); ApplyAutoShift();
            e.Handled = true; return true;
        }
        if (!DaiKeys.TryMap(e.Key, out int r, out int col)) return false;                        // Enter, arrows, Ctrl, Esc ... have no character
        autoKeys[physical] = (r, col, pcShift);
        machine.Keyboard.SetKey(r, col, true); ApplyAutoShift();
        e.Handled = true; return true;
    }

    private void DrawScreen()
    {
        video.Render(machine.Bus);
        Present();
    }

    private async Task LoadCassetteAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Kies een cassette-opname (WAV of DAI)"), AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType(T("Cassette (WAV, DAI)")) { Patterns = Pat("wav", "dai") },
                                         new FilePickerFileType(T("Geluidsbestand (WAV)")) { Patterns = Pat("wav") },
                                         new FilePickerFileType(T("DAI-tapebestand (DAI)")) { Patterns = Pat("dai") } } });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            bool isDai = files[0].Name.EndsWith(".dai", StringComparison.OrdinalIgnoreCase);
            byte[]? listing = null;
            DaiWav wav;
            if (isDai)
            {
                var data = buffer.ToArray();
                if (DaiTapeImage.IsPlainText(data)) listing = data;
                wav = listing is null ? DaiTapeImage.ToWav(data) : null!;      // a .dai file holds the bytes: the signal is made from them
            }
            else
            {
                wav = DaiWav.Parse(buffer.ToArray());
                listing = await Task.Run(() => DaiTapeImage.TryDecodePlainText(wav));      // a WAV that holds a text listing instead of a program
            }
            if (listing is not null)
            {
                // A text listing, not a tape: it is pasted into the DAI as typed text, but only when no LOAD is active.
                if (!runTimer.IsEnabled) { StatusText = $"'{files[0].Name}' is een tekstlisting. Start eerst de DAI om hem in te lezen."; return; }
                if (machine.Cassette.MotorOn) { StatusText = $"'{files[0].Name}' is een tekstlisting, maar de cassette draait (LOAD is bezig). Probeer opnieuw na het laden."; return; }
                if (typer.Busy) { StatusText = "Er wordt nog tekst ingelezen. Probeer zo opnieuw."; return; }
                PasteText(System.Text.Encoding.Latin1.GetString(listing));
                StatusText = $"'{files[0].Name}' is een tekstlisting en is ingelezen als getypte tekst (geen cassette).";
                return;
            }
            machine.Cassette.Insert(wav, files[0].Name);
            UpdateRewindButton();
            StatusText = $"Cassette '{files[0].Name}' geladen ({wav.Seconds:F0} s). Typ LOAD, druk op spatie, en daarna RUN.";
        }
        catch (Exception ex) { StatusText = "Cassette niet geladen: " + ex.Message; }
    }

    private async Task SaveCassetteAsync()
    {
        try
        {
            if (!machine.Cassette.HasRecording) { StatusText = "Er is niets opgenomen. Typ SAVE in de DAI en druk op spatie, sla daarna op."; return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = T("Cassette opslaan"), SuggestedFileName = "dai-cassette.wav", DefaultExtension = "wav",
                FileTypeChoices = new[] { new FilePickerFileType(T("Geluidsbestand (WAV)")) { Patterns = Pat("wav") },
                                          new FilePickerFileType(T("DAI-tapebestand (DAI)")) { Patterns = Pat("dai") } } });
            if (file is null) return;
            var bytes = machine.Cassette.RenderRecording();
            if (file.Name.EndsWith(".dai", StringComparison.OrdinalIgnoreCase)) bytes = DaiTapeImage.FromWav(DaiWav.Parse(bytes));
            await using var output = await file.OpenWriteAsync();
            output.SetLength(0);
            await output.WriteAsync(bytes);
            machine.Cassette.ClearRecording();
            UpdateSaveButton();
            StatusText = $"Cassette opgeslagen als '{file.Name}'.";
        }
        catch (Exception ex) { StatusText = "Cassette niet opgeslagen: " + ex.Message; }
    }

    private async Task OpenCharacterRomAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Selecteer de tekenset-ROM (BIN of Intel HEX)"), AllowMultiple = false });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            var charData = DaiRomSetLoader.Decode(buffer.ToArray(), 4096, allowPartial: true);
            video.LoadCharacterRom(charData);
            romOrigin = "handmatig gekozen";
            LogRom("Tekenset", files[0].Name, charData.Length, charRomName, $" (SHA256 {ShortHash(charData)})");
            charRomName = files[0].Name;
            if (machine.Rom is not null) DrawScreen();
            StatusText = ("Tekenset geladen.");
        }
        catch (Exception ex) { StatusText = ("Tekenset niet geladen: " + ex.Message); }
    }

    // ---- Diskettes -------------------------------------------------------------------------------------------

    private readonly DaiHfeImage?[] diskImages = new DaiHfeImage?[2];
    private readonly string?[] diskPaths = new string?[2];
    private long ledMdcrBits, lastNoTapeReads;
    private readonly MenuItem[] mdcrEject = new MenuItem[4];
    private readonly string?[] mdcrPaths = new string?[4];
    private int diskCheckCounter;

    // ---- SD-DOS (SD card on the X-bus) ---------------------------------------------------------------------------

    private static bool IsSdDosName(string name)
    {
        var n = name.ToLowerInvariant().Replace(" ", "").Replace("_", "-");
        return n.Contains("sd-dos") || n.Contains("sddos");
    }

    private string sdRomName = "";

    private IEnumerable<string> SdRomSearchFolders() =>
        new[] { romFolder }.Concat(RomFolderCandidates())
            .Where(d => d is { Length: > 0 } && Directory.Exists(d)).Select(d => d!).Distinct();

    /// <summary>Looks for the SD-DOS ROM (file name with sd-dos / sd_dos / sddos) in the ROMs folder and its subfolders.</summary>
    private void FindSdRomInRomFolders()
    {
        foreach (var dir in SdRomSearchFolders())
            foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (!IsSdDosName(Path.GetFileName(path))) continue;
                try
                {
                    var data = File.ReadAllBytes(path);
                    if (data.Length < 2048 || data.Length > 65536) continue;
                    if (AttachSdRom(data, path)) return;
                }
                catch (Exception ex) { machine.Log.Warn("SD-DOS", $"{path}: {ex.Message}"); }
            }
    }

    private bool AttachSdRom(byte[] image, string name)
    {
        try { machine.LoadSdRom(image); }
        catch (Exception ex) { machine.Log.Warn("SD-DOS", $"{name} overgeslagen: {ex.Message}"); return false; }
        sdRomName = name;
        machine.Log.Info("SD-DOS", $"SD-DOS-ROM geladen: {name} ({image.Length} bytes, SHA256 {ShortHash(image)})");
        return true;
    }

    private void EnsureSdFolder()
    {
        if (machine.Sd.Folder is { Length: > 0 } f && Directory.Exists(f)) return;
        foreach (var baseDir in new[] { AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
        {
            if (string.IsNullOrEmpty(baseDir)) continue;
            try
            {
                var dir = Path.Combine(baseDir, "SD-kaart");
                Directory.CreateDirectory(dir);
                machine.Sd.Folder = dir; SaveSetting("sdFolder", dir);
                machine.Log.Info("SD-DOS", "SD-kaart (map): " + dir);
                return;
            }
            catch (Exception ex) { machine.Log.Warn("SD-DOS", $"Map voor de SD-kaart niet aangemaakt in {baseDir}: {ex.Message}"); }
        }
    }

    private async Task LoadSdRomAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Kies de SD-DOS-ROM (EPROM van 2 KB, of een image van 64 KB met de code op F000)"), AllowMultiple = false });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            if (!AttachSdRom(buffer.ToArray(), files[0].Name)) { StatusText = "Dat bestand is geen SD-DOS-ROM (zie het logvenster)."; return; }
            var path = files[0].TryGetLocalPath();
            if (path is not null) SaveSetting("sdRom", path);
            StatusText = $"SD-DOS-ROM '{files[0].Name}' geladen. Zet 'SD-DOS aangesloten' aan en klik op Reset.";
        }
        catch (Exception ex) { StatusText = "SD-DOS-ROM niet geladen: " + ex.Message; }
    }

    private async Task ChooseSdFolderAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {
                Title = T("Kies de map die als SD-kaart dient (bestanden NAAM.BAS, NAAM.BIN, NAAM.TAB)"), AllowMultiple = false });
            if (folders.Count == 0) return;
            var path = folders[0].TryGetLocalPath();
            if (path is null) { StatusText = "Die map kan niet gebruikt worden."; return; }
            machine.Sd.Folder = path;
            SaveSetting("sdFolder", path);
            StatusText = "SD-kaart: " + path;
        }
        catch (Exception ex) { StatusText = "Map niet gekozen: " + ex.Message; }
    }

    private void OpenSdFolder()
    {
        try
        {
            EnsureSdFolder();
            if (machine.Sd.Folder is not { Length: > 0 } f) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = f, UseShellExecute = true });
        }
        catch (Exception ex) { StatusText = "Map niet geopend: " + ex.Message; }
    }

    /// <summary>Puts back the SD-DOS ROM, the SD card folder and the switch of the previous session.</summary>
    private void RestoreSdSettings()
    {
        restoringSettings = true;
        try
        {
            if (Settings().GetValueOrDefault("sdFolder") is { Length: > 0 } folder && Directory.Exists(folder)) machine.Sd.Folder = folder;
            if (machine.Sd.Rom is null) FindSdRomInRomFolders();
            if (machine.Sd.Rom is null && Settings().GetValueOrDefault("sdRom") is { Length: > 0 } rom && File.Exists(rom))
            {
                try { AttachSdRom(File.ReadAllBytes(rom), rom); }
                catch (Exception ex) { machine.Log.Warn("SD-DOS", "SD-DOS-ROM van vorige sessie niet geladen: " + ex.Message); }
            }
            if (Settings().GetValueOrDefault("sdConnected") == "1" && diskBox.IsChecked != true)
            {
                if (machine.Sd.Rom is null) machine.Log.Warn("SD-DOS", "SD-DOS was aangesloten in de vorige sessie, maar er is geen SD-DOS-ROM geladen.");
                else sdBox.IsChecked = true;
            }
        }
        finally { restoringSettings = false; }
    }

    // ---- Memocom MDCR-D (mini cassette recorder on the X-bus / DCE bus) ---------------------------------------------

    private static bool IsMemocomName(string name) => name.ToLowerInvariant().Replace(" ", "").Replace("_", "-").Contains("memocom");

    private void FindMemocomRomInRomFolders()
    {
        foreach (var dir in SdRomSearchFolders())
            foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (!IsMemocomName(Path.GetFileName(path))) continue;
                try
                {
                    var data = File.ReadAllBytes(path);
                    if (data.Length < 2048 || data.Length > 65536) continue;
                    if (AttachMemocomRom(data, path)) return;
                }
                catch (Exception ex) { machine.Log.Warn("Memocom", $"{path}: {ex.Message}"); }
            }
    }

    private bool AttachMemocomRom(byte[] image, string name)
    {
        try
        {
            if (name.EndsWith(".hex", StringComparison.OrdinalIgnoreCase))
            {
                try { image = DaiRomSetLoader.Decode(image, 2048, true); } catch (FormatException) { }
            }
            machine.LoadMemocomRom(image);
        }
        catch (Exception ex) { machine.Log.Warn("Memocom", $"{name} overgeslagen: {ex.Message}"); return false; }
        machine.Log.Info("Memocom", $"Memocom-ROM geladen: {name} ({image.Length} bytes, SHA256 {ShortHash(image)})");
        return true;
    }

    private async Task LoadMemocomRomAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Kies de Memocom-ROM (EPROM van 2 KB, BIN of HEX)"), AllowMultiple = false });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            if (!AttachMemocomRom(buffer.ToArray(), files[0].Name)) { StatusText = "Dat bestand is geen Memocom-ROM (zie het logvenster)."; return; }
            var path = files[0].TryGetLocalPath();
            if (path is not null) SaveSetting("memocomRom", path);
            StatusText = $"Memocom-ROM '{files[0].Name}' geladen. Zet 'Memocom aangesloten' aan en klik op Reset.";
        }
        catch (Exception ex) { StatusText = "Memocom-ROM niet geladen: " + ex.Message; }
    }

    private void RestoreMemocomSettings()
    {
        restoringSettings = true;
        try
        {
            if (machine.Memocom.Rom is null) FindMemocomRomInRomFolders();
            if (machine.Memocom.Rom is null && Settings().GetValueOrDefault("memocomRom") is { Length: > 0 } rom && File.Exists(rom))
            {
                try { AttachMemocomRom(File.ReadAllBytes(rom), rom); }
                catch (Exception ex) { machine.Log.Warn("Memocom", "Memocom-ROM van vorige sessie niet geladen: " + ex.Message); }
            }
            if (Settings().GetValueOrDefault("memocomTape") is { Length: > 0 } tapePath && machine.Memocom.Drives[0].Tape is null)
            {
                if (!File.Exists(tapePath)) machine.Log.Warn("Memocom", $"De tape van de vorige sessie is niet gevonden: {tapePath}");
                else
                {
                    try
                    {
                        using var input = File.OpenRead(tapePath);
                        var tape = DaiMdcrTape.Load(input); tape.Path = tapePath;
                        InsertMdcrTape(0, tape, tapePath);
                        machine.Log.Info("Memocom", $"Tape van de vorige sessie geladen: {tapePath}");
                    }
                    catch (Exception ex) { machine.Log.Warn("Memocom", $"Tape van de vorige sessie niet geladen: {ex.Message}"); }
                }
            }
            if (Settings().GetValueOrDefault("memocomConnected") == "1" && diskBox.IsChecked != true && sdBox.IsChecked != true)
            {
                if (machine.Memocom.Rom is null) machine.Log.Warn("Memocom", "Memocom was aangesloten in de vorige sessie, maar er is geen Memocom-ROM geladen.");
                else memoBox.IsChecked = true;
            }
        }
        finally { restoringSettings = false; }
    }

    private void InsertMdcrTape(int drive, DaiMdcrTape tape, string? path)
    {
        SaveDirtyMdcr();
        machine.Memocom.Drives[drive].Insert(tape);
        mdcrPaths[drive] = path;
        mdcrEject[drive].IsEnabled = true;
        if (drive == 0) SaveSetting("memocomTape", path ?? "");      // an unsaved new tape cannot be remembered
    }

    private async Task LoadMdcrTapeAsync(int drive)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Kies een Memocom-tape (.mdcr)"), AllowMultiple = false });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            buffer.Position = 0;
            var tape = DaiMdcrTape.Load(buffer);
            var path = files[0].TryGetLocalPath();
            tape.Path = path;
            InsertMdcrTape(drive, tape, path);
            StatusText = $"Tape '{files[0].Name}' in recorder {drive}.";
        }
        catch (Exception ex) { StatusText = "Tape niet geladen: " + ex.Message; }
    }

    private void NewMdcrTape(int drive)
    {
        var tape = new DaiMdcrTape { Dirty = true };
        InsertMdcrTape(drive, tape, null);
        StatusText = $"Lege tape in recorder {drive}. Gebruik 'Tape opslaan als...' om hem te bewaren.";
    }

    private async Task SaveMdcrTapeAsAsync(int drive)
    {
        var tape = machine.Memocom.Drives[drive].Tape;
        if (tape is null) { StatusText = $"Recorder {drive} is leeg."; return; }
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = T("Tape opslaan"), SuggestedFileName = "tape" + drive + ".mdcr", DefaultExtension = "mdcr" });
            if (file is null) return;
            await using (var output = await file.OpenWriteAsync()) { output.SetLength(0); tape.Save(output); }
            tape.Path = file.TryGetLocalPath(); tape.Dirty = false; mdcrPaths[drive] = tape.Path;
            if (drive == 0) SaveSetting("memocomTape", tape.Path ?? "");
            StatusText = $"Tape opgeslagen: {file.Name}.";
        }
        catch (Exception ex) { StatusText = "Tape niet opgeslagen: " + ex.Message; }
    }

    private void EjectMdcrTape(int drive)
    {
        SaveDirtyMdcr();
        machine.Memocom.Drives[drive].Eject();
        mdcrPaths[drive] = null;
        mdcrEject[drive].IsEnabled = false;
        if (drive == 0) SaveSetting("memocomTape", "");
        StatusText = $"Recorder {drive} leeg.";
    }

    /// <summary>Writes changed tapes back to their .mdcr file (tapes without a file stay in memory until saved with 'opslaan als').</summary>
    private void SaveDirtyMdcr()
    {
        for (int d = 0; d < 4; d++)
        {
            var tape = machine.Memocom.Drives[d].Tape;
            if (tape is null || !tape.Dirty || mdcrPaths[d] is not { } path) continue;
            try
            {
                using (var output = File.Create(path)) tape.Save(output);
                tape.Dirty = false;
                StatusText = $"Tape in recorder {d} bewaard ('{Path.GetFileName(path)}').";
            }
            catch (Exception ex) { StatusText = $"Tape in recorder {d} niet bewaard: " + ex.Message; }
        }
    }

    private static bool IsDiskFirmwareName(string name)
    {
        var n = name.ToLowerInvariant();
        return n.Contains("disk") || n.Contains("drive") || n.Contains("sdos") || n.Contains("floppy");
    }

    private void AttachDiskFirmware(byte[] firmware, string name)
    {
        var board = machine.AttachDisk(firmware);
        string type = firmware.Length > 4096 ? "8 KB, SDOS 3.0: zoekt '$BOOT', bedoeld voor het 320K-model" : "4 KB, SDOS 80: voor 160K- (FM) en 640K-schijven (MFM)";
        LogRom("Disk-firmware", name, firmware.Length, diskFwName, $" ({type}; SHA256 {ShortHash(firmware)})");
        if (machine.DiskFirmwareNote is { } note) machine.Log.Warn("ROM", note);
        diskFwName = name;
        for (int d = 0; d < 2; d++)
            if (diskImages[d] is { } image) board.Drives[d].Insert(image, image.Name);
    }

    private async Task LoadDiskFirmwareAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = T("Kies de firmware-ROM van de diskdrive (4 KB of 8 KB)"), AllowMultiple = false });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            romOrigin = "handmatig gekozen";
            AttachDiskFirmware(buffer.ToArray(), files[0].Name);
            StatusText = $"Disk-firmware '{files[0].Name}' geladen. " + (machine.DiskFirmwareNote ?? "Klik op Reset om op te starten van diskette.");
        }
        catch (Exception ex) { StatusText = "Disk-firmware niet geladen: " + ex.Message; }
    }

    private async Task LoadDiskImageAsync(int drive)
    {
        try
        {
            SaveDirtyDisks();
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = DaiText.Tr($"Kies een diskimage voor drive {drive} (HFE)"), AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType(T("HFE-diskimage")) { Patterns = Pat("hfe") } } });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            var image = DaiHfeImage.Parse(buffer.ToArray());
            image.Name = files[0].Name;
            diskImages[drive] = image;
            diskPaths[drive] = files[0].TryGetLocalPath();
            SaveSetting($"disk{drive}", diskPaths[drive]);
            UpdateEjectButtons();
            machine.Disk?.Drives[drive].Insert(image, image.Name);
            StatusText = $"Diskette '{files[0].Name}' in drive {drive}. "
                + (machine.Disk is null ? "Laad ook de disk-firmware." : "Klik op Reset om op te starten van diskette (drive 0).")
                + (diskPaths[drive] is null ? " (Wijzigingen kunnen niet bewaard worden: geen lokaal pad.)" : "");
        }
        catch (Exception ex) { StatusText = "Diskimage niet geladen: " + ex.Message; }
    }

    private async Task EjectDiskAsync(int drive)
    {
        SaveDirtyDisks();
        diskImages[drive] = null; diskPaths[drive] = null;
        SaveSetting($"disk{drive}", null);
        UpdateEjectButtons();
        machine.Disk?.Drives[drive].Eject();
        StatusText = $"Drive {drive} leeg.";
        await Task.CompletedTask;
    }

    /// <summary>Writes changed disk images back to their file; the first time a .bak copy of the original is kept.</summary>
    private void SaveDirtyDisks()
    {
        for (int d = 0; d < 2; d++)
        {
            var image = diskImages[d];
            if (image is null || !image.Dirty || diskPaths[d] is not { } path) continue;
            try
            {
                var backup = path + ".bak";
                if (!File.Exists(backup)) File.Copy(path, backup);
                File.WriteAllBytes(path, image.ToBytes());
                image.ClearDirty();
                StatusText = $"Diskette in drive {d} bewaard ('{Path.GetFileName(path)}'; origineel als .bak).";
            }
            catch (Exception ex) { StatusText = $"Diskette in drive {d} niet bewaard: " + ex.Message; }
        }
    }
}
