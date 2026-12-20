# E46 Toolkit – Architektur

Stand: Phase 1 (Verbindung, Simulator, DS2/KWP2000, Live-Daten). Fahrzeug: BMW E46 320cd,
M47D20TÜ (M47TU, 150 PS), Motorsteuergerät DDE 5.0 (vermutlich Bosch EDC16C1, Bestätigung über
die Bosch-Nummer 0281… folgt).

> **Rahmen.** Private Nutzung an eigenen Motorsport-/Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Gelände, Prüfstand oder Rennstrecke. Das Toolkit enthält keine
> Wegfahrsperren-Funktionen (EWS) und keine Funktionen, die gezielt Abgas- oder
> Sicherheitssysteme abschalten. Die Datei-Pipeline für Phase 4 prüft die **technische
> Integrität** einer .bin-Datei (Kennung, Bereiche, Prüfsummen), nicht deren Kennfeldinhalt.

---

## 1. Überblick

```
┌──────────────────────────────────────────────────────────────────────────┐
│ E46.App (Avalonia, MVVM)              E46.Cli (Kommandozeile „e46“)        │
│  Verbindung · Live-Daten · Telegramme  ports · profile · scan · live · probe │
└───────────────┬──────────────────────────────────────┬───────────────────┘
                │                                      │
┌───────────────▼──────────────────────────────────────▼───────────────────┐
│ E46.Diagnostics   EcuScanner · LiveDataService · CsvRecorder · ProbeService │
└───────────────┬──────────────────────────────────────────────────────────┘
                │
┌───────────────▼──────────────────────────────────────────────────────────┐
│ E46.Protocols   DiagnosticBus (Sperre, Policy, Wiederholung, Keepalive)    │
│                 Ds2Client/Ds2Frame · KwpClient/KwpFrame · KLineLink (Echo)  │
└───────────────┬──────────────────────────────────────────────────────────┘
                │ IKLineTransport (Bytes, Baudrate/Parität, Fast-Init)
      ┌─────────┴───────────────────────────┐
┌─────▼──────────────────────┐  ┌───────────▼───────────────────────────────┐
│ E46.Transport              │  │ E46.Simulator                             │
│ SerialKLineTransport (FTDI)│  │ VirtualKLineBus · DDE/GM5/LSZ/Kombi ·     │
│ PortDiscovery (Latenz)     │  │ EngineModel · Fehler-Einspeisung          │
└────────────────────────────┘  └───────────────────────────────────────────┘
                │                                      │
┌───────────────▼──────────────────────────────────────▼───────────────────┐
│ E46.Core   Fahrzeugprofil (JSON) · Wertecodierung · Trace · Hex · Transport-Vertrag │
└──────────────────────────────────────────────────────────────────────────┘
```

Grundsätze:

1. **Simulation zuerst.** Jede Funktion läuft zuerst gegen den Simulator. Der Simulator
   spricht dieselben Bytes wie das echte Fahrzeug, über dieselbe Schnittstelle
   (`IKLineTransport`). Der Code oberhalb merkt nicht, ob ein Kabel dran ist.
2. **Eine Quelle der Wahrheit.** Adressen, Telegramme, Antwortlängen und Umrechnungen
   stehen im Fahrzeugprofil (`e46_m47tu.json`). Client *und* Simulator lesen dieselbe Datei.
3. **Ehrlich markiert.** Alles, was nicht am echten Fahrzeug bestätigt ist, trägt
   `verified: false` und wird in der Oberfläche als „unbestätigt“ angezeigt.
4. **Sicherheit vor dem Draht.** Eine Freigabeliste (`RequestPolicy`) prüft jede Anfrage,
   *bevor* ein Byte gesendet wird. In Phase 1 sind nur lesende Dienste freigegeben.
5. **Eigenständig.** Kein EDIABAS, kein INPA, keine BMW-DLLs. DS2 und KWP2000 sind selbst
   implementiert.

## 2. Technik

