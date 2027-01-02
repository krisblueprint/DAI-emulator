using System.Text.RegularExpressions;

namespace DAI.Emulator.Core;

public enum DaiLanguage { English, Dutch, French }

/// <summary>The texts of the application. The program text itself is written in Dutch; <see cref="Tr"/> turns such a Dutch text into the
/// chosen language. A text with {0}, {1} ... stands for a message with variable parts (names, numbers): they are kept and translated in turn.
/// Dutch is the key, so an untranslated text simply stays Dutch.</summary>
public static class DaiText
{
    private static DaiLanguage language = DaiLanguage.English;
    public static event Action? LanguageChanged;
    public static DaiLanguage Language
    {
        get => language;
        set { if (language == value) return; language = value; LanguageChanged?.Invoke(); }
    }

    public static string Code(DaiLanguage l) => l switch { DaiLanguage.Dutch => "nl", DaiLanguage.French => "fr", _ => "en" };
    public static DaiLanguage FromCode(string? code) => code?.Trim().ToLowerInvariant() switch { "nl" => DaiLanguage.Dutch, "fr" => DaiLanguage.French, _ => DaiLanguage.English };

    private sealed record Entry(string Dutch, string English, string French);
    private sealed record Pattern(Regex Rx, Entry Entry, int Weight);

    private static readonly Dictionary<string, Entry> exact = new();
    private static readonly List<Pattern> patterns = new();

    private static void E(string nl, string en, string fr)
    {
        var entry = new Entry(nl, en, fr);
        if (!nl.Contains('{')) { exact[nl] = entry; return; }
        var rx = "^" + Regex.Replace(Regex.Escape(nl), @"\\\{(\d)\}", m => $"(?<g{m.Groups[1].Value}>.*?)") + "$";
        patterns.Add(new Pattern(new Regex(rx, RegexOptions.Singleline | RegexOptions.CultureInvariant), entry, Regex.Replace(nl, @"\{\d\}", "").Length));
    }

    /// <summary>Translates a Dutch source text into the current language.</summary>
    public static string Tr(string nl) => Tr(nl, language);

    public static string Tr(string nl, DaiLanguage target)
    {
        if (string.IsNullOrEmpty(nl) || target == DaiLanguage.Dutch) return nl;
        EnsureLoaded();
        if (exact.TryGetValue(nl, out var e)) return target == DaiLanguage.English ? e.English : e.French;
        foreach (var p in patterns)
        {
            var m = p.Rx.Match(nl);
            if (!m.Success) continue;
            string template = target == DaiLanguage.English ? p.Entry.English : p.Entry.French;
            return Regex.Replace(template, @"\{(\d)\}", g => Tr(m.Groups["g" + g.Groups[1].Value].Value, target));
        }
        // several parts ("a; b") or several sentences: translate each one
        int semi = nl.IndexOf("; ", StringComparison.Ordinal);
        if (semi > 0 && semi < nl.Length - 2)
        {
            string a = nl[..semi], b = nl[(semi + 2)..];
            string ta = Tr(a, target), tb = Tr(b, target);
            if (ta != a || tb != b) return ta + "; " + tb;
        }
        int cut = nl.IndexOf(". ", StringComparison.Ordinal);
        if (cut > 0 && cut < nl.Length - 2)
        {
            string a = nl[..(cut + 1)], b = nl[(cut + 2)..];
            string ta = Tr(a, target), tb = Tr(b, target);
            if (ta != a || tb != b) return ta + " " + tb;
        }
        return nl;
    }

    public static string Format(string nl, params object[] args) => Tr(string.Format(nl, args));

