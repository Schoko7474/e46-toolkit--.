<p align="center"><img src="docs/img/logo-256.png" width="128" alt="Fluxbolt-Logo: Blitz in einem Rundinstrument"></p>

# Fluxbolt

**Diagnose · Codierung · Tuning** – Werkzeug für den **E46 320cd (M47TU, 150 PS, DDE 5.0)**
über ein **K+DCAN-USB-Kabel (FTDI)**. Eigener DS2-/KWP2000-Stack, läuft ohne EDIABAS/INPA.
Mit eingebautem **digitalem Zwilling** (Motor, Karosserie, Kombi, Prüfstand, 3D-Modell),
damit alles erst am PC ausprobiert werden kann. Der Name ist markenneutral; das Fahrzeug ist
nur ein Profil.

> Private Nutzung an eigenen Motorsport-, Show- und Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Privatgelände, Prüfstand oder Rennstrecke. Am echten Fahrzeug ist die
> App **nur lesend**. Fehlerspeicher-Löschen braucht eine Bestätigung je Vorgang. Codieren und
> Datenstände laufen bisher **nur im Simulator**. Keine Wegfahrsperren- und keine
> Abgas-Abschaltfunktionen.

| Virtuelles Fahrzeug in 3D (Straße) | E46-Diesel-Kombiinstrument |
|---|---|
| ![3D-Ansicht](docs/img/08a_fahrzeug_3d_strasse.png) | ![Kombi](docs/img/08c_kombiinstrument.png) |

| Prüfstand: Messung läuft auf der Rolle | Prüfstand: PS und Nm gegen Serie |
|---|---|
| ![Messung](docs/img/09c_pruefstand_messung_laeuft.png) | ![Stage 1](docs/img/10_pruefstand_stage1.png) |

| Motorschaden-Test: Datei gesperrt | Fehlerspeicher mit Reparaturhilfe |
|---|---|
| ![Schaden](docs/img/09_pruefstand_schaden.png) | ![Fehlerspeicher](docs/img/07_fehlerspeicher_reparaturhilfe.png) |

## Herunterladen und starten (Windows)

**Am einfachsten:** Unter *Releases → „Fluxbolt – aktueller Stand“* liegt nach jedem
erfolgreichen Build `Fluxbolt-win-x64.zip` (Fluxbolt.exe, UPDATE.bat, LIESMICH.txt).
Entpacken und `Fluxbolt.exe` starten. Dafür ist kein .NET nötig.

**Aus dem Quellcode:** Repository klonen und **`START.bat` doppelklicken**. Beim ersten
Start und nach jedem `git pull` baut die Datei die App nach `app\Fluxbolt.exe` und startet sie.
Dafür wird das [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) gebraucht.

```
START.bat           bauen, falls nötig, dann starten
START.bat /neu      Neubau erzwingen
START.bat /nurbauen nur bauen (benutzt auch der CI-Build)
UPDATE.bat          neueste Version von GitHub holen (siehe unten)
```

### Aktualisieren mit einem Klick: `UPDATE.bat`

`UPDATE.bat` doppelklicken. Die Datei erkennt selbst, wie Fluxbolt installiert ist:

- **Git-Ordner** (mit `START.bat`): `git pull`, App schließen, neu bauen, starten. Eigene
  Änderungen am Quellcode werden vorher mit `git stash` gesichert, nicht gelöscht.
