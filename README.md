<p align="center"><img src="docs/img/logo-256.png" width="128" alt="Fluxbolt-Logo: Blitz in einem Rundinstrument"></p>

# Fluxbolt

**Diagnose · Codierung · Tuning** – Werkzeug für den **E46 320cd (M47TU, 150 PS, DDE 5.0)**
über ein **K+DCAN-USB-Kabel (FTDI)**. Eigener DS2-/KWP2000-Stack, läuft ohne EDIABAS/INPA.
Mit eingebautem **digitalem Zwilling** (Motor, Karosserie, Kombi, Prüfstand, 3D-Modell),
damit alles erst am PC ausprobiert werden kann. Der Name ist markenneutral; das Fahrzeug ist
nur ein Profil.

Im Simulator stehen drei Fahrzeuge zur Wahl (oben in der Kopfzeile), je mit eigenem Motor,
Steuergeräten, Kennlinien, Kombi und Prüfstandsgrenzen:

| Fahrzeug | Motor | Leistung | Echtes Fahrzeug |
|---|---|---|---|
| BMW E46 320cd Coupé (2003) | M47TU, DDE 5.0 | 150 PS / 330 Nm | K-Line, nur lesen |
| BMW E91 318d Touring (2007) | N47, DDE 7.1, DPF | 143 PS / 300 Nm | nur Simulator (D-CAN folgt) |
| BMW F06 640d Gran Coupé (2013) | N57Z Biturbo, DDE 7.31, DPF | 313 PS / 630 Nm | nur Simulator |

> Private Nutzung an eigenen Motorsport-, Show- und Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Privatgelände, Prüfstand oder Rennstrecke. Am echten Fahrzeug ist die
> App **nur lesend**. Fehlerspeicher-Löschen braucht eine Bestätigung je Vorgang. Codieren und
> Datenstände laufen bisher **nur im Simulator**. Keine Wegfahrsperren- und keine
> Abgas-Abschaltfunktionen.

| Codierung & Fahrzeug: 3D-Vorschau, Fahren, Codierliste | Lichtspiel-Editor („Show-Modus“) |
|---|---|
| ![Codierung](docs/img/08_codierung_fahrzeug.png) | ![Lichtspiel](docs/img/13_lichtspiel.png) |

| Service & Fahrzeug-Check: km- und FIN-Abgleich | DPF-Regeneration (E91 318d) |
|---|---|
| ![Service](docs/img/14_service_check.png) | ![DPF](docs/img/14b_service_dpf_e91.png) |

| Virtuelles Fahrzeug in 3D (Straße) | E46-Diesel-Kombiinstrument |
|---|---|
| ![3D-Ansicht](docs/img/08a_fahrzeug_3d_strasse.png) | ![Kombi](docs/img/08c_kombiinstrument.png) |

| Prüfstand: Messung läuft auf der Rolle | Prüfstand: PS und Nm gegen Serie |
|---|---|
| ![Messung](docs/img/09c_pruefstand_messung_laeuft.png) | ![Stage 1](docs/img/10_pruefstand_stage1.png) |

| Motorschaden-Test: Datei gesperrt | Fehlerspeicher mit Reparaturhilfe |
|---|---|
| ![Schaden](docs/img/09_pruefstand_schaden.png) | ![Fehlerspeicher](docs/img/07_fehlerspeicher_reparaturhilfe.png) |