| Bereich | Wahl |
|---|---|
| Sprache/Laufzeit | C# / .NET 10 |
| Oberfläche | Avalonia 12 mit Fluent-2-Theme (dunkel), CommunityToolkit.Mvvm |
| Diagramme | ScottPlot 5 (Avalonia) |
| Serielle Schnittstelle | System.IO.Ports (FTDI-VCP-Treiber, virtueller COM-Port) |
| Tests | xUnit v3, Avalonia.Headless (UI ohne Bildschirm, mit Screenshots) |
| Build | zentrale Paketversionen (`Directory.Packages.props`), Warnungen = Fehler |

## 3. Projekte

| Projekt | Aufgabe |
|---|---|
| `src/E46.Core` | Fahrzeugprofil (Laden + strenge Prüfung), Wert-/Ident-Codierung, Trace-Puffer, Hex-Hilfen, Transport-Vertrag `IKLineTransport`, `LineSettings` |
| `src/E46.Protocols` | DS2- und KWP2000-Rahmen, Clients, `KLineLink` (Echo-Behandlung), `DiagnosticBus` (Sperre, Policy, Wiederholung, Sitzungen, Keepalive), Fehlerklassen |
| `src/E46.Transport` | `SerialKLineTransport` (Lese-Thread, Fast-Init über Break), `PortDiscovery` (FTDI-Erkennung, Latenz-Timer aus der Registry) |
| `src/E46.Simulator` | Virtuelle K-Line mit DDE 5.0 (KWP2000), GM5, LSZ, Kombi (DS2), Motormodell, Fehler-Einspeisung |
| `src/E46.Diagnostics` | Steuergeräte-Suche, Live-Daten-Schleife (blockweise), CSV-Aufzeichnung, Probe-Werkzeug für das echte Fahrzeug |
| `src/E46.Cli` | Kommandozeile `e46` |
| `src/E46.App` | Desktop-App `E46Toolkit.exe` |
| `tests/E46.Tests` | 82 Tests: Rahmen (Golden-Telegramme), Profil, Echo/Policy, Simulator-Integration |
| `tests/E46.App.Tests` | 7 UI-Tests (ohne Bildschirm), erzeugen Screenshots |

## 4. Fahrzeugseite und Kabel

- Der E46 hat **kein D-CAN**. Diagnose läuft über die **K-Line** (OBD-Buchse Pin 7, beim
  E46 zusammen mit Pin 8). Beim K+DCAN-Kabel den Schalter auf **K-Line / „Pin 7+8
  verbunden“** stellen.
- FTDI-Treiber: Im Geräte-Manager → Anschlüsse (COM & LPT) → USB Serial Port → Eigenschaften
  → Anschlusseinstellungen → Erweitert: **Latenz-Timer auf 1 ms**. Die App liest den Wert aus
  der Registry und warnt, wenn er größer als 2 ms ist.
- Manche Kabel schalten über **DTR/RTS** zwischen K-Line und D-CAN um. Beides ist in App
  und CLI einstellbar; Standard: aus.
- Die K-Line ist eine Eindrahtleitung: Was gesendet wird, kommt als **Echo** zurück. Der
  `KLineLink` erkennt das automatisch (Einstellung „Automatisch“) oder lässt es sich fest
  einstellen.

## 5. Protokolle

### DS2 (GM5, LSZ, Kombi)

```
[Adresse] [Länge gesamt] [Daten …] [XOR aller vorherigen Bytes]
9600 Baud, 8 Datenbits, gerade Parität (8E1)
Beispiel GM5 Ident:  00 04 00 04   → Antwort: 00 LL A0 … XOR
```

Statusbyte der Antwort: `A0` OK, `A1` beschäftigt (wird wiederholt), `A2` abgelehnt,
`B0` Parameterfehler, `FF` unbekannter Befehl.

### KWP2000 / ISO 14230 (DDE)

```
[Format 0x80|Länge] [Ziel 0x12] [Quelle 0xF1] [Daten …] [Summe mod 256]
(bei Länge > 63: Format 0x80 + eigenes Längenbyte)
10400 Baud, 8N1
```

- **Fast-Init:** mindestens 300 ms Ruhe, dann 25 ms Low / 25 ms High, danach
  `StartCommunication`: `81 12 F1 81 05` → `83 F1 12 C1 EF 8F C5`.
