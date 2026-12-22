<p align="center"><img src="docs/img/logo-256.png" width="128" alt="Fluxbolt-Logo: Blitz in einem Rundinstrument"></p>

# Fluxbolt

**Diagnose · Codierung · Tuning** – Werkzeug für den **BMW E46 (320cd und 330d)** über ein
**K+DCAN-USB-Kabel (FTDI)**, dazu sechs weitere BMW und VW im Simulator. Eigener DS2-/KWP2000-Stack, läuft ohne EDIABAS/INPA.
Mit eingebautem **digitalem Zwilling** (Motor, Karosserie, Kombi, Prüfstand, 3D-Modell),
damit alles erst am PC ausprobiert werden kann. Der Name ist markenneutral; das Fahrzeug ist
nur ein Profil.

Im Simulator stehen acht Fahrzeuge zur Wahl (oben in der Kopfzeile), je mit eigenem Motor,
Steuergeräten, Kennlinien, Kombi und Prüfstandsgrenzen:

| Fahrzeug | Motor | Leistung | Kabel-Schalter | Echtes Fahrzeug |
|---|---|---|---|---|
| BMW E46 320cd Coupé (2004) | M47TU, Common-Rail-Diesel | 150 PS / 330 Nm | K-Line, Pin 7+8 gebrückt | nur lesen |
| BMW E46 330d (2004) | M57TU, Reihensechszylinder-Diesel | 204 PS / 410 Nm | K-Line, Pin 7+8 gebrückt | nur lesen |
| BMW E91 318d Touring (2007) | N47, Diesel mit DPF | 143 PS / 300 Nm | D-CAN, nicht gebrückt | nur Simulator |
| BMW E90 335i (2007) | N54, Biturbo-Benziner | 306 PS / 400 Nm | D-CAN, nicht gebrückt | nur Simulator |
| BMW F06 640d Gran Coupé (2013) | N57Z, Biturbo-Diesel mit DPF | 313 PS / 630 Nm | D-CAN, nicht gebrückt | nur Simulator |
| VW Golf 4 1.9 TDI (2003) | ARL, Pumpe-Düse | 150 PS / 320 Nm | K-Line, Pin 7+8 gebrückt | nur Simulator |
| VW Golf 5 2.0 TDI (2006) | BKD, Pumpe-Düse | 140 PS / 320 Nm | D-CAN, nicht gebrückt | nur Simulator |
| VW Golf 6 GTI 2.0 TFSI (2010) | CCZB, Turbo-Benziner | 211 PS / 280 Nm | D-CAN, nicht gebrückt | nur Simulator |

Warum nur der E46 am Kabel läuft: Fluxbolt spricht bisher DS2 und KWP2000 über die K-Line. Dem
Golf 4 fehlt noch der 5-Baud-Verbindungsaufbau (KWP1281), Golf 5, Golf 6, E9x und F06 brauchen CAN.
Das 3D-Modell ist bei allen Fahrzeugen das E46 Coupé; eigene Modelle lassen sich importieren.

> Private Nutzung an eigenen Motorsport-, Show- und Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Privatgelände, Prüfstand oder Rennstrecke. Am echten Fahrzeug ist die
> App **nur lesend**. Fehlerspeicher-Löschen braucht eine Bestätigung je Vorgang. Codieren und
> Datenstände laufen bisher **nur im Simulator**. Keine Wegfahrsperren- und keine
> Abgas-Abschaltfunktionen.

| Codierung & Fahrzeug: 3D-Vorschau, Fahren, Codierliste | Lichtspiel-Editor („Show-Modus“) |
|---|---|
| ![Codierung](docs/img/08_codierung_fahrzeug.png) | ![Lichtspiel](docs/img/13_lichtspiel.png) |

| Verbindung: Kabel einrichten, Nur-Lesen-Schutz | Performance-Timer: Stage 1 gegen Serie |
|---|---|
| ![Kabel-Assistent](docs/img/19_hardware_assistent.png) | ![Performance-Timer](docs/img/18_performance_ergebnis.png) |