- **ZIP-Ordner**: lädt `Fluxbolt-win-x64.zip` aus dem Release „aktuell“ und tauscht nur
  `Fluxbolt.exe` (plus UPDATE.bat und LIESMICH.txt) aus. Weil das Repository privat ist,
  braucht das die [GitHub CLI](https://cli.github.com) (einmal `gh auth login`) oder die
  Umgebungsvariable `FLUXBOLT_GITHUB_TOKEN`.

Kein Ordner muss von Hand gelöscht werden. Der CI-Build prüft `UPDATE.bat` bei jedem Push:
alte EXE wird ersetzt, Benutzerdaten bleiben.

### Wo deine Daten liegen

Alles, was du erzeugst, liegt **getrennt vom Programm** in `Dokumente\Fluxbolt\`:

| Ordner | Inhalt |
|---|---|
| `Codierung-Backups\` | Backup (JSON + SHA-256) vor jedem Codier-Schreibvorgang |
| `Einstellungen\` | Tacho-Layout (`tacho.json`), 3D-Modell-Wahl (`3d-modell.json`) |
| `Logs\` | `fluxbolt.log` – Fehlerprotokoll der App |
| `Maps\` | die vier Test-Maps als .bin und eigene Dateien |
| `3D-Modelle\` | importierte .glb/.gltf/.obj (mit .mtl/.bin/Texturen) |
| `Pruefstand\` | Freigabeliste (SHA-256 je gemessenem Datenstand, Sperren) |
| `Berichte\`, `Aufzeichnungen\`, `Mitschnitte\` | Fehlerspeicher-Berichte, CSV, Telegramme |

Ein Update, ein Neubau oder das Löschen des Programmordners fasst diesen Ordner nicht an.
Daten aus dem früheren Ordner `Dokumente\E46Toolkit` werden beim ersten Start übernommen
(nichts wird überschrieben oder gelöscht).

## Was die App kann

| Seite | Inhalt | Echtes Auto | Simulator |
|---|---|---|---|
| Verbindung | Simulator oder K+DCAN-Kabel, Steuergeräte-Suche, Fehler-Einspeisung | ✅ lesen | ✅ |
| Tacho & Fahrpedal | Frei belegbare Rundinstrumente (Drehzahl 0–6000 mit Warnung ab 4500 und Rot ab 4750, Geschwindigkeit, Ladedruck Soll/Ist, Rail, Luftmasse, Kühlmittel, Öl, Abgastemperatur, Batterie …), Layout wird gespeichert. Fahrpedal 0–100 %, Last (frei drehen, Straße, Prüfstand mit Bremse) | nur Anzeige | ✅ |
| Live-Daten | Diagramme je Größe, Min/Max, CSV-Aufzeichnung | ✅ lesen | ✅ |
| Fehlerspeicher | DDE, GM5, LSZ, Kombi lesen. Je Code: Bedeutung, typische M47TU-Ursachen, Prüfschritte mit Live-Werten, Hinweise vor dem Löschen. Löschen erst nach zwei Bestätigungen, danach Vorher/Nachher-Vergleich und Bericht | ✅ lesen, Löschen mit Bestätigung | ✅ |
| Codierung & Fahrzeug | **3D-Modell** (drehen, zoomen, verschieben; Studio oder Straße bei Dämmerung) mit leuchtenden Standlichtringen, Abblendlicht, Blinkern, Rück- und Bremslichtern und drehenden Rädern. **Import** eigener .glb/.gltf/.obj. **Fehler-Knöpfe**: LMM, Ladedruck, Glühkerze, AGR, Raildruck, Abblendlicht, zufälliger M47-Fehler. **Kombi** im E46-Diesel-Stil. Fahren & Bedienen: Zündung, Motor an/aus (jederzeit, das Auto rollt aus), Anfahren 30 km/h, schneller 80 km/h, Anhalten, ZV, Blinker, Licht. Das Auto steht, bis du losfährst. Codierung mit Backup, Rücklese-Vergleich, Wiederherstellung | ❌ gesperrt | ✅ |
| Prüfstand | **Vier Test-Maps** (siehe unten) oder eigene .bin, Prüfung und Checksummen-Korrektur, Hex-Vergleich mit Serie. **Volllastmessung 1500–5000 1/min** im 4. Gang: großes Diagramm PS und Nm über Drehzahl, gestrichelte Serienkurve (150 PS / 330 Nm), die Kurve entsteht während der Messung, das Auto dreht dazu in 3D auf der Rolle (oder fährt auf der Straße). Schadensmodell: Lader > 1,75 bar, Rail > 1700 bar, Abgas > 850 °C. Ein Schaden sperrt die Datei (SHA-256). Live-Betrieb mit Fahrpedal | – | ✅ |
| Telegramme | Jeder Rahmen mit Zeitstempel, Filter, Export | ✅ | ✅ |
| ECU-Flasher | geplant (Phase 4 am Fahrzeug) | – | – |

### Die vier Test-Maps (nur Simulator)

| Test-Map | Ergebnis im Modell | Urteil |
|---|---|---|
| Original-Serie | 150 PS / 330 Nm | ✓ motorsicher (Referenz) |
| Claude Stage 1 | ca. 186 PS / 398 Nm | ✓ motorsicher |
| Tuner-Map Aggressiv / Stage 2 | ca. 208 PS / 432 Nm | ▲ an der Grenze (Drehmoment über 420 Nm, Kupplung/ZMS) |
| Überzüchtetes Test-File | über 240 PS, Lader/Injektoren/Kolben | ✕ Motorschaden, Datei gesperrt |

Die Werte stammen aus dem Motormodell des Simulators, nicht von einem echten Prüfstand. Die
Dateien liegen zusätzlich als .bin in `Dokumente\Fluxbolt\Maps`.

Adressen, Messwert-Positionen, Fehlercode-Zuordnung und Codier-Bits sind noch **nicht am
echten Fahrzeug bestätigt**. Die App kennzeichnet sie als „unbestätigt“. Wie man sie bestätigt,
steht in [docs/ARCHITEKTUR.md](docs/ARCHITEKTUR.md#11-erster-test-am-echten-auto).

## Kommandozeile

Ohne `--port` arbeitet die Kommandozeile immer mit dem Simulator.

```
dotnet run --project src/E46.Cli -- scan
dotnet run --project src/E46.Cli -- live --scenario dyno --duration 20 --csv lauf.csv
dotnet run --project src/E46.Cli -- fehler --defekt VntVacuumLeak
dotnet run --project src/E46.Cli -- pruefstand --preset stage2 --export stage2.bin
dotnet run --project src/E46.Cli -- pruefstand --bin stage2.bin
dotnet run --project src/E46.Cli -- scan --port COM3 --trace scan.txt
```

## Tests

```
dotnet test E46Toolkit.slnx
```

139 Kern-Tests (Telegramme, Profil, Sicherheits-Policy, Motormodell, Fahrzeugbedienung,
Fehlerspeicher, Codierung mit Backup, Bin-Prüfung, Checksummen, Prüfstand, Test-Maps,
Freigabeliste) und 21 App-Tests (alle Seiten, Fehler-Knöpfe bis zum Löschen, Prüfstand mit
den vier Test-Maps, 3D-Renderer, .obj/.glb-Import, Datenordner-Übernahme, Kombi). Die UI-Tests
laufen ohne Bildschirm und erzeugen Screenshots (`E46_SCREENSHOT_DIR`).

## Aufbau

```
src/E46.Core          Fahrzeugprofil (JSON), Fehlercode-Wissen, Codier-Katalog, Kennlinien
src/E46.Protocols     DS2, KWP2000, K-Line-Echo, DiagnosticBus mit Nur-Lese-Policy
src/E46.Transport     Serielles K-Line-Kabel (FTDI), Port-Erkennung
src/E46.Simulator     Virtueller E46: Motormodell, DDE/GM5/LSZ/Kombi, Karosserie, Defekte
src/E46.Diagnostics   Suche, Live-Daten, Fehlerspeicher, Codierung (Backup), CSV
src/E46.Tuning        Simulator-.bin, Checksummen, Prüfstand, Schadensmodell, Freigabeliste
src/E46.Cli           Kommandozeile „e46“
src/E46.App           Desktop-App „Fluxbolt“ (Avalonia), 3D-Software-Renderer, Import .glb/.obj
tests/                xUnit-Tests (Kern + UI)
docs/ARCHITEKTUR.md   Architektur, Sicherheitskonzept, Protokolle, Phasen
START.bat, UPDATE.bat Starten/Bauen und Ein-Klick-Update
```