| Prüfstand mit E91 318d | Fehler auslösen (im Fehlerspeicher) |
|---|---|
| ![E91](docs/img/15_fahrzeug_e91.png) | ![Fehler auslösen](docs/img/08b_fehler_ausloesen.png) |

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
| `Einstellungen\` | Tacho-Layout (`tacho.json`), 3D-Modell-Wahl (`3d-modell.json`), Fahrzeugwahl (`fahrzeug.json`) |
| `Lichtspiele\` | eigene Lichtshows (JSON) aus dem Lichtspiel-Editor |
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
| Verbindung | Simulator (je gewähltem Fahrzeug) oder K+DCAN-Kabel, Steuergeräte-Suche | lesen | ja |
| Tacho & Fahrpedal | Frei belegbare Rundinstrumente (Drehzahl mit Warn- und Rotbereich je Motor, Geschwindigkeit, Ladedruck Soll/Ist, Rail, Luftmasse, Kühlmittel, Öl, Abgastemperatur, Batterie …), Layout wird gespeichert. Zeiger laufen im Bildschirmtakt weich nach. Fahrpedal 0–100 %, Last (frei drehen, Straße, Prüfstand mit Bremse) | nur Anzeige | ja |
| Live-Daten | Diagramme je Größe, Min/Max, CSV-Aufzeichnung | lesen | ja |
| Fehlerspeicher | Alle Steuergeräte lesen. Je Code: Bedeutung, typische Ursachen, Prüfschritte mit Live-Werten, Hinweise vor dem Löschen. Löschen erst nach zwei Bestätigungen, danach Vorher/Nachher-Vergleich und Bericht. **Fehler auslösen (Simulator)**: LMM, Ladedruck, Glühkerze, AGR, Raildruck, Abblendlicht, zufälliger Fehler | lesen, Löschen mit Bestätigung | ja |
| Codierung & Fahrzeug | **Vorschau** mit Splitter und Zoom, Umschalter „3D-Fahrzeug / Kombiinstrument“. 3D-Modell (drehen, zoomen, verschieben; Studio oder Straße bei Dämmerung) mit Standlichtringen, Abblend- und Fernlicht, Nebelscheinwerfern, Blinkern, Rück- und Bremslichtern, drehenden Rädern; Import eigener .glb/.gltf/.obj. **Fahren & Bedienen**: Zündung, Motor, Anfahren, schneller, Anhalten, ZV, Blinker, Licht. **Codierliste** mit 42 Funktionen in GM5, LSZ, Kombi, IHKA und PDC (gruppiert, durchsuchbar, Wirkung am virtuellen Auto), Backup und Rücklese-Vergleich. **Lichtspiel-Editor** (siehe unten) | gesperrt | ja |
| Service & Check | **Gebrauchtwagen-Check**: Kilometerstand aus Kombi, LSZ/FRM, CAS, DDE und Getriebe gleichzeitig lesen und vergleichen, FIN über alle Steuergeräte abgleichen (Alarm bei Abweichung). **Service-Intervalle** (SIA beim E46, CBS bei E91/F06) zurücksetzen. **Batterie registrieren** (Kapazität, Blei-Säure/AGM, IBS). **DPF**: Ruß, Asche, Differenzdruck, Zwangsregeneration mit Vorbedingungen (Kühlmittel > 75 °C, Motor läuft, Tank, keine Fehler) | lesen (km, FIN) | ja |
| Prüfstand | **Vier Test-Maps** je Fahrzeug oder eigene .bin, Prüfung und Checksummen-Korrektur, Hex-Vergleich mit Serie. **Volllastmessung** im Prüfstandsgang: großes Diagramm PS und Nm über Drehzahl, gestrichelte Serienkurve, die Kurve entsteht während der Messung, das Auto dreht dazu in 3D in der Prüfstandshalle (oder fährt auf der Straße). Schadensmodell je Motor (Lader, Rail, Abgas, Kupplung). Ein Schaden sperrt die Datei (SHA-256). Live-Betrieb mit Fahrpedal | – | ja |
| Telegramme | Jeder Rahmen mit Zeitstempel, Filter, Export | ja | ja |
| ECU-Flasher | geplant (Phase 4 am Fahrzeug) | – | – |

### Codierliste (Simulator)

Die Liste orientiert sich an dem, was gängige Codier-Werkzeuge für den E46 anbieten:

- **GM5**: Verriegeln beim Anfahren, Entriegeln bei Zündung aus, automatisch wiederverriegeln,
  selektives Entriegeln, Blinkerquittierung und akustische Quittierung (je Verriegeln und
  Entriegeln), Komfortöffnen und -schließen über den Funkschlüssel, Außenspiegel anklappen,
  Heckklappe per Funk, Innenlicht-Nachleuchten, Panikalarm
- **LSZ**: Tagfahrlicht über Abblendlicht, US-Standlicht/Angel Eyes als Tagfahrlicht,
  Rückleuchten mit Tagfahrlicht, Komfortblinker (Tippblinken 3× oder 5×), Heimleuchten
  (Follow-me-home), Begrüßungslicht, Nebel bei Fernlicht, Kaltüberwachung, LED-Rückleuchten,
  Bremslicht blinkt bei Gefahrenbremsung
- **Kombi**: digitale Geschwindigkeit, Momentanverbrauch, Öltemperatur, Begrüßungstext,
  Gurt-Gong, Geschwindigkeitswarnung, Serviceanzeige beim Start
- **IHKA**: Sitzheizungs-, Klima- und Umluft-Memory, Restwärme, AUC ab Start
- **PDC**: automatisch im Rückwärtsgang, vorne beim Anfahren, lauterer Warnton,
  Anhängerbetrieb, Radio leiser bei Warnung

Jede Funktion zeigt, was sie tut und wie man sie im Simulator testet.

### Lichtspiel („BimmerLights“-Modus, nur virtuell)

Eine frei programmierbare Lichtshow für Show- und Track-Fahrzeuge: Schritt-Sequenzer mit
Abblendlicht, Fernlicht, Standlichtringen, Blinkern links und rechts, Nebelscheinwerfern und
Rückleuchten, Takt 50–1000 ms, Wiederholen, Vorlagen (Begrüßung, Wechselblinken, Stroboskop,
Herzschlag Angel Eyes, Lauflicht, Finale), Speichern und Laden als JSON. Die Show läuft live am 3D-Modell. Am echten
Fahrzeug wäre das ein Stellgliedtest (schreibend) – der Editor ist dort ausgeblendet.

### Die vier Test-Maps (nur Simulator)

| Test-Map | Ergebnis im Modell | Urteil |
|---|---|---|
| Original-Serie | 150 PS / 330 Nm | motorsicher (Referenz) |
| Claude Stage 1 | ca. 186 PS / 398 Nm | motorsicher |
| Tuner-Map Aggressiv / Stage 2 | ca. 208 PS / 432 Nm | an der Grenze (Drehmoment über 420 Nm, Kupplung/ZMS) |
| Überzüchtetes Test-File | über 240 PS, Lader/Injektoren/Kolben | Motorschaden, Datei gesperrt |

Werte für den E46 320cd. E91 318d und F06 640d haben eigene Test-Maps und Grenzen.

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

184 Kern-Tests (Telegramme, drei Fahrzeugprofile, Sicherheits-Policy, Motormodelle,
Fahrzeugbedienung, Fehlerspeicher, Codierliste mit Wirkung, Lichtspiel, Service-Funktionen,
Bin-Prüfung, Checksummen, Prüfstand, Test-Maps, Freigabeliste) und 29 App-Tests (alle Seiten,
Tacho-Tab nach vielen Wechseln, Fehler-Knöpfe bis zum Löschen, Prüfstand, Fahrzeugwechsel,
Service & Check, Lichtspiel am 3D-Modell, 3D-Renderer, .obj/.glb-Import, Kombi). Die UI-Tests
laufen ohne Bildschirm und erzeugen Screenshots (`E46_SCREENSHOT_DIR`).

## Aufbau

```
src/E46.Core          Fahrzeuge und Profile (JSON), Fehlercode-Wissen, Codier-Katalog,
                      Kennlinien, Lichtspiel, Service-Telegramme
src/E46.Protocols     DS2, KWP2000, K-Line-Echo, DiagnosticBus mit Nur-Lese-Policy
src/E46.Transport     Serielles K-Line-Kabel (FTDI), Port-Erkennung
src/E46.Simulator     Virtuelle Fahrzeuge: Motormodelle, Steuergeräte, Karosserie, Service, Defekte
src/E46.Diagnostics   Suche, Live-Daten, Fehlerspeicher, Codierung (Backup), Service, CSV
src/E46.Tuning        Simulator-.bin, Checksummen, Prüfstand, Schadensmodell, Freigabeliste
src/E46.Cli           Kommandozeile „e46“
src/E46.App           Desktop-App „Fluxbolt“ (Avalonia), 3D-Software-Renderer, Import .glb/.obj
tests/                xUnit-Tests (Kern + UI)
docs/ARCHITEKTUR.md   Architektur, Sicherheitskonzept, Protokolle, Phasen
START.bat, UPDATE.bat Starten/Bauen und Ein-Klick-Update
```