- **Timing:** P2 (Antwortzeit) und P3 (Pause zwischen Anfragen) aus dem Profil. Die Sitzung
  schläft nach P3max = 5 s ohne Verkehr ein. Der Bus sendet daher alle 2 s
  `TesterPresent` (`81 12 F1 3E C2`) und baut die Sitzung nach einem Timeout selbstständig
  neu auf.
- **NRC 0x78** („Antwort folgt“) wird abgewartet, andere negative Antworten werden als
  `NegativeResponseException` mit deutschem Klartext gemeldet.
- Fremde Telegramme auf der Leitung werden verworfen, nicht als Antwort fehlgedeutet.

### DiagnosticBus

Der Bus ist die einzige Stelle, über die Anfragen laufen:

1. **Policy prüfen** – gesperrt ⇒ `RequestBlockedException`, Zähler „blockiert“, kein Byte
   auf der Leitung.
2. Leitung umschalten, falls das Steuergerät eine andere Baudrate/Parität braucht
   (DS2 ↔ KWP).
3. KWP-Sitzung sicherstellen (Fast-Init + StartCommunication, wenn nötig).
4. Senden, Antwort lesen, Echo und Prüfsumme prüfen.
5. Vorübergehende Fehler (Timeout, Prüfsumme, „beschäftigt“) bis zu `Retries` mal
   wiederholen.
6. Statistik führen (Anfragen, Ø Antwortzeit, Timeouts, Prüfsummenfehler, Wiederholungen).

Alle Zugriffe laufen über eine Sperre (`SemaphoreSlim`), damit Live-Daten, Keepalive und
Suche sich nie gegenseitig ins Telegramm fahren.

## 6. Sicherheitskonzept

### Phase 1 (jetzt): nur lesen

`RequestPolicy.ReadOnly` erlaubt ausschließlich:

| Protokoll | Erlaubt |
|---|---|
| DS2 | `00` Identifikation, `0B` Status/Messwerte |
| KWP2000 | `81` StartCommunication, `82` StopCommunication, `3E` TesterPresent, `10 81` Standard-Diagnosesitzung, `1A` Ident lesen, `21` Messwertblock lesen, `22` Daten lesen, `18` Fehlerspeicher lesen |

Alles andere – z. B. Programmiersitzung `10 85`, Fehler löschen, Codierung schreiben,
Flash-Dienste `34/36/37` – wird **vor** dem Senden abgewiesen. Das ist durch Tests
abgesichert.

### Phasen 2–4: schreiben nur mit eigener Freigabe

Für jede schreibende Phase kommt eine **eigene, eng gefasste Policy** dazu, die nur für den
jeweiligen Vorgang aktiv ist und nach Bestätigung durch dich eingeschaltet wird. Geplant:

- **Phase 2 Fehlerspeicher:** Löschen nur nach Bestätigung, danach erneut lesen und
  vergleichen.
- **Phase 3 Codierung:** Vor jeder Änderung automatisches Backup der Codierdaten (Rohbytes
  + SHA-256). Es werden nur Bitpositionen geändert, die für den gelesenen Codier-Index
  hinterlegt und geprüft sind. Danach Rücklese-Vergleich, Wiederherstellung mit einem
  Klick.
- **Phase 4 Flashen (DDE):**
  1. *Preflight:* Ladegerät angeschlossen, Batteriespannung ≥ 13,0 V (live gemessen),
     Motor aus (Drehzahl 0), Laptop am Netzteil, Backup des Steuergeräts vorhanden.
  2. *Datei-Prüfung:* Größe und Kennung passen zur gelesenen Hard-/Software-Nummer,
     Bereichskarte stimmt, Hex-Vergleich mit dem Backup, Prüfsummen prüfen und – nur mit
     verifiziertem Algorithmus – korrigieren.
  3. *Ablauf als Zustandsautomat mit Journal:* Jeder Schritt wird protokolliert. Bricht
     der Vorgang ab, kann die App an der richtigen Stelle wieder aufsetzen (Recovery).
  4. *Spannungsüberwachung während des Schreibens:* Fällt die Spannung unter die Grenze,
     wird vor dem nächsten Block angehalten.
  5. Alles zuerst vollständig gegen den Simulator, inklusive Abbrüchen und
     Spannungseinbrüchen.

