# E46 Toolkit

Diagnose- und (später) Codier-/Flash-Werkzeug für den **BMW E46 320cd (M47TU, 150 PS, DDE 5.0)**
über ein **K+DCAN-USB-Kabel (FTDI)**. Eigener DS2-/KWP2000-Stack, läuft ohne EDIABAS/INPA.
Mit eingebautem **Simulator**, damit alles erst am PC getestet werden kann.

> Private Nutzung an eigenen Motorsport-/Testfahrzeugen ohne Straßenzulassung, nur auf
> abgesperrtem Gelände, Prüfstand oder Rennstrecke. Phase 1 ist **rein lesend**.

![Live-Daten im Simulator: Prüfstand-Volllastzug](docs/img/03_live_daten_pruefstand.png)

| Verbindung + Steuergeräte | Telegramm-Mitschnitt |
|---|---|
| ![Verbindung](docs/img/02_verbindung_simulator.png) | ![Telegramme](docs/img/04_telegramme.png) |

## Stand

| Phase | Inhalt | Stand |
|---|---|---|
| 1 | Grundgerüst, DS2/KWP2000, Simulator (DDE 5.0, GM5, LSZ, Kombi), Live-Daten, CLI, Desktop-App | ✅ fertig |
| 2 | Fehlerspeicher lesen/löschen | geplant |
| 3 | Codierung GM5/LSZ/Kombi (mit Backup) | geplant |
| 4 | DDE lesen, .bin prüfen, Prüfsummen, sicher flashen | geplant |

Adressen und Messwert-Positionen sind noch **nicht am echten Fahrzeug bestätigt** und in der
App als „unbestätigt“ markiert. Wie man sie bestätigt: [docs/ARCHITEKTUR.md](docs/ARCHITEKTUR.md#11-erster-test-am-echten-auto).

## Starten (Windows)

Voraussetzung: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

```
dotnet run --project src/E46.App
```

Kommandozeile (ohne `--port` immer Simulator):

```
dotnet run --project src/E46.Cli -- scan
dotnet run --project src/E46.Cli -- live --scenario dyno --duration 20 --csv lauf.csv
dotnet run --project src/E46.Cli -- scan --port COM3 --trace scan.txt
```

Eigenständige EXE bauen (kein .NET auf dem Ziel-PC nötig):

```
dotnet publish src/E46.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## Tests

```
dotnet test E46Toolkit.slnx
```

82 Kern-Tests (Telegramme, Profil, Echo, Sicherheits-Policy, Simulator-Integration mit
Fehler-Einspeisung) und 7 UI-Tests (ohne Bildschirm, mit Screenshots).

## Aufbau

```
src/E46.Core          Fahrzeugprofil (JSON), Codierung, Trace, Transport-Vertrag
src/E46.Protocols     DS2, KWP2000, K-Line-Echo, DiagnosticBus mit Nur-Lese-Policy
src/E46.Transport     Serielles K-Line-Kabel (FTDI), Port-Erkennung
src/E46.Simulator     Virtueller E46 (DDE 5.0, GM5, LSZ, Kombi) + Motormodell
src/E46.Diagnostics   Steuergeräte-Suche, Live-Daten, CSV, Probe-Werkzeug
src/E46.Cli           Kommandozeile „e46“
src/E46.App           Desktop-App (Avalonia)
tests/                xUnit-Tests
docs/ARCHITEKTUR.md   Architektur, Sicherheitskonzept, Protokolle, Phasen
```