    private static bool loaded;
    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        Load();
        patterns.Sort((a, b) => b.Weight.CompareTo(a.Weight));
    }

    /// <summary>All Dutch source texts that have a translation (for the check that no text was forgotten).</summary>
    public static IEnumerable<string> Keys() { EnsureLoaded(); return exact.Keys.Concat(patterns.Select(p => p.Entry.Dutch)); }

    private static void Load()
    {
        // ---- menus, buttons, LEDs ----
        E("Start", "Start", "Démarrer");
        E("Stop", "Stop", "Arrêter");
        E("Reset", "Reset", "Réinitialiser");
        E("Machine", "Machine", "Machine");
        E("Cassette", "Cassette", "Cassette");
        E("Disk", "Disk", "Disque");
        E("Disk {0}", "Disk {0}", "Disque {0}");
        E("SD-DOS", "SD-DOS", "SD-DOS");
        E("Opties", "Options", "Options");
        E("CPU", "CPU", "CPU");
        E("ROM's", "ROMs", "ROM");
        E("Log", "Log", "Journal");
        E("Taal", "Language", "Langue");
        E("CRT-rasterlijnen", "CRT scan lines", "Lignes de balayage CRT");
        E("Toont de donkere lijnen tussen de beeldlijnen van een beeldbuis. Alleen het uiterlijk verandert.", "Shows the dark lines between the picture lines of a picture tube. Only the looks change.", "Affiche les lignes sombres entre les lignes d'image d'un tube cathodique. Seul l'aspect change.");
        E("Over", "About", "À propos");
        E("Sluiten", "Close", "Fermer");
        E("Gebruiksaanwijzing", "User guide", "Mode d'emploi");
        E("Gebruiksaanwijzing niet gevonden in de map about: {0}", "User guide not found in the about folder: {0}", "Mode d'emploi introuvable dans le dossier about : {0}");
        E("Gebruiksaanwijzing niet geopend: {0}", "User guide not opened: {0}", "Mode d'emploi non ouvert : {0}");
        E("Over DAI Emulator", "About DAI Emulator", "À propos de DAI Emulator");
        E("Een emulator van de DAI Personal Computer (1978), de Belgische thuiscomputer met Intel 8080A.", "An emulator of the DAI Personal Computer (1978), the Belgian home computer with the Intel 8080A.", "Un émulateur du DAI Personal Computer (1978), l'ordinateur personnel belge à base d'Intel 8080A.");
        E("Deze applicatie is volledig met AI gegenereerd. Het project is begonnen met Copilot en daarna voortgezet met Claude van Anthropic.", "This application was generated entirely with AI. The project was started with Copilot and then continued with Claude from Anthropic.", "Cette application a été entièrement générée par IA. Le projet a débuté avec Copilot puis s'est poursuivi avec Claude d'Anthropic.");
        E("Automatisch", "Automatic", "Automatique");
        E("DAI", "DAI", "DAI");
        E("Automatisch: de toets geeft het teken dat erop staat, ongeacht de indeling van je toetsenbord (AZERTY, QWERTY, QWERTZ ...). DAI: de toetsen liggen vast zoals op het DAI-toetsenbord (QWERTY-plaats).",
          "Automatic: a key gives the character printed on it, whatever your keyboard layout (AZERTY, QWERTY, QWERTZ ...). DAI: the keys are fixed as on the DAI keyboard (QWERTY positions).",
          "Automatique : une touche donne le caractère qui y est imprimé, quelle que soit la disposition de votre clavier (AZERTY, QWERTY, QWERTZ ...). DAI : les touches sont fixes comme sur le clavier du DAI (positions QWERTY).");
        E("Firmware", "Firmware", "Firmware");
        E("(handmatig)", "(manual)", "(manuel)");
        E("Tekst plakken (Ctrl+V)", "Paste text (Ctrl+V)", "Coller du texte (Ctrl+V)");
        E("Laden (WAV of DAI)...", "Load (WAV or DAI)...", "Charger (WAV ou DAI)...");
        E("Terugspoelen", "Rewind", "Rembobiner");
        E("Opslaan (WAV of DAI)...", "Save (WAV or DAI)...", "Enregistrer (WAV ou DAI)...");
        E("Beschikbaar zodra de DAI iets op cassette heeft opgenomen (SAVE) en de cassettemotor stilstaat.",
          "Available as soon as the DAI has recorded something on cassette (SAVE) and the cassette motor has stopped.",
          "Disponible dès que le DAI a enregistré quelque chose sur cassette (SAVE) et que le moteur de la cassette est arrêté.");
        E("Diskdrive aangesloten", "Disk drive connected", "Lecteur de disquettes connecté");
        E("Schakelaar voor de diskdrive. Klik daarna op Reset (of Stop en Start) om opnieuw op te starten.",
          "Switch for the disk drive. Then click Reset (or Stop and Start) to restart.",
          "Interrupteur du lecteur de disquettes. Cliquez ensuite sur Réinitialiser (ou Arrêter puis Démarrer) pour redémarrer.");
        E("Disk {0} laden (HFE)...", "Load disk {0} (HFE)...", "Charger le disque {0} (HFE)...");
        E("Disk {0} uitwerpen", "Eject disk {0}", "Éjecter le disque {0}");
        E("SD-DOS aangesloten", "SD-DOS connected", "SD-DOS connecté");
        E("SD-kaartinterface op de X-bus (Arduino + SD-DOS-ROM op F000). Kan niet tegelijk met de diskdrive. Klik daarna op Reset om opnieuw op te starten.",
          "SD card interface on the X-bus (Arduino + SD-DOS ROM at F000). Cannot be used together with the disk drive. Then click Reset to restart.",
          "Interface carte SD sur le bus X (Arduino + ROM SD-DOS en F000). Ne peut pas être utilisée avec le lecteur de disquettes. Cliquez ensuite sur Réinitialiser pour redémarrer.");
        E("SD-kaart (map) kiezen...", "Choose SD card (folder)...", "Choisir la carte SD (dossier)...");
        E("SD-kaart (map) openen", "Open SD card (folder)", "Ouvrir la carte SD (dossier)");
        E("Snel laden (cassette en disk)", "Fast loading (cassette and disk)", "Chargement rapide (cassette et disque)");
        E("Laat de emulator zo snel mogelijk draaien zolang de cassettemotor loopt of de diskdrive bezig is.",
          "Runs the emulator as fast as possible while the cassette motor runs or the disk drive is busy.",
          "Fait tourner l'émulateur le plus vite possible tant que le moteur de la cassette tourne ou que le lecteur est occupé.");
        E("AM9511 rekenprocessor", "AM9511 maths processor", "Processeur arithmétique AM9511");
        E("De optionele AM9511 rekenchip (FB00-FB03). BASIC gebruikt hem voor kommagetallen. Klik daarna op Reset om opnieuw op te starten.",
          "The optional AM9511 maths chip (FB00-FB03). BASIC uses it for floating point numbers. Then click Reset to restart.",
          "La puce arithmétique optionnelle AM9511 (FB00-FB03). BASIC l'utilise pour les nombres à virgule. Cliquez ensuite sur Réinitialiser pour redémarrer.");
        E("DAI-geluid", "DAI sound", "Son du DAI");
        E("Het geluid van de DAI zelf (SOUND, piepjes). Het cassettegeluid heeft voorrang tijdens het laden.",
          "The sound of the DAI itself (SOUND, beeps). Cassette sound takes priority while loading.",
          "Le son du DAI lui-même (SOUND, bips). Le son de la cassette est prioritaire pendant le chargement.");
        E("Diskettegeluid", "Disk sound", "Son des disquettes");
        E("Het getik van de diskdrive tijdens het laden: kopstappen en sectoren (gesynthetiseerd, zonder motorgeluid).",
          "The clicking of the disk drive while loading: head steps and sectors (synthesised, without motor noise).",
          "Le cliquetis du lecteur pendant le chargement : pas de tête et secteurs (synthétisé, sans bruit de moteur).");
        E("Cassettegeluid", "Cassette sound", "Son de la cassette");
        E("Speelt het cassettesignaal af tijdens het laden (niet bij snel laden). Ook het motor- en datageluid van de Memocom-recorder.",
          "Plays the cassette signal while loading (not with fast loading). Also the motor and data sound of the Memocom recorder.",
          "Joue le signal de la cassette pendant le chargement (pas en chargement rapide). Aussi le bruit du moteur et des données de l'enregistreur Memocom.");
        E("Laad ROM-set (BIN/HEX)...", "Load ROM set (BIN/HEX)...", "Charger le jeu de ROM (BIN/HEX)...");
        E("Laad tekenset...", "Load character set...", "Charger le jeu de caractères...");
        E("Laad disk-firmware...", "Load disk firmware...", "Charger le firmware du lecteur...");
        E("Laad SD-DOS-ROM...", "Load SD-DOS ROM...", "Charger la ROM SD-DOS...");
        E("1x (standaard)", "1x (standard)", "1x (standard)");
        E("Details (elke sector/stap)", "Details (every sector/step)", "Détails (chaque secteur/pas)");
        E("Automatisch scrollen", "Scroll automatically", "Défilement automatique");
        E("Wissen", "Clear", "Effacer");
        E("Kopieer alles", "Copy all", "Tout copier");
        E("DAI Emulator - Log", "DAI Emulator - Log", "DAI Emulator - Journal");
        E("FOUT ", "ERROR", "ERREUR");
        E("LET OP", "WARN ", "ATTN ");
        E("Alles in orde.", "All is well.", "Tout est en ordre.");
        E("{0} fout(en), {1} waarschuwing(en)", "{0} error(s), {1} warning(s)", "{0} erreur(s), {1} avertissement(s)");

        // ---- file dialogs ----
        E("Selecteer de drie ROM-bestanden (volgorde maakt niet uit; BIN of Intel HEX)", "Select the three ROM files (any order; BIN or Intel HEX)", "Sélectionnez les trois fichiers ROM (ordre indifférent ; BIN ou Intel HEX)");
        E("Kies een cassette-opname (WAV of DAI)", "Choose a cassette recording (WAV or DAI)", "Choisissez un enregistrement de cassette (WAV ou DAI)");
        E("Cassette (WAV, DAI)", "Cassette (WAV, DAI)", "Cassette (WAV, DAI)");
        E("Geluidsbestand (WAV)", "Sound file (WAV)", "Fichier son (WAV)");
        E("DAI-tapebestand (DAI)", "DAI tape file (DAI)", "Fichier de bande DAI (DAI)");
        E("Cassette opslaan", "Save cassette", "Enregistrer la cassette");
        E("Selecteer de tekenset-ROM (BIN of Intel HEX)", "Select the character set ROM (BIN or Intel HEX)", "Sélectionnez la ROM du jeu de caractères (BIN ou Intel HEX)");
        E("Kies de SD-DOS-ROM (EPROM van 2 KB, of een image van 64 KB met de code op F000)", "Choose the SD-DOS ROM (2 KB EPROM, or a 64 KB image with the code at F000)", "Choisissez la ROM SD-DOS (EPROM de 2 Ko, ou image de 64 Ko avec le code en F000)");
        E("Kies de map die als SD-kaart dient (bestanden NAAM.BAS, NAAM.BIN, NAAM.TAB)", "Choose the folder that serves as the SD card (files NAME.BAS, NAME.BIN, NAME.TAB)", "Choisissez le dossier qui sert de carte SD (fichiers NOM.BAS, NOM.BIN, NOM.TAB)");
        E("Kies de firmware-ROM van de diskdrive (4 KB of 8 KB)", "Choose the disk drive firmware ROM (4 KB or 8 KB)", "Choisissez la ROM du firmware du lecteur (4 Ko ou 8 Ko)");
        E("Kies een diskimage voor drive {0} (HFE)", "Choose a disk image for drive {0} (HFE)", "Choisissez une image de disque pour le lecteur {0} (HFE)");
        E("HFE-diskimage", "HFE disk image", "Image de disque HFE");

        // ---- status line ----
        E("Gestopt. Klik op Start om opnieuw op te starten.", "Stopped. Click Start to restart.", "Arrêté. Cliquez sur Démarrer pour redémarrer.");
        E("Laad eerst de ROM's.", "Load the ROMs first.", "Chargez d'abord les ROM.");
        E("Machine gereset. Klik op Start om op te starten.", "Machine reset. Click Start to start.", "Machine réinitialisée. Cliquez sur Démarrer pour démarrer.");
        E("Cassette teruggespoeld.", "Cassette rewound.", "Cassette rembobinée.");
        E("AM9511 aangesloten. Klik op Reset om op te starten.", "AM9511 connected. Click Reset to restart.", "AM9511 connecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("AM9511 losgekoppeld. Klik op Reset om op te starten.", "AM9511 disconnected. Click Reset to restart.", "AM9511 déconnecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Laad eerst de disk-firmware.", "Load the disk firmware first.", "Chargez d'abord le firmware du lecteur.");
        E("Diskdrive aangesloten. Klik op Reset om op te starten.", "Disk drive connected. Click Reset to restart.", "Lecteur de disquettes connecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Diskdrive losgekoppeld. Klik op Reset om op te starten.", "Disk drive disconnected. Click Reset to restart.", "Lecteur de disquettes déconnecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Geen SD-DOS-ROM gevonden in de map ROMs. Laad hem via het menu ROM's > Laad SD-DOS-ROM...", "No SD-DOS ROM found in the ROMs folder. Load it with the menu ROMs > Load SD-DOS ROM...", "Aucune ROM SD-DOS trouvée dans le dossier ROMs. Chargez-la via le menu ROM > Charger la ROM SD-DOS...");
        E("Geen SD-DOS-ROM gevonden (gezocht in: {0})", "No SD-DOS ROM found (searched in: {0})", "Aucune ROM SD-DOS trouvée (recherche dans : {0})");
        E("SD-DOS aangesloten (kaart = map {0}). Klik op Reset om op te starten.", "SD-DOS connected (card = folder {0}). Click Reset to restart.", "SD-DOS connecté (carte = dossier {0}). Cliquez sur Réinitialiser pour redémarrer.");
        E("SD-DOS losgekoppeld. Klik op Reset om op te starten.", "SD-DOS disconnected. Click Reset to restart.", "SD-DOS déconnecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Laad de ROM-set en de tekenset.", "Load the ROM set and the character set.", "Chargez le jeu de ROM et le jeu de caractères.");
        E("Emulator loopt.", "Emulator running.", "Émulateur en marche.");
        E("Map ROMs niet gelezen: {0}", "ROMs folder not read: {0}", "Dossier ROMs non lu : {0}");
        E("Map ROMs: {0}", "ROMs folder: {0}", "Dossier ROMs : {0}");
        E("Firmware niet geladen: {0}", "Firmware not loaded: {0}", "Firmware non chargé : {0}");
        E("Selecteer precies drie ROM-bestanden (je koos er {0}).", "Select exactly three ROM files (you chose {0}).", "Sélectionnez exactement trois fichiers ROM (vous en avez choisi {0}).");
        E("ROM-set niet geladen: {0}", "ROM set not loaded: {0}", "Jeu de ROM non chargé : {0}");
        E("ROM's worden herkend...", "Recognising the ROMs...", "Reconnaissance des ROM...");
        E("ROM-set geladen en herkend: {0} = vast deel (IC73), {1} = bank 0/1 (IC71), {2} = bank 2/3 (IC72). SHA256: {3}",
          "ROM set loaded and recognised: {0} = fixed part (IC73), {1} = bank 0/1 (IC71), {2} = bank 2/3 (IC72). SHA256: {3}",
          "Jeu de ROM chargé et reconnu : {0} = partie fixe (IC73), {1} = banque 0/1 (IC71), {2} = banque 2/3 (IC72). SHA256 : {3}");
        E("WAARSCHUWING: met geen enkele volgorde start de DAI op, de ROM's staan in de gekozen volgorde. {0} = vast deel (IC73), {1} = bank 0/1 (IC71), {2} = bank 2/3 (IC72). SHA256: {3}",
          "WARNING: the DAI does not start with any order; the ROMs are in the chosen order. {0} = fixed part (IC73), {1} = bank 0/1 (IC71), {2} = bank 2/3 (IC72). SHA256: {3}",
          "ATTENTION : le DAI ne démarre avec aucun ordre ; les ROM sont dans l'ordre choisi. {0} = partie fixe (IC73), {1} = banque 0/1 (IC71), {2} = banque 2/3 (IC72). SHA256 : {3}");
        E("CPU-snelheid: 1x (standaard).", "CPU speed: 1x (standard).", "Vitesse du CPU : 1x (standard).");
        E("CPU-snelheid: {0}x (zonder geluid).", "CPU speed: {0}x (no sound).", "Vitesse du CPU : {0}x (sans son).");
        E("Start eerst de DAI om tekst te plakken.", "Start the DAI first to paste text.", "Démarrez d'abord le DAI pour coller du texte.");
        E("Er staat geen tekst op het klembord.", "There is no text on the clipboard.", "Il n'y a pas de texte dans le presse-papiers.");
        E("Plakken mislukt: {0}", "Pasting failed: {0}", "Échec du collage : {0}");
        E("Uitvoering gestopt: {0}", "Execution stopped: {0}", "Exécution arrêtée : {0}");
        E("'{0}' is een tekstlisting. Start eerst de DAI om hem in te lezen.", "'{0}' is a text listing. Start the DAI first to read it in.", "« {0} » est un listing texte. Démarrez d'abord le DAI pour le lire.");
        E("'{0}' is een tekstlisting, maar de cassette draait (LOAD is bezig). Probeer opnieuw na het laden.", "'{0}' is a text listing, but the cassette is running (LOAD in progress). Try again after loading.", "« {0} » est un listing texte, mais la cassette tourne (LOAD en cours). Réessayez après le chargement.");
        E("Er wordt nog tekst ingelezen. Probeer zo opnieuw.", "Text is still being entered. Try again in a moment.", "Du texte est encore en cours de saisie. Réessayez dans un instant.");
        E("'{0}' is een tekstlisting en is ingelezen als getypte tekst (geen cassette).", "'{0}' is a text listing and was entered as typed text (no cassette).", "« {0} » est un listing texte et a été saisi comme du texte tapé (pas de cassette).");
        E("Cassette '{0}' geladen ({1} s). Typ LOAD, druk op spatie, en daarna RUN.", "Cassette '{0}' loaded ({1} s). Type LOAD, press space, then RUN.", "Cassette « {0} » chargée ({1} s). Tapez LOAD, appuyez sur espace, puis RUN.");
        E("Cassette niet geladen: {0}", "Cassette not loaded: {0}", "Cassette non chargée : {0}");
        E("Er is niets opgenomen. Typ SAVE in de DAI en druk op spatie, sla daarna op.", "Nothing was recorded. Type SAVE in the DAI and press space, then save.", "Rien n'a été enregistré. Tapez SAVE dans le DAI et appuyez sur espace, puis enregistrez.");
        E("Cassette opgeslagen als '{0}'.", "Cassette saved as '{0}'.", "Cassette enregistrée sous « {0} ».");
        E("Cassette niet opgeslagen: {0}", "Cassette not saved: {0}", "Cassette non enregistrée : {0}");
        E("Tekenset geladen.", "Character set loaded.", "Jeu de caractères chargé.");
        E("Tekenset niet geladen: {0}", "Character set not loaded: {0}", "Jeu de caractères non chargé : {0}");
        E("Dat bestand is geen SD-DOS-ROM (zie het logvenster).", "That file is not an SD-DOS ROM (see the log window).", "Ce fichier n'est pas une ROM SD-DOS (voir la fenêtre du journal).");
        E("SD-DOS-ROM '{0}' geladen. Zet 'SD-DOS aangesloten' aan en klik op Reset.", "SD-DOS ROM '{0}' loaded. Switch on 'SD-DOS connected' and click Reset.", "ROM SD-DOS « {0} » chargée. Activez « SD-DOS connecté » et cliquez sur Réinitialiser.");
        E("SD-DOS-ROM niet geladen: {0}", "SD-DOS ROM not loaded: {0}", "ROM SD-DOS non chargée : {0}");
        E("Die map kan niet gebruikt worden.", "That folder cannot be used.", "Ce dossier ne peut pas être utilisé.");
        E("SD-kaart: {0}", "SD card: {0}", "Carte SD : {0}");
        E("Map niet gekozen: {0}", "Folder not chosen: {0}", "Dossier non choisi : {0}");
        E("Map niet geopend: {0}", "Folder not opened: {0}", "Dossier non ouvert : {0}");
        E("Disk-firmware '{0}' geladen. {1}", "Disk firmware '{0}' loaded. {1}", "Firmware du lecteur « {0} » chargé. {1}");
        E("Klik op Reset om op te starten van diskette.", "Click Reset to boot from the diskette.", "Cliquez sur Réinitialiser pour démarrer depuis la disquette.");
        E("Disk-firmware niet geladen: {0}", "Disk firmware not loaded: {0}", "Firmware du lecteur non chargé : {0}");
        E("Diskette '{0}' in drive {1}. Laad ook de disk-firmware.{2}", "Diskette '{0}' in drive {1}. Also load the disk firmware.{2}", "Disquette « {0} » dans le lecteur {1}. Chargez aussi le firmware du lecteur.{2}");
        E("Diskette '{0}' in drive {1}. Klik op Reset om op te starten van diskette (drive 0).{2}", "Diskette '{0}' in drive {1}. Click Reset to boot from the diskette (drive 0).{2}", "Disquette « {0} » dans le lecteur {1}. Cliquez sur Réinitialiser pour démarrer depuis la disquette (lecteur 0).{2}");
        E(" (Wijzigingen kunnen niet bewaard worden: geen lokaal pad.)", " (Changes cannot be saved: no local path.)", " (Les modifications ne peuvent pas être enregistrées : pas de chemin local.)");
        E("Diskimage niet geladen: {0}", "Disk image not loaded: {0}", "Image de disque non chargée : {0}");
        E("Drive {0} leeg.", "Drive {0} empty.", "Lecteur {0} vide.");
        E("Diskette in drive {0} bewaard ('{1}'; origineel als .bak).", "Diskette in drive {0} saved ('{1}'; original as .bak).", "Disquette du lecteur {0} enregistrée (« {1} » ; original en .bak).");
        E("Diskette in drive {0} niet bewaard: {1}", "Diskette in drive {0} not saved: {1}", "Disquette du lecteur {0} non enregistrée : {1}");

        // ---- log ----
        E("Emulator", "Emulator", "Émulateur");
        E("Instellingen", "Settings", "Paramètres");
        E("Instellingen niet bewaard: {0}", "Settings not saved: {0}", "Paramètres non enregistrés : {0}");
        E("Toetsenbord", "Keyboard", "Clavier");
        E("Tekst geplakt: {0} tekens worden getypt.", "Text pasted: {0} characters will be typed.", "Texte collé : {0} caractères seront tapés.");
        E("Tekenset", "Character set", "Jeu de caractères");
        E("ROM-set", "ROM set", "Jeu de ROM");
        E("Disk-firmware", "Disk firmware", "Firmware du lecteur");
        E("handmatig gekozen", "chosen manually", "choisi manuellement");
        E("map ROMs", "ROMs folder", "dossier ROMs");
        E("{0} geladen ({1}): {2}, {3} bytes{4}.", "{0} loaded ({1}): {2}, {3} bytes{4}.", "{0} chargé ({1}) : {2}, {3} octets{4}.");
        E("{0} geladen ({1}): {2}, {3} bytes{4}. Vervangt: {5}.", "{0} loaded ({1}): {2}, {3} bytes{4}. Replaces: {5}.", "{0} chargé ({1}) : {2}, {3} octets{4}. Remplace : {5}.");
        E("Diskette van vorige sessie niet gevonden (drive {0}): {1}", "Diskette from the previous session not found (drive {0}): {1}", "Disquette de la session précédente introuvable (lecteur {0}) : {1}");
        E("Diskette van vorige sessie in drive {0}: {1}", "Diskette from the previous session in drive {0}: {1}", "Disquette de la session précédente dans le lecteur {0} : {1}");
        E("Diskette in drive {0} niet geladen ({1}): {2}", "Diskette in drive {0} not loaded ({1}): {2}", "Disquette du lecteur {0} non chargée ({1}) : {2}");
        E("Diskdrive was aangesloten in de vorige sessie, maar er is geen disk-firmware geladen.", "The disk drive was connected in the previous session, but no disk firmware is loaded.", "Le lecteur de disquettes était connecté lors de la session précédente, mais aucun firmware de lecteur n'est chargé.");
        E("Bewaarde firmware '{0}' niet gevonden in ROMs: '{1}' wordt gebruikt.", "Saved firmware '{0}' not found in ROMs: '{1}' is used.", "Firmware enregistré « {0} » introuvable dans ROMs : « {1} » est utilisé.");
        E("Map {0} niet gevonden in ROMs: '{1}' wordt gebruikt.", "Folder {0} not found in ROMs: '{1}' is used.", "Dossier {0} introuvable dans ROMs : « {1} » est utilisé.");
        E("Meerdere disk-firmwares in ROMs: de kleinste (4 KB) is geladen; de andere kun je met 'Disk-firmware laden' kiezen.", "Several disk firmwares in ROMs: the smallest (4 KB) is loaded; you can choose another with 'Load disk firmware'.", "Plusieurs firmwares de lecteur dans ROMs : le plus petit (4 Ko) est chargé ; vous pouvez en choisir un autre avec « Charger le firmware du lecteur ».");
        E("disk-firmware {0} geladen", "disk firmware {0} loaded", "firmware du lecteur {0} chargé");
        E("disk-firmware {0} geladen ({1})", "disk firmware {0} loaded ({1})", "firmware du lecteur {0} chargé ({1})");
        E("tekenset {0} geladen", "character set {0} loaded", "jeu de caractères {0} chargé");
        E("meerdere tekenset-bestanden gevonden, kies er één met de knop", "several character set files found, choose one with the button", "plusieurs fichiers de jeu de caractères trouvés, choisissez-en un avec le bouton");
        E("Firmware '{0}' gekozen.", "Firmware '{0}' chosen.", "Firmware « {0} » choisi.");
        E("{0} ROM-chips gevonden{1}, er zijn er drie nodig; kies de ROM-set met de knop", "{0} ROM chips found{1}, three are needed; choose the ROM set with the button", "{0} puces ROM trouvées{1}, il en faut trois ; choisissez le jeu de ROM avec le bouton");
        E(" in {0}", " in {0}", " dans {0}");
        E("geen ROM-chips gevonden in {0}", "no ROM chips found in {0}", "aucune puce ROM trouvée dans {0}");
        E("ROM-set ({0}): {1} is geladen, maar met geen enkele volgorde start de DAI op. Controleer de bestanden.", "ROM set ({0}): {1} is loaded, but the DAI does not start with any order. Check the files.", "Jeu de ROM ({0}) : {1} est chargé, mais le DAI ne démarre avec aucun ordre. Vérifiez les fichiers.");
        E("Diskdrive aangesloten, maar er zit geen diskette in drive 0: de DAI wacht op de drive.", "Disk drive connected, but there is no diskette in drive 0: the DAI waits for the drive.", "Lecteur de disquettes connecté, mais il n'y a pas de disquette dans le lecteur 0 : le DAI attend le lecteur.");
        E("Opstarten van diskette '{0}' ({1}).", "Booting from diskette '{0}' ({1}).", "Démarrage depuis la disquette « {0} » ({1}).");
        E("MFM, 640K-type", "MFM, 640K type", "MFM, type 640K");
        E("FM, 160K-type", "FM, 160K type", "FM, type 160K");
        E("Start zonder diskdrive (BASIC).", "Starting without disk drive (BASIC).", "Démarrage sans lecteur de disquettes (BASIC).");
        E("Motor aan", "Motor on", "Moteur allumé");
        E("Motor uit", "Motor off", "Moteur éteint");
        E("8 KB, SDOS 3.0: zoekt '$BOOT', bedoeld voor het 320K-model", "8 KB, SDOS 3.0: looks for '$BOOT', meant for the 320K model", "8 Ko, SDOS 3.0 : cherche « $BOOT », prévu pour le modèle 320K");
        E("4 KB, SDOS 80: voor 160K- (FM) en 640K-schijven (MFM)", "4 KB, SDOS 80: for 160K (FM) and 640K (MFM) disks", "4 Ko, SDOS 80 : pour les disquettes 160K (FM) et 640K (MFM)");
        E(" ({0}; SHA256 {1})", " ({0}; SHA256 {1})", " ({0} ; SHA256 {1})");
        E("Diskette in drive {0} niet geladen", "Diskette in drive {0} not loaded", "Disquette du lecteur {0} non chargée");
        E("SD-DOS-ROM geladen: {0} ({1} bytes, SHA256 {2})", "SD-DOS ROM loaded: {0} ({1} bytes, SHA256 {2})", "ROM SD-DOS chargée : {0} ({1} octets, SHA256 {2})");
        E("{0} overgeslagen: {1}", "{0} skipped: {1}", "{0} ignoré : {1}");
        E("SD-kaart (map): {0}", "SD card (folder): {0}", "Carte SD (dossier) : {0}");
        E("Map voor de SD-kaart niet aangemaakt in {0}: {1}", "Folder for the SD card not created in {0}: {1}", "Dossier de la carte SD non créé dans {0} : {1}");
        E("SD-DOS-ROM van vorige sessie niet geladen: {0}", "SD-DOS ROM from the previous session not loaded: {0}", "ROM SD-DOS de la session précédente non chargée : {0}");
        E("SD-DOS was aangesloten in de vorige sessie, maar er is geen SD-DOS-ROM geladen.", "SD-DOS was connected in the previous session, but no SD-DOS ROM is loaded.", "SD-DOS était connecté lors de la session précédente, mais aucune ROM SD-DOS n'est chargée.");
        E("SD-DOS: kaart gestart (autostart gelukt).", "SD-DOS: card started (autostart succeeded).", "SD-DOS : carte démarrée (démarrage automatique réussi).");
        E("SD-DOS: autostart niet voltooid na 3 s. DAI PC={0}, kaart: {1}, ROM {2} bytes, begint met {3}, map: {4}", "SD-DOS: autostart not completed after 3 s. DAI PC={0}, card: {1}, ROM {2} bytes, starts with {3}, folder: {4}", "SD-DOS : démarrage automatique non terminé après 3 s. PC du DAI={0}, carte : {1}, ROM {2} octets, commence par {3}, dossier : {4}");
        E("Geen map voor de SD-kaart: de DAI start wel op, maar bestanden zijn niet beschikbaar. Kies een map in het menu SD-DOS.", "No folder for the SD card: the DAI does start, but files are not available. Choose a folder in the SD-DOS menu.", "Pas de dossier pour la carte SD : le DAI démarre, mais les fichiers ne sont pas disponibles. Choisissez un dossier dans le menu SD-DOS.");
        E("SAVE: '{0}' kon niet geopend worden op de SD-kaart.", "SAVE: '{0}' could not be opened on the SD card.", "SAVE : « {0} » n'a pas pu être ouvert sur la carte SD.");
        E("LOAD: '{0}' niet gevonden op de SD-kaart.", "LOAD: '{0}' not found on the SD card.", "LOAD : « {0} » introuvable sur la carte SD.");
        E("SD-DOS: {0} opgeslagen ({1} bytes)", "SD-DOS: {0} saved ({1} bytes)", "SD-DOS : {0} enregistré ({1} octets)");
        E("SD-DOS: {0} geladen ({1} bytes)", "SD-DOS: {0} loaded ({1} bytes)", "SD-DOS : {0} chargé ({1} octets)");
        E("Commando {0}: geen diskette in drive 0.", "Command {0}: no diskette in drive 0.", "Commande {0} : pas de disquette dans le lecteur 0.");
        E("Commando {0}: geen diskette (de firmware controleert ook lege drives).", "Command {0}: no diskette (the firmware also checks empty drives).", "Commande {0} : pas de disquette (le firmware vérifie aussi les lecteurs vides).");
        E("{0}: mislukt (spoor niet gevonden of verificatie fout).", "{0}: failed (track not found or verify error).", "{0} : échec (piste introuvable ou erreur de vérification).");
        E("{0}: sector niet gevonden (RNF).", "{0}: sector not found (RNF).", "{0} : secteur introuvable (RNF).");
        E("{0}: CRC-fout (beschadigde data).", "{0}: CRC error (damaged data).", "{0} : erreur CRC (données endommagées).");
        E("{0}: data verloren (de unit was te traag).", "{0}: data lost (the unit was too slow).", "{0} : données perdues (l'unité était trop lente).");

        E("Restore (naar spoor 0)", "Restore (to track 0)", "Restore (vers la piste 0)");
        E("Seek naar spoor {0}", "Seek to track {0}", "Seek vers la piste {0}");
        E("Stap", "Step", "Pas");
        E("Stap in", "Step in", "Pas vers l'intérieur");
        E("Stap uit", "Step out", "Pas vers l'extérieur");
        E("Sector lezen ({0})", "Read sector ({0})", "Lecture de secteur ({0})");
        E("Sector schrijven ({0})", "Write sector ({0})", "Écriture de secteur ({0})");
        E("Sector-ID lezen", "Read sector ID", "Lecture de l'ID de secteur");
        E("Spoor lezen (spoor {0}, kant {1})", "Read track (track {0}, side {1})", "Lecture de piste (piste {0}, face {1})");
        E("Spoor formatteren (spoor {0}, kant {1})", "Format track (track {0}, side {1})", "Formatage de piste (piste {0}, face {1})");
        E("Commando {0}", "Command {0}", "Commande {0}");
        E("spoor {0}, kant {1}, sector {2}", "track {0}, side {1}, sector {2}", "piste {0}, face {1}, secteur {2}");
        E("Diskette '{0}' in drive {1}.", "Diskette '{0}' in drive {1}.", "Disquette « {0} » dans le lecteur {1}.");
        E("Laad ook de disk-firmware.", "Also load the disk firmware.", "Chargez aussi le firmware du lecteur.");
        E("Klik op Reset om op te starten van diskette (drive 0).", "Click Reset to boot from the diskette (drive 0).", "Cliquez sur Réinitialiser pour démarrer depuis la disquette (lecteur 0).");
        E("ROM", "ROM", "ROM");

        // ---- messages from the emulator core (errors shown to the user) ----
        E("Deze 8 KB-firmware (SDOS 3.0) zoekt een opstartbestand '$BOOT' en is niet getest met echte 320K-schijven. Voor de 160K- en 640K-images gebruik je de 4 KB-firmware.",
          "This 8 KB firmware (SDOS 3.0) looks for a boot file '$BOOT' and has not been tested with real 320K disks. For the 160K and 640K images use the 4 KB firmware.",
          "Ce firmware de 8 Ko (SDOS 3.0) cherche un fichier de démarrage « $BOOT » et n'a pas été testé avec de vraies disquettes 320K. Pour les images 160K et 640K, utilisez le firmware de 4 Ko.");
        E("Er is niets opgenomen.", "Nothing was recorded.", "Rien n'a été enregistré.");
        E("Dit is geen HFE-bestand (HXCPICFE).", "This is not an HFE file (HXCPICFE).", "Ce n'est pas un fichier HFE (HXCPICFE).");
        E("Beschadigd HFE-bestand (header).", "Damaged HFE file (header).", "Fichier HFE endommagé (en-tête).");
        E("Beschadigd HFE-bestand (spoor {0}).", "Damaged HFE file (track {0}).", "Fichier HFE endommagé (piste {0}).");
        E("Verwacht een BIN van {0} bytes of Intel HEX records beginnend met ':'.", "Expected a BIN of {0} bytes or Intel HEX records starting with ':'.", "Un BIN de {0} octets ou des enregistrements Intel HEX commençant par « : » sont attendus.");
        E("Gegevens na EOF-record.", "Data after EOF record.", "Données après l'enregistrement EOF.");
        E("Ongeldig Intel HEX-record.", "Invalid Intel HEX record.", "Enregistrement Intel HEX non valide.");
        E("Ongeldige hex-tekens.", "Invalid hex characters.", "Caractères hexadécimaux non valides.");
        E("Ongeldige recordlengte of checksum.", "Invalid record length or checksum.", "Longueur d'enregistrement ou somme de contrôle non valide.");
        E("Ongeldig EOF-record.", "Invalid EOF record.", "Enregistrement EOF non valide.");
        E("Ongeldig extended-address-record.", "Invalid extended address record.", "Enregistrement d'adresse étendue non valide.");
        E("Onbekend Intel HEX-recordtype.", "Unknown Intel HEX record type.", "Type d'enregistrement Intel HEX inconnu.");
        E("ROM-adres buiten bereik.", "ROM address out of range.", "Adresse ROM hors limites.");
        E("Conflicterende HEX-data.", "Conflicting HEX data.", "Données HEX contradictoires.");
        E("Intel HEX EOF-record ontbreekt.", "Intel HEX EOF record is missing.", "L'enregistrement EOF Intel HEX est absent.");
        E("HEX bevat geen volledige ROM.", "HEX does not contain a complete ROM.", "Le HEX ne contient pas une ROM complète.");
        E("Elke ROM-chip moet exact 8192 bytes bevatten.", "Each ROM chip must contain exactly 8192 bytes.", "Chaque puce ROM doit contenir exactement 8192 octets.");
        E("Een SD-DOS-ROM is 2 KB (of een image tot 64 KB met de code op F000); dit bestand is {0} bytes.", "An SD-DOS ROM is 2 KB (or an image up to 64 KB with the code at F000); this file is {0} bytes.", "Une ROM SD-DOS fait 2 Ko (ou une image jusqu'à 64 Ko avec le code en F000) ; ce fichier fait {0} octets.");
        E("Dit is geen SD-DOS-ROM: de ROM moet beginnen met een sprong naar F0xx-F7xx (C3 xx Fx), dit bestand begint met {0}.", "This is not an SD-DOS ROM: the ROM must start with a jump to F0xx-F7xx (C3 xx Fx), this file starts with {0}.", "Ce n'est pas une ROM SD-DOS : la ROM doit commencer par un saut vers F0xx-F7xx (C3 xx Fx), ce fichier commence par {0}.");
        E("Geen DAI-opname (kopstuk) gevonden in dit geluid.", "No DAI recording (leader) found in this sound.", "Aucun enregistrement DAI (amorce) trouvé dans ce son.");
        E("Tekenset-ROM moet 4096 bytes zijn.", "The character set ROM must be 4096 bytes.", "La ROM du jeu de caractères doit faire 4096 octets.");
        E("Dit is geen WAV-bestand.", "This is not a WAV file.", "Ce n'est pas un fichier WAV.");
        E("Beschadigd WAV-bestand (fmt).", "Damaged WAV file (fmt).", "Fichier WAV endommagé (fmt).");
        E("Beschadigd WAV-bestand (fmt of data ontbreekt).", "Damaged WAV file (fmt or data missing).", "Fichier WAV endommagé (fmt ou données absentes).");
        E("Niet ondersteunde WAV-instellingen.", "Unsupported WAV settings.", "Paramètres WAV non pris en charge.");
        E("Niet ondersteund WAV-formaat (code {0}, {1} bit).", "Unsupported WAV format (code {0}, {1} bit).", "Format WAV non pris en charge (code {0}, {1} bits).");
        E("Printer", "Printer", "Imprimante");
        E("Printer aangesloten (RS232)", "Printer connected (RS232)", "Imprimante connectée (RS232)");
        E("Een printer op de seriële RS232-uitgang. Alles wat de DAI naar RS232 stuurt verschijnt op het papier (standaard is dat alles wat op het scherm komt; /D zet het uit, /S weer aan).",
          "A printer on the serial RS232 output. Everything the DAI sends to RS232 appears on the paper (by default that is everything shown on the screen; /D switches it off, /S switches it on again).",
          "Une imprimante sur la sortie série RS232. Tout ce que le DAI envoie vers la RS232 apparaît sur le papier (par défaut, tout ce qui s'affiche à l'écran ; /D le désactive, /S le réactive).");
        E("Papier tonen...", "Show paper...", "Afficher le papier...");
        E("Papier wissen", "Clear paper", "Effacer le papier");
        E("Opslaan als tekst...", "Save as text...", "Enregistrer en texte...");
        E("Afdrukken...", "Print...", "Imprimer...");
        E("DAI Emulator - Papier", "DAI Emulator - Paper", "DAI Emulator - Papier");
        E("Papier opslaan", "Save paper", "Enregistrer le papier");
        E("Tekstbestand", "Text file", "Fichier texte");
        E("Printer aangesloten. Wat de DAI naar de seriële poort stuurt verschijnt op het papier.",
          "Printer connected. What the DAI sends to the serial port appears on the paper.",
          "Imprimante connectée. Ce que le DAI envoie au port série apparaît sur le papier.");
        E("Printer losgekoppeld.", "Printer disconnected.", "Imprimante déconnectée.");
        E("Er staat niets op het papier.", "There is nothing on the paper.", "Il n'y a rien sur le papier.");
        E("Papier opgeslagen: {0}", "Paper saved: {0}", "Papier enregistré : {0}");
        E("Opslaan mislukt: {0}", "Saving failed: {0}", "Échec de l'enregistrement : {0}");
        E("Naar de printer gestuurd.", "Sent to the printer.", "Envoyé à l'imprimante.");
        E("Afdrukken mislukt: {0}", "Printing failed: {0}", "Échec de l'impression : {0}");
        E("Geen printerprogramma gevonden (lp of lpr). Installeer CUPS of sla het papier op als tekst.",
          "No print program found (lp or lpr). Install CUPS or save the paper as text.",
          "Aucun programme d'impression trouvé (lp ou lpr). Installez CUPS ou enregistrez le papier en texte.");
        E("{0} gaf code {1}.", "{0} returned code {1}.", "{0} a renvoyé le code {1}.");
        E("PowerShell kon niet gestart worden.", "PowerShell could not be started.", "PowerShell n'a pas pu être démarré.");
        E("Printer aangesloten", "Printer connected", "Imprimante connectée");
        E("Memocom", "Memocom", "Memocom");
        E("Memocom aangesloten", "Memocom connected", "Memocom connecté");
        E("Memocom MDCR-D (Philips mini-cassetterecorder): ROM op de X-bus (F000) en recorder via de DCE-bus. Kan niet tegelijk met de diskdrive of SD-DOS. Klik daarna op Reset om opnieuw op te starten.", "Memocom MDCR-D (Philips mini cassette recorder): ROM on the X-bus (F000) and recorder on the DCE bus. Cannot be used together with the disk drive or SD-DOS. Then click Reset to restart.", "Memocom MDCR-D (enregistreur à mini-cassette Philips) : ROM sur le bus X (F000) et enregistreur sur le bus DCE. Incompatible avec le lecteur de disquettes ou SD-DOS. Cliquez ensuite sur Réinitialiser pour redémarrer.");
        E("Memocom: er zit geen tape in de recorder. Laad een tape of kies 'Tape nieuw (leeg)' (druk op BREAK om het commando af te breken).", "Memocom: there is no tape in the recorder. Load a tape or choose 'New (empty) tape' (press BREAK to cancel the command).", "Memocom : il n'y a pas de cassette dans l'enregistreur. Chargez une cassette ou choisissez « Nouvelle cassette (vide) » (appuyez sur BREAK pour annuler la commande).");
        E("Memocom-ROM geladen: {0} ({1} bytes, SHA256 {2})", "Memocom ROM loaded: {0} ({1} bytes, SHA256 {2})", "ROM Memocom chargée : {0} ({1} octets, SHA256 {2})");
        E("Memocom: de ROM is gestart (autostart van de DCE).", "Memocom: the ROM has started (autostart from the DCE).", "Memocom : la ROM a démarré (autostart du DCE).");
        E("Memocom: de ROM is gestart (autostart gelukt).", "Memocom: the ROM has started (autostart succeeded).", "Memocom : la ROM a démarré (autostart réussi).");
        E("Memocom: autostart niet voltooid na 3 s. DAI PC={0}. Klik op Reset nadat je Memocom hebt aangevinkt.", "Memocom: autostart not completed after 3 s. DAI PC={0}. Click Reset after ticking Memocom.", "Memocom : autostart non terminé après 3 s. DAI PC={0}. Cliquez sur Réinitialiser après avoir coché Memocom.");
        E("Geen Memocom-ROM gevonden (gezocht in: {0})", "No Memocom ROM found (searched in: {0})", "Aucune ROM Memocom trouvée (recherchée dans : {0})");
        E("Memocom was aangesloten in de vorige sessie, maar er is geen Memocom-ROM geladen.", "Memocom was connected in the previous session, but no Memocom ROM is loaded.", "Memocom était connecté lors de la session précédente, mais aucune ROM Memocom n'est chargée.");
        E("Memocom-ROM van vorige sessie niet geladen: {0}", "Memocom ROM from the previous session not loaded: {0}", "ROM Memocom de la session précédente non chargée : {0}");
        E("Een Memocom-ROM is 2 KB (of een image tot 64 KB met de code op F000); dit bestand is {0} bytes.", "A Memocom ROM is 2 KB (or an image up to 64 KB with the code at F000); this file is {0} bytes.", "Une ROM Memocom fait 2 Ko (ou une image jusqu'à 64 Ko avec le code en F000) ; ce fichier fait {0} octets.");
        E("Dit is geen Memocom-ROM: de ROM moet beginnen met een sprong naar F0xx-F7xx (C3 xx Fx), dit bestand begint met {0}.", "This is not a Memocom ROM: the ROM must start with a jump to F0xx-F7xx (C3 xx Fx), this file starts with {0}.", "Ce n'est pas une ROM Memocom : la ROM doit commencer par un saut vers F0xx-F7xx (C3 xx Fx), ce fichier commence par {0}.");
        E("Dit is geen Memocom-tape (het bestand begint niet met DAIMDCR1).", "This is not a Memocom tape (the file does not start with DAIMDCR1).", "Ce n'est pas une cassette Memocom (le fichier ne commence pas par DAIMDCR1).");
        E("Een Memocom-tape met {0} cellen is niet geldig.", "A Memocom tape with {0} cells is not valid.", "Une cassette Memocom de {0} cellules n'est pas valide.");
        E("De tape bevat ongeldige gegevens.", "The tape contains invalid data.", "La cassette contient des données non valides.");
        E("De tape van de vorige sessie is niet gevonden: {0}", "The tape from the previous session was not found: {0}", "La cassette de la session précédente est introuvable : {0}");
        E("Tape van de vorige sessie geladen: {0}", "Tape from the previous session loaded: {0}", "Cassette de la session précédente chargée : {0}");
        E("Tape van de vorige sessie niet geladen: {0}", "Tape from the previous session not loaded: {0}", "Cassette de la session précédente non chargée : {0}");
        E("Tape laden...", "Load tape...", "Charger la cassette...");
        E("Tape nieuw (leeg)", "New (empty) tape", "Nouvelle cassette (vide)");
        E("Tape opslaan als...", "Save tape as...", "Enregistrer la cassette sous...");
        E("Tape uitwerpen", "Eject tape", "Éjecter la cassette");
        E("Laad Memocom-ROM...", "Load Memocom ROM...", "Charger la ROM Memocom...");
        E("Kies de Memocom-ROM (EPROM van 2 KB, BIN of HEX)", "Choose the Memocom ROM (2 KB EPROM, BIN or HEX)", "Choisissez la ROM Memocom (EPROM de 2 Ko, BIN ou HEX)");
        E("Kies een Memocom-tape (.mdcr)", "Choose a Memocom tape (.mdcr)", "Choisissez une cassette Memocom (.mdcr)");
        E("Tape opslaan", "Save tape", "Enregistrer la cassette");
        E("Geen Memocom-ROM gevonden in de map ROMs. Laad hem via het menu ROM's > Laad Memocom-ROM...", "No Memocom ROM found in the ROMs folder. Load it with the menu ROMs > Load Memocom ROM...", "Aucune ROM Memocom trouvée dans le dossier ROMs. Chargez-la via le menu ROM > Charger la ROM Memocom...");
        E("Memocom aangesloten. Klik op Reset om op te starten.", "Memocom connected. Click Reset to restart.", "Memocom connecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Memocom losgekoppeld. Klik op Reset om op te starten.", "Memocom disconnected. Click Reset to restart.", "Memocom déconnecté. Cliquez sur Réinitialiser pour redémarrer.");
        E("Dat bestand is geen Memocom-ROM (zie het logvenster).", "That file is not a Memocom ROM (see the log window).", "Ce fichier n'est pas une ROM Memocom (voir la fenêtre du journal).");
        E("Memocom-ROM '{0}' geladen. Zet 'Memocom aangesloten' aan en klik op Reset.", "Memocom ROM '{0}' loaded. Switch on 'Memocom connected' and click Reset.", "ROM Memocom « {0} » chargée. Activez « Memocom connecté » et cliquez sur Réinitialiser.");
        E("Memocom-ROM niet geladen: {0}", "Memocom ROM not loaded: {0}", "ROM Memocom non chargée : {0}");
        E("Tape '{0}' in recorder {1}.", "Tape '{0}' in recorder {1}.", "Cassette « {0} » dans l'enregistreur {1}.");
        E("Tape niet geladen: {0}", "Tape not loaded: {0}", "Cassette non chargée : {0}");
        E("Lege tape in recorder {0}. Gebruik 'Tape opslaan als...' om hem te bewaren.", "Empty tape in recorder {0}. Use 'Save tape as...' to keep it.", "Cassette vide dans l'enregistreur {0}. Utilisez « Enregistrer la cassette sous... » pour la conserver.");
        E("Recorder {0} is leeg.", "Recorder {0} is empty.", "L'enregistreur {0} est vide.");
        E("Recorder {0} leeg.", "Recorder {0} empty.", "Enregistreur {0} vide.");
        E("Tape opgeslagen: {0}.", "Tape saved: {0}.", "Cassette enregistrée : {0}.");
        E("Tape niet opgeslagen: {0}", "Tape not saved: {0}", "Cassette non enregistrée : {0}");
        E("Tape in recorder {0} bewaard ('{1}').", "Tape in recorder {0} saved ('{1}').", "Cassette de l'enregistreur {0} enregistrée (« {1} »).");
        E("Tape in recorder {0} niet bewaard: {1}", "Tape in recorder {0} not saved: {1}", "Cassette de l'enregistreur {0} non enregistrée : {1}");

        // Debugger (1.30)
        E("DAI Emulator - Debugger", "DAI Emulator - Debugger", "DAI Emulator - Débogueur");
        E("DAI Emulator - Geheugen", "DAI Emulator - Memory", "DAI Emulator - Mémoire");
        E("Ga naar:", "Go to:", "Aller à :");
        E("Ga naar de huidige instructie (Home)", "Go to the current instruction (Home)", "Aller à l'instruction en cours (Début)");
        E("Terug (Backspace)", "Back (Backspace)", "Retour (Retour arrière)");
        E("Typ 'help' voor de commando's. F5 = start, F10 = stap over, F11 = stap in, F9 = breakpoint.", "Type 'help' for the commands. F5 = run, F10 = step over, F11 = step into, F9 = breakpoint.", "Tapez 'help' pour les commandes. F5 = lancer, F10 = pas à pas principal, F11 = pas à pas détaillé, F9 = point d'arrêt.");
        E("Bestand", "File", "Fichier");
        E("Labels laden (.sym)...", "Load labels (.sym)...", "Charger les étiquettes (.sym)...");
        E("Labels opslaan...", "Save labels...", "Enregistrer les étiquettes...");
        E("Sessie laden...", "Load session...", "Charger la session...");
        E("Sessie opslaan...", "Save session...", "Enregistrer la session...");
        E("Geheugen laden in RAM...", "Load file into RAM...", "Charger un fichier en RAM...");
        E("Geheugen opslaan...", "Save memory...", "Enregistrer la mémoire...");
        E("Instructie-trace naar bestand...", "Instruction trace to file...", "Trace des instructions dans un fichier...");
        E("Uitvoeren", "Run", "Exécuter");
        E("Start (loopt)", "Run", "Lancer");
        E("Stop (pauze)", "Break (pause)", "Arrêter (pause)");
        E("Stap over", "Step over", "Pas principal");
        E("Uitvoeren tot cursor", "Run to cursor", "Exécuter jusqu'au curseur");
        E("Een beeld (20 ms)", "One frame (20 ms)", "Une image (20 ms)");
        E("Tot de volgende interrupt", "Until the next interrupt", "Jusqu'à la prochaine interruption");
        E("Volgende instructie hier zetten (PC = cursor)", "Set next instruction here (PC = cursor)", "Définir ici la prochaine instruction (PC = curseur)");
        E("Breakpoint aan/uit op cursor", "Toggle breakpoint at cursor", "Basculer le point d'arrêt au curseur");
        E("Weergave", "View", "Affichage");
        E("Nieuw geheugenvenster", "New memory window", "Nouvelle fenêtre mémoire");
        E("Hex-stijl: 12h (Intel)", "Hex style: 12h (Intel)", "Style hexa : 12h (Intel)");
        E("Hex-stijl: $12", "Hex style: $12", "Style hexa : $12");
        E("Hex-stijl: 0x12", "Hex style: 0x12", "Style hexa : 0x12");
        E("Uitgevoerde code wissen", "Clear executed-code marks", "Effacer le code exécuté");
        E("Geschiedenis wissen", "Clear history", "Effacer l'historique");
        E("Console wissen", "Clear console", "Effacer la console");
        E("Hulp", "Help", "Aide");
        E("Commando's", "Commands", "Commandes");
        E("Tot cursor", "To cursor", "Au curseur");
        E("Beeld", "Frame", "Image");
        E("Stop bij interrupt", "Break on interrupt", "Arrêt sur interruption");
        E("Stop bij HLT", "Break on HLT", "Arrêt sur HLT");
        E("Geschiedenis bijhouden", "Record history", "Enregistrer l'historique");
        E("Stack", "Stack", "Pile");
        E("Aanroepen", "Calls", "Appels");
        E("Toevoegen", "Add", "Ajouter");
        E("Kijk", "Watch", "Suivi");
        E("Geheugen", "Memory", "Mémoire");
        E("Aan/uit", "On/off", "Oui/non");
        E("Voorwaarde instellen", "Set condition", "Définir la condition");
        E("Verwijderen", "Delete", "Supprimer");
        E("Alles wissen", "Clear all", "Tout effacer");
        E("Breakpoints", "Breakpoints", "Points d'arrêt");
        E("Watchpoints", "Watchpoints", "Points de surveillance");
        E("Vernieuwen", "Refresh", "Actualiser");
        E("Laatste uitgevoerde instructies, de nieuwste bovenaan (dubbelklik = ga naar)", "Last executed instructions, newest on top (double-click = go to)", "Dernières instructions exécutées, la plus récente en haut (double-clic = aller à)");
        E("Geschiedenis", "History", "Historique");
        E("Label toevoegen", "Add label", "Ajouter une étiquette");
        E("Laden...", "Load...", "Charger...");
        E("Opslaan...", "Save...", "Enregistrer...");
        E("Labels", "Labels", "Étiquettes");
        E("Console", "Console", "Console");
        E("Breakpoint aan/uit (F9)", "Toggle breakpoint (F9)", "Basculer le point d'arrêt (F9)");
        E("Voorwaardelijk breakpoint...", "Conditional breakpoint...", "Point d'arrêt conditionnel...");
        E("Voorwaardelijk breakpoint", "Conditional breakpoint", "Point d'arrêt conditionnel");
        E("Voorwaarde (bijv. a==5 && [8000]!=0):", "Condition (e.g. a==5 && [8000]!=0):", "Condition (p. ex. a==5 && [8000]!=0) :");
        E("Breakpoint met melding (loopt door)...", "Breakpoint with message (keeps running)...", "Point d'arrêt avec message (continue)...");
        E("Melding", "Message", "Message");
        E("Uitvoeren tot hier (Ctrl+F10)", "Run to here (Ctrl+F10)", "Exécuter jusqu'ici (Ctrl+F10)");
        E("Volgende instructie hier zetten", "Set next instruction here", "Définir ici la prochaine instruction");
        E("Ga naar sprong/aanroep-doel (Enter)", "Follow jump/call target (Enter)", "Suivre la cible du saut/appel (Entrée)");
        E("Label toevoegen...", "Add label...", "Ajouter une étiquette...");
        E("Label", "Label", "Étiquette");
        E("Opmerking toevoegen...", "Add comment...", "Ajouter un commentaire...");
        E("Opmerking", "Comment", "Commentaire");
        E("Toon in geheugen", "Show in memory", "Afficher en mémoire");
        E("Watchpoint op het operand-adres (schrijven)", "Watchpoint on the operand address (write)", "Point de surveillance sur l'adresse de l'opérande (écriture)");
        E("Kopieer regel", "Copy line", "Copier la ligne");
        E("(geen aanroepen)", "(no calls)", "(aucun appel)");
        E("(geen kijk-uitdrukkingen)", "(no watch expressions)", "(aucune expression suivie)");
        E("treffers", "hits", "occurrences");
        E("als", "if", "si");
        E("negeer", "ignore", "ignorer");
        E("Loopt", "Running", "En cours");
        E("beeld", "frame", "image");
        E("Gestopt", "Stopped", "Arrêté");
        E("cycli", "cycles", "cycles");
        E("cursor", "cursor", "curseur");
        E("Labels laden", "Load labels", "Charger les étiquettes");
        E("Symbolen (sym, lst, txt)", "Symbols (sym, lst, txt)", "Symboles (sym, lst, txt)");
        E("{0} label(s) gelezen uit {1}.", "{0} label(s) read from {1}.", "{0} étiquette(s) lue(s) depuis {1}.");
        E("FOUT: ", "ERROR: ", "ERREUR : ");
        E("Sessie laden", "Load session", "Charger la session");
        E("Debugger-sessie (txt)", "Debugger session (txt)", "Session du débogueur (txt)");
        E("Opslaan", "Save", "Enregistrer");
        E("Opgeslagen: {0}", "Saved: {0}", "Enregistré : {0}");
        E("Bestand in RAM laden", "Load file into RAM", "Charger un fichier en RAM");
        E("Laadadres (hex, label of uitdrukking):", "Load address (hex, label or expression):", "Adresse de chargement (hexa, étiquette ou expression) :");
        E("{0} van {1} byte(s) geladen op {2}.", "{0} of {1} byte(s) loaded at {2}.", "{0} octet(s) sur {1} chargé(s) à {2}.");
        E("Geheugen opslaan", "Save memory", "Enregistrer la mémoire");
        E("Adres en lengte (hex), bijv. 1000 4000:", "Address and length (hex), e.g. 1000 4000:", "Adresse et longueur (hexa), p. ex. 1000 4000 :");
        E("{0} byte(s) opgeslagen vanaf {1}.", "{0} byte(s) saved from {1}.", "{0} octet(s) enregistré(s) depuis {1}.");
        E("Tracebestand gesloten.", "Trace file closed.", "Fichier de trace fermé.");
        E("Trace opslaan", "Save trace", "Enregistrer la trace");
        E("Elke uitgevoerde instructie wordt naar {0} geschreven (opnieuw kiezen in het menu stopt het).", "Every executed instruction is written to {0} (choose the menu item again to stop).", "Chaque instruction exécutée est écrite dans {0} (rechoisissez l'élément du menu pour arrêter).");
        E("Adres, label of uitdrukking, bijv. 1000, START of hl+3 (Enter)", "Address, label or expression, e.g. 1000, START or hl+3 (Enter)", "Adresse, étiquette ou expression, p. ex. 1000, START ou hl+3 (Entrée)");
        E("Commando's, zoals in MAME: g, s, n, bp, wp, d, m, e, find ... (typ help; Enter alleen herhaalt het laatste commando)", "Commands as in MAME: g, s, n, bp, wp, d, m, e, find ... (type help; Enter alone repeats the last command)", "Commandes comme dans MAME : g, s, n, bp, wp, d, m, e, find ... (tapez help ; Entrée seul répète la dernière commande)");
        E("Optioneel: het breakpoint stopt alleen als dit waar is, bijv. a==5 && [8000]!=0", "Optional: the breakpoint only stops when this is true, e.g. a==5 && [8000]!=0", "Facultatif : le point d'arrêt ne s'arrête que si c'est vrai, p. ex. a==5 && [8000]!=0");
        E("Stop zodra de CPU een interrupt aanneemt, vóór de eerste instructie van de handler", "Stop as soon as the CPU accepts an interrupt, before the first instruction of the handler", "S'arrêter dès que le CPU accepte une interruption, avant la première instruction du gestionnaire");
        E("Stop zodra een HLT wordt uitgevoerd", "Stop as soon as a HLT is executed", "S'arrêter dès qu'un HLT est exécuté");
        E("Onthoudt de laatste 100.000 instructies (tabblad Geschiedenis)", "Remembers the last 100,000 instructions (History tab)", "Mémorise les 100 000 dernières instructions (onglet Historique)");
        E("g, s, n, bp 1000, wp 8000,1,w, d, m, help ...", "g, s, n, bp 1000, wp 8000,1,w, d, m, help ...", "g, s, n, bp 1000, wp 8000,1,w, d, m, help ...");
        E("adres / label", "address / label", "adresse / étiquette");
        E("voorwaarde (bijv. a==5)", "condition (e.g. a==5)", "condition (p. ex. a==5)");
        E("voorwaarde (value, old, addr)", "condition (value, old, addr)", "condition (value, old, addr)");
        E("uitdrukking, bijv. [8000] of hl+2", "expression, e.g. [8000] or hl+2", "expression, p. ex. [8000] ou hl+2");
        E("zoek label", "search label", "chercher une étiquette");
        E("naam", "name", "nom");
        E("adres", "address", "adresse");
        E("Annuleren", "Cancel", "Annuler");
        E("bytes", "bytes", "octets");
        E("Gebied:", "Area:", "Zone :");
        E("Nieuw venster", "New window", "Nouvelle fenêtre");
        E("Watchpoint op dit adres (schrijven)", "Watchpoint on this address (write)", "Point de surveillance sur cette adresse (écriture)");
        E("Watchpoint op dit adres (lezen en schrijven)", "Watchpoint on this address (read and write)", "Point de surveillance sur cette adresse (lecture et écriture)");
        E("Disassembleer hier", "Disassemble here", "Désassembler ici");
        E("Kijk-uitdrukking toevoegen: [adres]", "Add watch expression: [address]", "Ajouter une expression suivie : [adresse]");
        E("Kopieer bytes (16)", "Copy bytes (16)", "Copier les octets (16)");
        E("Schrijven", "Write", "Écriture");
        E("Lezen", "Read", "Lecture");
        E("Lezen en schrijven", "Read and write", "Lecture et écriture");
        E("CPU-adresruimte", "CPU address space", "Espace d'adressage du CPU");
        E("RAM", "RAM", "RAM");
        E("ROM C000-DFFF", "ROM C000-DFFF", "ROM C000-DFFF");
        E("Stack-RAM F800-F8FF", "Stack RAM F800-F8FF", "RAM de pile F800-F8FF");
        E("ROM-bank 0 (E000-EFFF)", "ROM bank 0 (E000-EFFF)", "Banque ROM 0 (E000-EFFF)");
        E("ROM-bank 1 (E000-EFFF)", "ROM bank 1 (E000-EFFF)", "Banque ROM 1 (E000-EFFF)");
        E("ROM-bank 2 (E000-EFFF)", "ROM bank 2 (E000-EFFF)", "Banque ROM 2 (E000-EFFF)");
        E("ROM-bank 3 (E000-EFFF)", "ROM bank 3 (E000-EFFF)", "Banque ROM 3 (E000-EFFF)");
        E("Machine gereset", "Machine reset", "Machine réinitialisée");
        E("Onderbroken door gebruiker", "Interrupted by user", "Interrompu par l'utilisateur");
        E("Cycli klaar", "Cycles done", "Cycles terminés");
        E("Frame klaar", "Frame done", "Image terminée");
        E("Teruggekeerd uit de routine", "Returned from the routine", "Retour de la routine");
        E("Klaar met stap over ({0})", "Step over done ({0})", "Pas principal terminé ({0})");
        E("Doeladres {0} bereikt", "Target address {0} reached", "Adresse cible {0} atteinte");
        E("HLT op {0}", "HLT at {0}", "HLT à {0}");
        E("HLT op {0} met interrupts uit: de CPU staat stil", "HLT at {0} with interrupts off: the CPU stands still", "HLT à {0} avec interruptions désactivées : le CPU est à l'arrêt");
        E("HLT: de CPU staat stil op {0} (interrupts staan uit)", "HLT: the CPU stands still at {0} (interrupts are off)", "HLT : le CPU est à l'arrêt à {0} (interruptions désactivées)");
        E("Interrupt: sprong naar {0} (teruggekeerd adres {1})", "Interrupt: jump to {0} (return address {1})", "Interruption : saut vers {0} (adresse de retour {1})");
        E("Breakpoint {0} op {1}", "Breakpoint {0} at {1}", "Point d'arrêt {0} à {1}");
        E("Gestopt op {0}", "Stopped at {0}", "Arrêté à {0}");
        E("Watchpoint {0}: lezen van {1} = {2} (PC {3})", "Watchpoint {0}: read of {1} = {2} (PC {3})", "Point de surveillance {0} : lecture de {1} = {2} (PC {3})");
        E("Watchpoint {0}: schrijven naar {1}: {2} -> {3} (PC {4})", "Watchpoint {0}: write to {1}: {2} -> {3} (PC {4})", "Point de surveillance {0} : écriture à {1} : {2} -> {3} (PC {4})");
        E("Alle breakpoints gewist.", "All breakpoints cleared.", "Tous les points d'arrêt effacés.");
        E("Alle watchpoints gewist.", "All watchpoints cleared.", "Tous les points de surveillance effacés.");
        E("Geen breakpoints.", "No breakpoints.", "Aucun point d'arrêt.");
        E("Geen watchpoints.", "No watchpoints.", "Aucun point de surveillance.");
        E("Geen kijk-uitdrukkingen.", "No watch expressions.", "Aucune expression suivie.");
        E("Call-stack is leeg.", "Call stack is empty.", "La pile d'appels est vide.");
        E("Nog geen geschiedenis.", "No history yet.", "Pas encore d'historique.");
        E("Labels opgeslagen.", "Labels saved.", "Étiquettes enregistrées.");
        E("Onbekend commando '{0}'. Typ help.", "Unknown command '{0}'. Type help.", "Commande inconnue '{0}'. Tapez help.");
        E("{0} label(s) gelezen.", "{0} label(s) read.", "{0} étiquette(s) lue(s).");
        E("{0} label(s).", "{0} label(s).", "{0} étiquette(s).");
        E("{0} byte(s) geschreven op {1}", "{0} byte(s) written at {1}", "{0} octet(s) écrit(s) à {1}");
        E("{0} byte(s) gevuld met {1}", "{0} byte(s) filled with {1}", "{0} octet(s) rempli(s) avec {1}");
        E("Niet gevonden.", "Not found.", "Introuvable.");
        E("{0} treffer(s).", "{0} hit(s).", "{0} occurrence(s).");
        E("Label gewist.", "Label deleted.", "Étiquette supprimée.");
        E("Onbekend label.", "Unknown label.", "Étiquette inconnue.");
        E("Breakpoint gewist.", "Breakpoint deleted.", "Point d'arrêt supprimé.");
        E("Geen breakpoint met dat nummer.", "No breakpoint with that number.", "Aucun point d'arrêt avec ce numéro.");
        E("Watchpoint gewist.", "Watchpoint deleted.", "Point de surveillance supprimé.");
        E("Geen watchpoint met dat nummer.", "No watchpoint with that number.", "Aucun point de surveillance avec ce numéro.");
        E("Onbekende naam '{0}'", "Unknown name '{0}'", "Nom inconnu '{0}'");
        E("Ongeldig getal '{0}'", "Invalid number '{0}'", "Nombre invalide '{0}'");
        E("Onverwacht teken '{0}' op positie {1}", "Unexpected character '{0}' at position {1}", "Caractère inattendu '{0}' à la position {1}");
        E("Deling door nul", "Division by zero", "Division par zéro");
        E("Lege uitdrukking", "Empty expression", "Expression vide");
        E("Uitdrukking is onvolledig", "Expression is incomplete", "L'expression est incomplète");
        E("Ongeldige uitdrukking", "Invalid expression", "Expression invalide");
        E("Ontbrekende )", "Missing )", "Parenthèse ) manquante");
        E("Ontbrekende ]", "Missing ]", "Crochet ] manquant");
        E("Ontbrekende }", "Missing }", "Accolade } manquante");
        // Debugger command line (1.32)
        E("aan", "on", "activé");
        E("uit", "off", "désactivé");
        E("stop bij HLT", "break on HLT", "arrêt sur HLT");
        E("Gebruik: brk irq|halt on|off", "Usage: brk irq|halt on|off", "Utilisation : brk irq|halt on|off");
        E("met melding", "with message", "avec message");
        E("Soort moet r, w of rw zijn", "Kind must be r, w or rw", "Le type doit être r, w ou rw");
        E("lezen+schrijven", "read+write", "lecture+écriture");
        E("lezen", "read", "lecture");
        E("schrijven", "write", "écriture");
        E("Kijk-uitdrukking", "Watch expression", "Expression suivie");
        E("Gewist.", "Deleted.", "Supprimée.");
        E("Geen kijk-uitdrukking met dat nummer.", "No watch expression with that number.", "Aucune expression suivie avec ce numéro.");
        E("Onbekend register", "Unknown register", "Registre inconnu");
        E("Gebruik: set register waarde", "Usage: set register value", "Utilisation : set registre valeur");
        E("Gebruik: e adres byte [byte ...]", "Usage: e address byte [byte ...]", "Utilisation : e adresse octet [octet ...]");
        E("{0} niet (ROM of apparaat)", "{0} not (ROM or device)", "{0} non (ROM ou périphérique)");
        E("Gebruik: fill adres lengte byte", "Usage: fill address length byte", "Utilisation : fill adresse longueur octet");
        E("Gebruik: find adres lengte byte... of 'tekst'", "Usage: find address length byte... or 'text'", "Utilisation : find adresse longueur octet... ou 'texte'");
        E("(eerste 100 treffers)", "(first 100 hits)", "(100 premières occurrences)");
        E("Gebruik: save bestand adres lengte", "Usage: save file address length", "Utilisation : save fichier adresse longueur");
        E("{0} byte(s) opgeslagen vanaf {1} in {2}", "{0} byte(s) saved from {1} to {2}", "{0} octet(s) enregistré(s) depuis {1} dans {2}");
        E("Gebruik: label naam adres", "Usage: label name address", "Utilisation : label nom adresse");
        E("vanaf", "from", "depuis");
        E("terug naar", "back to", "retour à");
        E("Elke uitgevoerde instructie wordt naar {0} geschreven.", "Every executed instruction is written to {0}.", "Chaque instruction exécutée est écrite dans {0}.");
        E("Sessie: ", "Session: ", "Session : ");
        E("Breakpoint {0}: fout in voorwaarde: {1}", "Breakpoint {0}: error in condition: {1}", "Point d'arrêt {0} : erreur dans la condition : {1}");
        E("Watchpoint {0}: fout in voorwaarde: {1}", "Watchpoint {0}: error in condition: {1}", "Point de surveillance {0} : erreur dans la condition : {1}");
        E("Onbekende operator {0}", "Unknown operator {0}", "Opérateur inconnu {0}");
        E("Watchpoint", "Watchpoint", "Point de surveillance");
        E("Laat de DAI lopen (F5)", "Run the DAI (F5)", "Lance le DAI (F5)");
        E("Pauzeer de DAI (F6)", "Pause the DAI (F6)", "Met le DAI en pause (F6)");
        E("Eén instructie (F11)", "One instruction (F11)", "Une instruction (F11)");
        E("Eén instructie; een CALL of RST wordt in één keer uitgevoerd (F10)", "One instruction; a CALL or RST is executed in one go (F10)", "Une instruction ; un CALL ou RST s'exécute d'un coup (F10)");
        E("Loop tot de routine terugkeert (Shift+F11)", "Run until the routine returns (Shift+F11)", "Exécute jusqu'au retour de la routine (Maj+F11)");
        E("Loop tot de instructie onder de cursor (Ctrl+F10)", "Run to the instruction under the cursor (Ctrl+F10)", "Exécute jusqu'à l'instruction sous le curseur (Ctrl+F10)");
        E("Loop één beeld van 20 ms en stop (F8)", "Run one frame of 20 ms and stop (F8)", "Exécute une image de 20 ms puis s'arrête (F8)");
        E("Tekst, met {uitdrukkingen} zoals A={a} HL={hl}:", "Text, with {expressions} such as A={a} HL={hl}:", "Texte, avec des {expressions} comme A={a} HL={hl} :");
        E("Naam voor adres {0}:", "Name for address {0}:", "Nom pour l'adresse {0} :");
        E("Opmerking bij adres {0}:", "Comment at address {0}:", "Commentaire à l'adresse {0} :");
        // Paddles (1.31)
        E("Paddles", "Paddles", "Manettes (paddles)");
        E("Uit", "Off", "Désactivé");
        E("Gamepad of joystick", "Gamepad or joystick", "Manette ou joystick");
        E("Verticale as omdraaien", "Invert vertical axis", "Inverser l'axe vertical");
        E("Draait de verticale richting om: omhoog geeft dan de grote waarde in plaats van de kleine.", "Reverses the vertical direction: up then gives the large value instead of the small one.", "Inverse la direction verticale : vers le haut donne alors la grande valeur au lieu de la petite.");
        E("Geen gamepad gevonden. Sluit er een aan; hij wordt vanzelf herkend.", "No gamepad found. Connect one; it is recognised automatically.", "Aucune manette trouvée. Branchez-en une ; elle est reconnue automatiquement.");
    }
}