| Injektor-Abgleich: Mengenkorrektur und Laufruhe | Prüfstand mit VW Golf 6 GTI |
|---|---|
| ![Injektoren](docs/img/16_injektoren_e46-320cd.png) | ![Golf 6 GTI](docs/img/22_golf6-gti-cczb_pruefstand.png) |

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
| `Einstellungen\` | Tacho-Layout je Fahrzeug (`tacho.json`, `tacho_<fahrzeug>.json`), 3D-Modell-Wahl (`3d-modell.json`), Fahrzeugwahl (`fahrzeug.json`) |
| `Lichtspiele\` | eigene Lichtshows (JSON) aus dem Lichtspiel-Editor |
| `Logs\` | `fluxbolt.log` – Fehlerprotokoll der App |
| `Maps\` | die vier Test-Maps als .bin und eigene Dateien |
| `3D-Modelle\` | importierte .glb/.gltf/.obj (mit .mtl/.bin/Texturen) |
| `Pruefstand\` | Freigabeliste (SHA-256 je gemessenem Datenstand, Sperren) |
| `Traces\` | Raw-Traces der Verbindungen und Telegramm-Exporte (hieß bis 0.3.0 `Mitschnitte\`, wird umbenannt) |
| `Berichte\`, `Aufzeichnungen\` | Fehlerspeicher-Berichte, CSV |

Ein Update, ein Neubau oder das Löschen des Programmordners fasst diesen Ordner nicht an.
Daten aus dem früheren Ordner `Dokumente\E46Toolkit` werden beim ersten Start übernommen
(nichts wird überschrieben oder gelöscht).

## Was die App kann

| Seite | Inhalt | Echtes Auto | Simulator |
|---|---|---|---|
| Verbindung | Simulator (je gewähltem Fahrzeug) oder K+DCAN-Kabel, Steuergeräte-Suche. **Kabel-Assistent** in fünf Schritten: FTDI-Kabel erkennen, Latenz-Timer prüfen, Schalter je Fahrzeug, Zündung, Schutz. **Nur-Lesen-Schutz** (siehe unten). **Raw-Trace** mit einem Klick speichern | lesen | ja |
| Tacho & Fahrpedal | Frei belegbare Rundinstrumente (Drehzahl mit Warn- und Rotbereich je Motor, Geschwindigkeit, Ladedruck Soll/Ist, Rail, Luftmasse, Kühlmittel, Öl, Abgastemperatur, Batterie …), Layout wird gespeichert. Zeiger laufen im Bildschirmtakt weich nach. Fahrpedal 0–100 %, Last (frei drehen, Straße, Prüfstand mit Bremse) | nur Anzeige | ja |
| Live-Daten | Diagramme je Größe, Min/Max, CSV-Aufzeichnung | lesen | ja |
| Fehlerspeicher | Alle Steuergeräte lesen. Je Code (Diesel, Pumpe-Düse und Benziner): Bedeutung, typische Ursachen, Prüfschritte mit Live-Werten, Hinweise vor dem Löschen. Löschen erst nach zwei Bestätigungen, danach Vorher/Nachher-Vergleich und Bericht. **Fehler auslösen (Simulator)**: LMM, Ladedruck, Glühkerze, AGR, Raildruck, Abblendlicht, zufälliger Fehler | lesen, Löschen mit Bestätigung | ja |
| Codierung & Fahrzeug | **Vorschau** mit Splitter und Zoom, Umschalter „3D-Fahrzeug / Kombiinstrument“. 3D-Modell (drehen, zoomen, verschieben; Studio oder Straße bei Dämmerung) mit Standlichtringen, Abblend- und Fernlicht, Nebelscheinwerfern, Blinkern, Rück- und Bremslichtern, drehenden Rädern; Import eigener .glb/.gltf/.obj. **Fahren & Bedienen**: Zündung, Motor, Anfahren, schneller, Anhalten, ZV, Blinker, Licht. **Codierliste** mit 42 Funktionen in GM5, LSZ, Kombi, IHKA und PDC (gruppiert, durchsuchbar, Wirkung am virtuellen Auto), Backup und Rücklese-Vergleich. **Lichtspiel-Editor** (siehe unten) | gesperrt | ja |
| Service & Check | **Gebrauchtwagen-Check**: Kilometerstand aus Kombi, LSZ/FRM, CAS, DDE und Getriebe gleichzeitig lesen und vergleichen, FIN über alle Steuergeräte abgleichen (Alarm bei Abweichung). **Injektor-Abgleich**: Mengenkorrektur, Laufruhe und bei Pumpe-Düse die Schaltzeit je Zylinder als Balken, mit Warnung vor verschlissenen Injektoren. **Service-Intervalle** zurücksetzen. **Batterie registrieren** (Kapazität, Blei-Säure/AGM, IBS). **DPF**: Ruß, Asche, Differenzdruck, Zwangsregeneration mit Vorbedingungen (Kühlmittel > 75 °C, Motor läuft, Tank, keine Fehler) | lesen (km, FIN) | ja |
| Prüfstand | **Vier Test-Maps** je Fahrzeug oder eigene .bin, Prüfung und Checksummen-Korrektur, Hex-Vergleich mit Serie. **Volllastmessung** im Prüfstandsgang: großes Diagramm PS und Nm über Drehzahl, gestrichelte Serienkurve, die Kurve entsteht während der Messung, das Auto dreht dazu in 3D in der Prüfstandshalle (oder fährt auf der Straße). Schadensmodell je Motor (Lader, Rail, Abgas, Kupplung). Ein Schaden sperrt die Datei (SHA-256). Live-Betrieb mit Fahrpedal | – | ja |
| Performance-Timer | Beschleunigungslauf auf der virtuellen Straße: 0–100, 80–120, 100–200 km/h und Viertelmeile, immer mit einem Vergleichslauf auf dem Serienstand. Tempo-Kurve, Streckenbild und Ergebniskarten mit der Differenz zur Serie | – | ja |
| Telegramme | Jeder Rahmen mit Zeitstempel, Filter, Export | ja | ja |
| ECU-Flasher | geplant (Phase 4 am Fahrzeug) | – | – |

### Nur-Lesen-Schutz

Der Schalter steht gut sichtbar auf der Seite „Verbindung“ und in der Kopfzeile. Er ist bei jedem
Start **an** und nach dem Trennen vom Fahrzeug wieder an. Solange er an ist, lässt der Diagnose-Bus am
echten Fahrzeug nur diese Befehle auf die Leitung: Steuergeräte identifizieren (Bosch-Nummer,
Fahrgestellnummer), Live-Daten und Fehlerspeicher lesen. Alles andere wird abgewiesen, bevor ein Byte
gesendet ist. Ausschalten braucht eine Bestätigung und ermöglicht am Fahrzeug nur eines: den
Fehlerspeicher zu löschen. Codieren, Service-Schreibzugriffe und Flashen bleiben auch dann gesperrt.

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

Werte für den E46 320cd. Die anderen Fahrzeuge haben eigene Test-Maps und Grenzen, die Benziner auch
eine Klopfregelung:

| Fahrzeug | Serie | Stage 1 | Stage 2 (an der Grenze) |
|---|---|---|---|
| E46 330d | 205 PS / 408 Nm | 248 PS / 488 Nm | 269 PS / 542 Nm |
| E90 335i | 309 PS / 404 Nm | 343 PS / 448 Nm | 366 PS / 486 Nm |
| Golf 4 1.9 TDI ARL | 151 PS / 319 Nm | 181 PS / 373 Nm | 191 PS / 409 Nm |
| Golf 5 2.0 TDI BKD | 142 PS / 319 Nm | 173 PS / 384 Nm | 186 PS / 418 Nm |
| Golf 6 GTI CCZB | 215 PS / 285 Nm | 242 PS / 319 Nm | 254 PS / 341 Nm |

Die Werte stammen aus dem Motormodell des Simulators, nicht von einem echten Prüfstand. Die
Dateien liegen zusätzlich als .bin in `Dokumente\Fluxbolt\Maps`.

Adressen, Messwert-Positionen, Fehlercode-Zuordnung und Codier-Bits sind noch **nicht am
echten Fahrzeug bestätigt**. Die App kennzeichnet sie als „unbestätigt“. Wie man sie bestätigt,
steht in [docs/ARCHITEKTUR.md](docs/ARCHITEKTUR.md#11-erster-test-am-echten-auto).

## Kommandozeile

Ohne `--port` arbeitet die Kommandozeile immer mit dem Simulator.

```
dotnet run --project src/E46.Cli -- fahrzeuge
dotnet run --project src/E46.Cli -- scan --fahrzeug golf6-gti-cczb
dotnet run --project src/E46.Cli -- live --scenario dyno --duration 20 --csv lauf.csv
dotnet run --project src/E46.Cli -- fehler --defekt VntVacuumLeak
dotnet run --project src/E46.Cli -- pruefstand --fahrzeug e90-335i --preset stage1
dotnet run --project src/E46.Cli -- pruefstand --preset stage2 --export stage2.bin
dotnet run --project src/E46.Cli -- pruefstand --bin stage2.bin
dotnet run --project src/E46.Cli -- scan --port COM3 --trace scan.txt
```

## Tests

```
dotnet test E46Toolkit.slnx
```

281 Kern-Tests (Telegramme, acht Fahrzeugprofile, Sicherheits-Policy, Motormodelle,
Fahrzeugbedienung, Fehlerspeicher, Codierliste mit Wirkung, Lichtspiel, Service-Funktionen,
Injektor-Abgleich, Performance-Timer, Bin-Prüfung, Checksummen, Prüfstand, Test-Maps,
Freigabeliste) und 56 App-Tests (alle Seiten, Kabel-Assistent und Nur-Lesen-Schutz,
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
src/E46.Diagnostics   Suche, Live-Daten, Fehlerspeicher, Codierung (Backup), Service, Injektor-Abgleich, CSV
src/E46.Tuning        Simulator-.bin, Checksummen, Prüfstand, Performance-Timer, Schadensmodell, Freigabeliste
src/E46.Cli           Kommandozeile „e46“
src/E46.App           Desktop-App „Fluxbolt“ (Avalonia), 3D-Software-Renderer, Import .glb/.obj
tests/                xUnit-Tests (Kern + UI)
docs/ARCHITEKTUR.md   Architektur, Sicherheitskonzept, Protokolle, Phasen
START.bat, UPDATE.bat Starten/Bauen und Ein-Klick-Update
```
