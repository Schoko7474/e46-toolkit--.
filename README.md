# E46 Toolkit

Diagnose-, Codier- und Prüfstandswerkzeug für den **BMW E46 320cd (M47TU, 150 PS, DDE 5.0)**
über ein **K+DCAN-USB-Kabel (FTDI)**. Eigener DS2-/KWP2000-Stack, läuft ohne EDIABAS/INPA.
Mit eingebautem **digitalem Zwilling** (Motor, Karosserie, Prüfstand), damit alles erst am PC
ausprobiert werden kann.

> Private Nutzung an eigenen Motorsport-/Testfahrzeugen ohne Straßenzulassung, nur auf
> abgesperrtem Gelände, Prüfstand oder Rennstrecke. Am echten Fahrzeug ist die App
> **nur lesend**. Fehlerspeicher-Löschen braucht eine Bestätigung je Vorgang. Codieren und
> Datenstände laufen bisher **nur im Simulator**.

| Tacho & Fahrpedal | Fehlerspeicher mit Reparaturhilfe |
|---|---|
| ![Tacho](docs/img/06_tacho_volllast.png) | ![Fehlerspeicher](docs/img/07_fehlerspeicher_reparaturhilfe.png) |

| Codierung am virtuellen E46 | Prüfstand mit Schadensmodell |
|---|---|
| ![Codierung](docs/img/08_codierung_fahrzeug.png) | ![Prüfstand](docs/img/09_pruefstand_schaden.png) |

| Prüfstandskurven (Datenstand gegen Serie) | Live-Prüfstand: Alarm und Sperre |
|---|---|
| ![Kurven](docs/img/09b_pruefstand_kurven.png) | ![Live-Alarm](docs/img/12_pruefstand_live_alarm.png) |

## Herunterladen und starten (Windows)

**Am einfachsten:** Unter *Releases → „E46 Toolkit – aktueller Stand“* liegt nach jedem
erfolgreichen Build `E46Toolkit-win-x64.zip`. Entpacken und `E46Toolkit.exe` starten. Dafür
ist kein .NET nötig.

**Aus dem Quellcode:** Repository klonen und **`START.bat` doppelklicken**. Beim ersten
Start und nach jedem `git pull` baut die Datei die App nach `app\` und startet sie. Dafür wird
das [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) gebraucht.

```
START.bat           bauen, falls nötig, dann starten
START.bat /neu      Neubau erzwingen
START.bat /nurbauen nur bauen (benutzt auch der CI-Build)
```

Jeder Push auf `main` wird von GitHub Actions auf Windows gebaut und getestet
(`.github/workflows/windows-build.yml`).

## Was die App kann

| Seite | Inhalt | Echtes Auto | Simulator |
|---|---|---|---|
| Verbindung | Simulator oder K+DCAN-Kabel, Steuergeräte-Suche, Fehler-Einspeisung | ✅ lesen | ✅ |
| Tacho & Fahrpedal | Frei belegbare Rundinstrumente (Drehzahl, Geschwindigkeit, Ladedruck Soll/Ist, Rail, Luftmasse, Kühlmittel, Öl, Abgastemperatur, Batterie …), Warn-/Grenzbereiche, Layout wird gespeichert. Fahrpedal 0–100 %, Last (frei drehen, Straße mit Gang, Prüfstand mit Bremse) | nur Anzeige | ✅ |
| Live-Daten | Diagramme je Größe, Min/Max, CSV-Aufzeichnung | ✅ lesen | ✅ |
| Fehlerspeicher | DDE, GM5, LSZ, Kombi lesen. Je Code: Bedeutung, typische M47TU-Ursachen, Prüfschritte mit Live-Werten, Hinweise vor dem Löschen. Löschen erst nach zwei Bestätigungen, danach Vorher/Nachher-Vergleich und Bericht. Simulator: 14 typische Defekte zum Einbauen | ✅ lesen, Löschen mit Bestätigung | ✅ |
| Codierung & Fahrzeug | Virtueller E46 (Scheinwerfer, Tagfahrlicht, Blinker, ZV, Kombi) reagiert live auf die Codierung. Szenarien: Zündung, Motor starten, Losfahren (> 15 km/h), Anhalten, Ab-/Aufschließen, Blinker, Lichtschalter. Backup, Rücklese-Vergleich, Wiederherstellung | ❌ gesperrt | ✅ |
| Prüfstand | Datenstand per Regler oder als .bin, Prüfung und Checksummen-Korrektur, Hex-Vergleich mit Serie, Volllastmessung mit Kurven. Schadensmodell: Lader > 1,75 bar, Rail > 1700 bar, Abgas > 850 °C. Ein Schaden sperrt die Datei (SHA-256) für das Fahrzeug. Live-Betrieb mit Fahrpedal | – | ✅ |
| Telegramme | Jeder Rahmen mit Zeitstempel, Filter, Export | ✅ | ✅ |
| ECU-Flasher | geplant (Phase 4 am Fahrzeug) | – | – |

Adressen, Messwert-Positionen, Fehlercode-Zuordnung und Codier-Bits sind noch **nicht am
echten Fahrzeug bestätigt**. Die App kennzeichnet sie als „unbestätigt“. Wie man sie bestätigt,
steht in [docs/ARCHITEKTUR.md](docs/ARCHITEKTUR.md#11-erster-test-am-echten-auto).

## Kommandozeile

Ohne `--port` arbeitet die Kommandozeile immer mit dem Simulator.

```
dotnet run --project src/E46.Cli -- scan
dotnet run --project src/E46.Cli -- live --scenario dyno --duration 20 --csv lauf.csv
dotnet run --project src/E46.Cli -- fehler --defekt VntVacuumLeak
dotnet run --project src/E46.Cli -- pruefstand --preset aggressiv --export aggressiv.bin
dotnet run --project src/E46.Cli -- pruefstand --bin aggressiv.bin
dotnet run --project src/E46.Cli -- scan --port COM3 --trace scan.txt
```

## Tests

```
dotnet test E46Toolkit.slnx
```

125 Kern-Tests (Telegramme, Profil, Sicherheits-Policy, Motormodell, Fehlerspeicher,
Codierung mit Backup, Bin-Prüfung, Checksummen, Prüfstand, Freigabeliste) und 12 UI-Tests.
Die UI-Tests laufen ohne Bildschirm und erzeugen Screenshots.

## Aufbau

```
src/E46.Core          Fahrzeugprofil (JSON), Fehlercode-Wissen, Codier-Katalog, Kennlinien
src/E46.Protocols     DS2, KWP2000, K-Line-Echo, DiagnosticBus mit Nur-Lese-Policy
src/E46.Transport     Serielles K-Line-Kabel (FTDI), Port-Erkennung
src/E46.Simulator     Virtueller E46: Motormodell, DDE/GM5/LSZ/Kombi, Karosserie, Defekte
src/E46.Diagnostics   Suche, Live-Daten, Fehlerspeicher, Codierung (Backup), CSV
src/E46.Tuning        Simulator-.bin, Checksummen, Prüfstand, Schadensmodell, Freigabeliste
src/E46.Cli           Kommandozeile „e46“
src/E46.App           Desktop-App (Avalonia)
tests/                xUnit-Tests (Kern + UI)
docs/ARCHITEKTUR.md   Architektur, Sicherheitskonzept, Protokolle, Phasen
```