Die Datei-Pipeline ist bewusst **generisch**: Sie prüft Integrität und Prüfsummen jeder
.bin-Datei für dieses Steuergerät, egal welche Kennfelder darin verändert wurden (z. B. eigene
Motorsport-Kennfelder für den Prüfstand). Der Inhalt der Kennfelder liegt in deiner
Verantwortung.

## 7. Fahrzeugprofil (`src/E46.Core/Profiles/e46_m47tu.json`)

- `lines`: Leitungsparameter `ds2` (9600 8E1) und `kwp` (10400 8N1, Fast-Init, P2/P3).
- `ecus`: DDE, GM5, LSZ, KOMBI mit Adresse, Protokoll, Ident-Anfrage, Antwortlänge,
  Feldern (Teilenummer, Bosch-Nummern, Codier-Index …) und Messwertblöcken.
- `measurements`: je Messwert Steuergerät, Block, Byte-Position, Datentyp, Faktor/Offset,
  Nachkommastellen, Bereich, Diagramm und `verified`.
- `charts`: ein Diagramm je physikalischer Größe (nie zwei Y-Achsen).

Das Profil wird beim Laden streng geprüft (z. B. Messwert außerhalb der Blocklänge,
doppelte IDs, unbekannte Steuergeräte). Fehler werden gesammelt gemeldet. Mit
`--profile datei.json` (CLI) lässt sich ein angepasstes Profil testen, ohne neu zu bauen.

### Was ist bestätigt, was ist Annahme?

| Punkt | Stand |
|---|---|
| DS2- und KWP2000-Rahmenaufbau, Prüfsummen, Fast-Init-Ablauf | Norm bzw. gut dokumentiert, durch Golden-Telegramm-Tests abgesichert |
| Adressen DDE 0x12, GM5 0x00, LSZ 0xD0, Kombi 0x80 | Literatur, **am Fahrzeug unbestätigt** |
| DDE spricht KWP2000 auf K-Line (10400 Baud) | Annahme, **unbestätigt** → `e46 probe --detect` |
| Messwertblöcke `21 01/02/03` und Byte-Positionen | Platzhalter-Layout, **unbestätigt** → `e46 probe --lids` |
| Kombi-Status `0B` | Annahme, **unbestätigt** |
| Simulator-Werte | plausibles Modell, **keine** Messwerte eines echten Motors |

## 8. Simulator

`SimulatedVehicle.Create(profile)` liefert einen `VirtualKLineBus`, der sich wie ein
Kabel am Auto verhält:

- **Byte-genau:** Telegramme werden geparst, beantwortet, mit Echo zurückgespielt.
  Falsche Baudrate/Parität ⇒ keine Antwort (wie in echt).
- **DDE 5.0 (KWP2000):** braucht Fast-Init vor `81`, schläft nach P3max ein,
  Programmiersitzung wird abgelehnt (NRC 0x22).
- **GM5, LSZ, Kombi (DS2):** Ident und Status.
- **Motormodell M47TU:** Turbolader mit Verzögerung, Rauchbegrenzung, Drehmomentbegrenzung
  (~56 mg/Hub), Schubabschaltung, Warmlauf, Raildruck-Regelung, Bordspannung.
- **Szenarien:** Zündung an (Motor aus), Leerlauf, Gasstöße, Prüfstand-Volllastzug
  (1300 → 4400 1/min, dann Schub), Fahrpedal von Hand.
- **Fehler-Einspeisung:** Antworten verwerfen (%), Prüfsumme verfälschen (%), zusätzliche
  Latenz, „Antwort folgt“ (NRC 0x78), Kabel abgezogen, Echo an/aus.

## 9. Desktop-App

- **Verbindung:** Simulator oder K+DCAN-Kabel (COM-Port, Echo, DTR/RTS,
  Latenz-Warnung), Szenario und Fehler-Einspeisung, Steuergeräte-Suche mit
  Ident-Feldern und Rohdaten.
