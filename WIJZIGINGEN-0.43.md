# 0.43 - opstartfixes (vergeleken met MAME src/mame/dai)

- Reset: ROM 0000-07FF zichtbaar tot de eerste leesactie in C000-C7FF.
- FE02: niet-aangesloten DCE-ingangen lezen 0 (was FF, waardoor de firmware bleef wachten). 8255 gespiegeld over FE00-FEFF.
- TMS5501 op FF00-FFFF: registers, one-shot timers, masker, interrupts, toetsenbordscan.
- F000-F7FF: stack-overflow-signaal naar de sense-interrupt.
- FD00: serial ready + page signal. HLT: de klok loopt door tot een interrupt.
- CPU: auxiliary carry van SUB/SBB/CMP, DCR en ANA gecorrigeerd.
- Testbestand en xUnit-pakketten uit de Core-bibliotheek gehaald.
- Desktop: Start, Stop en Reset voor doorlopende uitvoering; ROM-set blijft als 3 x 8 KB geladen.

Nog niet: PIT 8253, AMD9511, video.
Gecontroleerd: 102 tests (met eigen mini-testrunner), TST8080, 8080EXM, mini-ROM.
Niet gecontroleerd: echte DAI-ROM, Avalonia-app, Windows-build.