- **Live-Daten:** Messwert-Auswahl (Kern/Alle/Keine), Kacheln mit Min/Max, Diagramme je
  Größe (Ist durchgezogen, Soll gestrichelt), Zeitfenster 15–120 s, Abfrageintervall,
  CSV-Aufzeichnung (Excel-tauglich: Semikolon, Dezimalkomma).
- **Telegramme:** jeder gesendete/empfangene Rahmen mit Zeitstempel, Filter, Pause,
  Export.
- **Kopfzeile:** Modus-Anzeige (SIMULATION orange / LIVE-FAHRZEUG rot / nicht verbunden) und
  „NUR LESEN“.
- **Ablage:** `Dokumente\E46Toolkit\Aufzeichnungen` (CSV), `…\Mitschnitte` (Trace).

Technisch: MVVM. Die Bus-Zugriffe laufen in Hintergrund-Tasks, Ergebnisse gehen per
Dispatcher auf den UI-Thread. Der Trace wird gepuffert und 5× pro Sekunde in die Liste
übernommen, damit die Oberfläche auch bei vielen Telegrammen flüssig bleibt.

## 10. Kommandozeile

```
e46 ports                                   COM-Ports (FTDI markiert, Latenz)
e46 profile                                 Profil mit verified-Status
e46 scan  [--port COM3]                     Steuergeräte suchen
e46 live  [--port COM3] --values rpm,boost_act --csv lauf.csv --duration 30
e46 probe --port COM3 --ecu DDE --detect --lids 00-FF --ident 80-9F --out probe.json
```

Ohne `--port` arbeitet die CLI **immer** mit dem Simulator. `--trace datei.txt` schreibt den
Telegramm-Mitschnitt mit.

## 11. Erster Test am echten Auto

1. FTDI-Latenz auf 1 ms stellen (siehe Abschnitt 4), Kabel-Schalter auf K-Line.
2. Ladegerät anschließen, Zündung an (Klemme 15), Motor aus.
3. `e46 ports` → COM-Port des Kabels notieren.
4. `e46 scan --port COM3 --trace scan.txt`
   - Keine Antwort? Echo-Einstellung (`--echo on/off`) und `--dtr`/`--rts` probieren.
5. `e46 probe --port COM3 --ecu DDE --detect --lids 00-FF --ident 80-9F --out dde.json --trace probe.txt`
6. Motor im Leerlauf: `e46 live --port COM3 --duration 30 --csv leerlauf.csv`
   - Plausibel? Drehzahl ~800 1/min, Kühlmittel wie im Kombi, Batteriespannung ~14 V.
7. `scan.txt`, `probe.txt`, `dde.json` und `leerlauf.csv` zurückgeben: Damit werden
   Adressen, Blöcke und Byte-Positionen im Profil korrigiert und auf `verified: true`
   gesetzt.

Bis dahin sind am Fahrzeug nur die Identifikation und das Probe-Werkzeug sinnvoll. Live-Werte
mit „unbestätigt“-Markierung können falsch umgerechnet sein.

## 12. Phasen

| Phase | Inhalt | Stand |
|---|---|---|
| 1 | Grundgerüst, DS2/KWP2000, Simulator, Live-Daten, CLI, App | **fertig** |
| 2 | Fehlerspeicher lesen/löschen (DDE über KWP `18`/`14`, DS2-Steuergeräte) | nach Freigabe |
| 3 | Codierung GM5/LSZ/Kombi mit Backup und Rücklese-Vergleich | nach Freigabe |
| 4 | DDE lesen, .bin prüfen, Prüfsummen, sicher flashen | nach Freigabe, braucht Bosch-Nummer 0281… |

## 13. Bauen und Testen

```
dotnet build E46Toolkit.slnx
dotnet test  E46Toolkit.slnx
dotnet run --project src/E46.App
dotnet run --project src/E46.Cli -- scan
```

UI-Screenshots erzeugen: Umgebungsvariable `E46_SCREENSHOT_DIR` auf einen Ordner setzen und
`dotnet test tests/E46.App.Tests` ausführen.
