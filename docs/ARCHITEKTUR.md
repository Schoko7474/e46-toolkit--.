# TrackCore – Architektur

App-Name: **TrackCore** (markenneutral, bis Version 0.6 „Fluxbolt“). Das Logo – Sechskant, Tacho-Ring, Blitz – zeichnet
`tools/make_icon.py`; daraus entstehen `Brand.axaml` (App), `app.ico` (16–256 px, kleine Größen vereinfacht) und
`docs/img/logo.svg`.
Auch Lösung, Projekte und Namespaces heißen seit 0.11 `TrackCore`. „E46“ steht nur noch für das Fahrzeug, etwa im
Profil `e46_m47tu.json` und im 3D-Modell `E46CoupeModel`.

Stand (Version 0.12.2): Diagnose am Fahrzeug liest über K-Line, D-CAN, ENET, TP2.0, UDS und KWP1281.
Codierung, Service-Funktionen und Prüfstand laufen als digitaler Zwilling im Simulator, die
Kennfeld-Werkstatt arbeitet mit echten .bin-Dateien, der Live Stage-Check wertet Testfahrten am Fahrzeug lesend aus. Der Katalog kennt 501 Modelle von BMW, VW, Audi, Seat und
Škoda; Tuning ist für alle BMW E- und F-Baureihen und drei VW freigegeben.
Referenzfahrzeug ist der BMW E46 320cd von 2004, M47D20TÜ (M47TU, 150 PS), Motorsteuergerät DDE 5.0
(vermutlich Bosch EDC16C1, Bestätigung über die Bosch-Nummer 0281… folgt).

> **Rahmen.** Private Nutzung an eigenen Motorsport-/Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Gelände, Prüfstand oder Rennstrecke. TrackCore enthält keine
> Wegfahrsperren-Funktionen (EWS) und keine Funktionen, die an echten Steuergeräten Abgas- oder
> Sicherheitssysteme abschalten. Das Hardware-Setup des Prüfstands verändert nur das Motormodell. Die
> Kennfeld-Werkstatt prüft die **technische Integrität** einer .bin-Datei (Kennung, Bereiche, Prüfsummen) und
> sperrt den Export von Dateien über den Motorschutz-Grenzen.

---

## 1. Überblick

```
┌────────────────────────────────────────────────────────────────────────────────┐
│ TrackCore.App (Avalonia, MVVM)              TrackCore.Cli (Kommandozeile)      │
│  Verbindung · Diagnose & Fehlerspeicher ·   ports · profile · scan · live ·    │
│  Live-Daten · Codierung & Fahrzeug ·        probe · fehler · pruefstand ·      │
│  Service & Check · Prüfstand · Timer ·      fahrzeuge                          │
│  Kennfeld-Werkstatt · Stage-Check · Telegramme (LiveDataHub)                   │
└───────┬──────────────────────────────────────────┬──────────────────┬──────────┘
        │                                          │                  │
┌───────▼──────────────────────────────────────────▼───────┐ ┌────────▼──────────┐
│ TrackCore.Diagnostics  VehicleDetector · EcuScanner ·    │ │ TrackCore.Tuning  │
│  Live · FaultMemoryService · CodingService ·             │ │ SimBin · Dyno ·   │
│  CsvRecorder · Probe                                     │ │ DamageMonitor ·   │
└───────┬──────────────────────────────────────────────────┘ │ ApprovalStore     │
        │                                                    └────────┬──────────┘
┌───────▼──────────────────────────────────────────────────┐          │
│ TrackCore.Protocols  DiagnosticBus (Sperre, Policy je    │          │
│  Anfrage, Wiederholung, Keepalive) · DS2 · KWP2000 ·     │          │
│  KLineLink · Gateways: ENET · CAN (D-CAN, TP2.0, UDS) ·  │          │
│  KWP1281                                                 │          │
└───────┬──────────────────────────────────────────────────┘          │
        │ IKLineTransport (Bytes, Baudrate/Parität, Fast-Init)        │
   ┌────┴─────────────────────────┐                                   │
┌──▼─────────────────────────┐ ┌──▼───────────────────────────────────▼──────────┐
│ TrackCore.Transport        │ │ TrackCore.Simulator  VirtualKLineBus ·          │
│ SerialKLineTransport (FTDI)│ │ DDE/GM5/LSZ/Kombi · EngineModel (Kennlinien,    │
│ PortDiscovery (Latenz)     │ │ Defekte, Eigendiagnose) · BodyModel (ZV, Licht) │
└───────┬────────────────────┘ └──────────────────┬──────────────────────────────┘
        │                                         │
┌───────▼─────────────────────────────────────────▼──────────────────────────────┐
│ TrackCore.Core  Fahrzeugprofil (JSON) · Fehlercode-Wissen · Codier-Katalog ·   │
│           Kennlinien (TuneMap) · Wertecodierung · Trace · Transport-Vertrag    │
└────────────────────────────────────────────────────────────────────────────────┘
```

Grundsätze:

1. **Simulation zuerst.** Jede Funktion läuft zuerst gegen den Simulator. Der Simulator
   spricht dieselben Bytes wie das echte Fahrzeug, über dieselbe Schnittstelle
   (`IKLineTransport`). Der Code oberhalb merkt nicht, ob ein Kabel dran ist.
2. **Eine Quelle der Wahrheit.** Adressen, Telegramme, Antwortlängen und Umrechnungen
   stehen im Fahrzeugprofil (z. B. `e46_m47tu.json`). Client *und* Simulator lesen dieselbe Datei.
3. **Ehrlich markiert.** Alles, was nicht am echten Fahrzeug bestätigt ist, trägt
   `verified: false` und wird in der Oberfläche als „unbestätigt“ angezeigt.
4. **Sicherheit vor dem Draht.** Eine Freigabeliste (`RequestPolicy`) prüft jede Anfrage,
   *bevor* ein Byte gesendet wird. Standard ist „nur lesen“. Schreibende Dienste bekommen
   eine eigene, eng gefasste Freigabe nur für die eine Anfrage.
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
| `src/TrackCore.Core` | Fahrzeuge (`VehicleCatalog`: neun Referenzfahrzeuge mit eigenen Kennlinien, dazu `Vehicles/Data/generations.txt` und `models.txt`; `VehicleSelection` für die Auswahlstufen, `EcuFamilies`), `VinDecoder`, Fahrzeugprofile (Laden + strenge Prüfung), Wert-/Ident-Codierung, Trace-Puffer, Hex-Hilfen, Transport-Vertrag `IKLineTransport`, `LineSettings`, Fehlercodes (SAE J2012) + Reparaturwissen (`Faults/dtc_m47tu.json`, `dtc_pd.json`, `dtc_petrol.json`), VAG-Messwertformeln (`VagFormula`), Codier-Katalog (49 Funktionen beim E46) und NCS-Expert-Auszug (`NcsTrace`), Kennlinien `TuneMap`, Lichtspiel (`Lighting/LightShow`), Service-Telegramme |
| `src/TrackCore.Protocols` | Gateways für D-CAN, ENET, TP2.0, UDS und KWP1281, SLCAN-Treiber, ISO-TP, DS2- und KWP2000-Rahmen, Clients, `KLineLink` (Echo-Behandlung), `DiagnosticBus` (Sperre, Policy, Wiederholung, Sitzungen, Keepalive), Fehlerklassen |
| `src/TrackCore.Transport` | `SerialKLineTransport` (Lese-Thread, Fast-Init über Break), `PortDiscovery` (FTDI-Erkennung, Latenz-Timer aus der Registry) |
| `src/TrackCore.Simulator` | Virtuelle K-Line je Fahrzeug (DDE per KWP2000, Karosserie-Steuergeräte per DS2), Motormodell mit Antriebsstrang und DPF (Common-Rail, Pumpe-Düse und Turbo-Benziner), 18 typische Defekte (Auswahl je Fahrzeug) mit Eigendiagnose, Karosserie (ZV, Licht, Blinker, Kombi, IHKA, PDC) mit Codierspeicher, Service-Modell (km und FIN je Steuergerät, CBS/SIA, Batterie/IBS), Fehler-Einspeisung |
| `src/TrackCore.Diagnostics` | Automatische Erkennung (`Detection/`), Steuergeräte-Suche, Live-Daten-Schleife (blockweise), Fehlerspeicher lesen/löschen, Codieren mit Backup und Rücklese-Vergleich, Service-Client (km/FIN lesen, Service, Batterie, DPF), Injektor-Abgleich (`InjectorBalance`), Stage-Check (`StageCheck`, `StageReport`), CSV-Aufzeichnung, Probe-Werkzeug für das echte Fahrzeug |
| `src/TrackCore.Tuning` | Simulator-Datenstand (.bin) mit Checksummen, Prüfung und Korrektur, Hex-Vergleich, virtueller Prüfstand, Performance-Timer, Schadensmodell, Freigabeliste; `EcuFiles/` für echte .bin-Dateien (Kennung, Vergleich, Kennfeldsuche, Definitionen, Motorschutz, Prüfsummen) |
| `src/TrackCore.Cli` | Kommandozeile `trackcore-cli` |
| `src/TrackCore.App` | Desktop-App `TrackCore.exe` (Avalonia), 3D-Software-Renderer, Import .glb/.gltf/.obj |
| `tests/TrackCore.Tests` | 541 Tests: Rahmen (Golden-Telegramme), Gateways gegen nachgebildete Steuergeräte, automatische Erkennung, Fahrzeugkatalog, Echo/Policy, Simulator-Integration, Motormodelle aller Fahrzeuge, Hardware-Setup, Fehlerspeicher, Codierliste mit Wirkung, Lichtspiel, Service, Injektor-Abgleich, Performance-Timer, Bin-Prüfung, Prüfstand, Kennfeld-Werkstatt, Stage-Check |
| `tests/TrackCore.App.Tests` | 152 UI-Tests (ohne Bildschirm), darunter Start mit jedem Fahrzeug und jeder Motorbauart; erzeugen Screenshots |

## 4. Fahrzeugseite und Kabel

- Der E46 hat **kein D-CAN**. Diagnose läuft über die **K-Line** (OBD-Buchse Pin 7, beim
  E46 zusammen mit Pin 8). Beim K+DCAN-Kabel den Schalter auf **K-Line / „Pin 7+8
  verbunden“** stellen.
- FTDI-Treiber: Im Geräte-Manager → Anschlüsse (COM & LPT) → USB Serial Port → Eigenschaften
  → Anschlusseinstellungen → Erweitert: **Latenz-Timer auf 1 ms**. Die App liest den Wert aus
  der Registry und warnt, wenn er größer als 2 ms ist.
- **Kabel-Assistent** (`HardwareAssistant`, Seite „Verbindung“): fünf Schritte – FTDI-Kabel,
  Latenz-Timer, Schalterstellung, Zündung, Nur-Lesen-Schutz. Die Regeln sind reine Funktionen ohne
  Oberfläche und einzeln getestet. Ein frisch eingestecktes FTDI-Kabel wird innerhalb von zwei
  Sekunden erkannt und ausgewählt.
- Adapter und Leitung stehen je Baureihe in `generations.txt` (Spalte „Leitungen“):

  | Leitung | Baureihen | Adapter |
  |---|---|---|
  | K-Line (DS2, KWP2000) | BMW E36, E39, E46 | K+DCAN-Kabel, Pin 7+8 gebrückt |
  | D-CAN | BMW E60/E61, E9x, F-Baureihen | K+DCAN-Kabel, nicht gebrückt |
  | ENET | BMW F- und G-Baureihen | ENET-Kabel (OBD auf Netzwerk) |
  | KWP1281 | ältere VAG-Fahrzeuge | K+DCAN-Kabel, Schalter auf K-Line |
  | TP2.0, UDS | VAG ab etwa 2003 | CAN-Adapter mit SLCAN-Befehlssatz |

  Das K+DCAN-Kabel übersetzt auf der D-CAN-Stellung nur BMW-Telegramme. Für VAG über CAN reicht es nicht.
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

### KWP2000* (BMW)

```
[0xB8] [Ziel 0x12] [Quelle 0xF1] [Länge] [Daten …] [XOR]
9600 Baud, 8E1, ohne Reizung und ohne StartCommunication
```

Die Diagnosebeschreibungen der DDE 5.0 nennen dieses Format (`B8 12 F1 04 2C 10 …`), die Baudrate ist überliefert.
`LineSettings.Framing = BmwStar` schaltet es ein. Die Erkennung probiert an der K-Line nacheinander KWP2000 mit
Fast-Init, KWP2000* und DS2; antwortet die DDE auf KWP2000*, stellt `LiveProfiles.OverKwpStar` das 320cd-Profil um.
Fehlercodes sind auf diesem Weg BMW-Nummern, keine P-Codes.

**Messwerte lesen:** `2C 10 <Kennung> …` (eine bis zehn Kennungen zu 2 Byte) → `6C 10 <Wert> …` (je 2 Byte, High zuerst).
Zehn Werte passen in ein Telegramm, das ergibt mit dem zweiten Block rund fünf Messungen je Sekunde.

### Gateways (`TrackCore.Protocols/Gateway`)

Oberhalb von `IKLineTransport` bleibt alles gleich: `DiagnosticBus`, Policy, Fehlerspeicher und Live-Daten
arbeiten immer mit KWP-Rahmen. Ein `GatewayTransport` nimmt den Rahmen entgegen, übersetzt ihn und liefert die
Antwort als KWP-Rahmen zurück. Die Leitungseinstellung `Sessionless` schaltet dabei Fast-Init und
`TesterPresent` ab.

| Klasse | Übersetzung |
|---|---|
| (keine) | D-CAN über das K+DCAN-Kabel: gleiche KWP-Rahmen mit 115200 Baud 8N1, das Kabel übersetzt selbst |
| `EnetTransport` | UDS über TCP 6801, Fahrzeugsuche per UDP 6811 (liefert die Fahrgestellnummer mit) |
| `CanGatewayTransport` + `IsoTpChannel` | UDS über ISO-TP (VAG) und D-CAN am CAN-Adapter |
| `CanGatewayTransport` + `Tp20Channel` | KWP2000 über VAG TP2.0 mit Kanalaufbau und Bestätigungen |
| `Kwp1281Transport` | 5-Baud-Aufbau und Blockprotokoll älterer VAG-Fahrzeuge |

Die logischen Adressen und CAN-IDs der VAG-Steuergeräte sind Annahmen und am Fahrzeug **unbestätigt**.

### Automatische Erkennung (`VehicleDetector`)

1. `ConnectionRoutes` (App) stellt die Wege zusammen, die der Adapter kann. Leitungen des eingestellten
   Fahrzeugs kommen zuerst.
2. Je Weg fragt der Detektor wenige Steuergeräte ab. Der erste Weg mit Antwort gewinnt.
3. Fahrgestellnummer lesen (`VinDecoder`). VAG: Stelle 7–8 Baureihe, Stelle 10 Modelljahr. BMW: nur Marke,
   denn die Zuordnung der Typschlüssel ist nicht frei verfügbar und wird nicht geraten.
4. `VehicleMatcher` vergleicht Fahrgestellnummer, Protokoll und Motorkennung mit dem Katalog. Ergebnis:
   sicher, bitte prüfen oder unbekannt, jeweils mit Begründung.
5. Eine Bestätigung landet in `Einstellungen\fahrgestellnummern.json` (`KnownVehicles`), nur auf dem PC.

Der ganze Ablauf benutzt ausschließlich lesende Dienste und läuft unter dem Nur-Lesen-Schutz.

### DiagnosticBus

Der Bus ist die einzige Stelle, über die Anfragen laufen:

1. **Policy und Nur-Lesen-Schutz prüfen** – gesperrt ⇒ `RequestBlockedException`, Zähler
   „blockiert“, kein Byte auf der Leitung.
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

### Grundregel: nur lesen

`RequestPolicy.ReadOnly` ist die Standard-Policy des Busses und erlaubt ausschließlich:

| Protokoll | Erlaubt |
|---|---|
| DS2 | `00` Identifikation, `04` Fehlerspeicher lesen, `0B` Status/Messwerte |
| KWP2000 | `81` StartCommunication, `82` StopCommunication, `3E` TesterPresent, `10 81` Standard-Diagnosesitzung, `1A` Ident lesen, `21` Messwertblock lesen, `22` Daten lesen, `18` Fehlerspeicher lesen, `17` Umweltbedingungen lesen, `2C 10` mit 1 bis 10 Kennungen (BMW: Messwerte lesen; alle anderen Unterfunktionen von `2C` bleiben gesperrt) |
| UDS, OBD | `10 01`/`10 89` Standardsitzung, `19` Fehlerspeicher lesen, `22` Daten lesen, OBD `01`, `03`, `09` |

Alles andere – z. B. Programmiersitzung `10 85`, Codierung schreiben, Flash-Dienste
`34/36/37` – wird **vor** dem Senden abgewiesen. Das ist durch Tests abgesichert.

### Freigabe je Anfrage

Schreibende Dienste laufen nur mit einer Freigabe, die der Aufrufer **für genau diese eine
Anfrage** mitgibt: `bus.RequestAsync(…, elevation: RequestPolicy.X)`. Die Standard-Policy
bleibt dabei „nur lesen“.

| Freigabe | Zusätzlich erlaubt | Wo |
|---|---|---|
| `FaultClear` | DS2 `05`, KWP `14` (Fehlerspeicher löschen) | Fahrzeug und Simulator. Die App löscht erst nach einer Rückfrage, schreibt vorher einen Bericht und liest danach erneut. Kommt ein Code sofort wieder, wird das gemeldet. |
| `ActuatorControl` | KWP `30` mit den Kennungen C2, C3, C6, C7 (DDE 5 bis 7), UDS `2F` mit 60B6, 60BE, 60DA samt Sitzung `10 03` (DDE 7, F-Baureihen), KWP1281 Stellglieddiagnose | Fahrzeug und Simulator. `ActuatorService` prüft vorher Motorzustand und Kennung, begrenzt den Stellwert auf 20 bis 70 % und gibt das Bauteil am Ende immer zurück. Trägt ein Test im `WorkshopCatalog` ein `Risk` (Injektor-Abschaltung), braucht er zusätzlich fünf Klicks auf den Sicherheits-Schalter; die Freigabe erlischt beim Verlassen der Seite. |
| `AdaptationReset` | KWP `30 F6 07 01` (Mengenmittelwert-Adaption) | Fahrzeug nur mit DDE 6, sonst Simulator |
| `SimulatedCoding` | DS2 `08`/`09` (Codierbereich lesen/schreiben) | **nur Simulator** (`SimulatorOnly`). Am echten Kabel wird die Anfrage abgewiesen, weil das Codier-Layout nicht bestätigt ist. |
| `SimulatedService` | DS2 `0E`, KWP `31`/`3B` (Service zurücksetzen, Batterie registrieren, DPF-Regeneration) | **nur Simulator** (`SimulatorOnly`). Die Telegramme sind ein Modell (`ServiceTelegrams`). |

### Nur-Lesen-Schutz (Safe-Read)

`DiagnosticBus.SafeRead` ist eine zweite Sperre über den Freigaben: Solange sie an ist, gilt am echten
Kabel ausschließlich `RequestPolicy.SafeRead` (derselbe Umfang wie „nur lesen“), **auch wenn der
Aufrufer eine Freigabe mitgibt**. Sie ist bei jedem Programmstart an, `AppState` schaltet sie nach dem
Trennen vom Fahrzeug wieder ein, und das Ausschalten braucht eine Bestätigung auf der Seite
„Verbindung“. Ausgeschaltet werden am Fahrzeug `FaultClear`, `ActuatorControl` und `AdaptationReset` möglich.
`SimulatedCoding` und `SimulatedService` bleiben am Kabel immer gesperrt. Der Simulator ist vom Schutz
nicht betroffen. Jedes Umschalten steht im Raw-Trace.

### Service & Fahrzeug-Check

Der Gebrauchtwagen-Check **liest** nur: Kilometerstand und Fahrgestellnummer aus jedem
Steuergerät, das sie speichert (Kombi, LSZ/FRM, EWS/CAS, DDE, Getriebe), und vergleicht sie.
Weicht ein Kilometerstand um mehr als 1 000 km nach unten ab oder trägt ein Steuergerät eine
andere FIN, schlägt die Seite Alarm und nennt das Steuergerät. EWS/CAS wird dabei
ausschließlich für Kilometerstand und FIN gelesen – TrackCore hat keine
Wegfahrsperren-Funktionen. Service zurücksetzen, Batterie registrieren und die
DPF-Zwangsregeneration schreiben und laufen deshalb nur im Simulator. Die Zwangsregeneration
prüft vorher: Motor läuft, Kühlmittel über 75 °C, Fahrzeug steht, kein Notlauf, Tank nicht
fast leer; die App zeigt jede Vorbedingung mit Ist-Wert.

### Lichtspiel

Der Lichtspiel-Editor steuert ausschließlich das **virtuelle** Fahrzeug (`LightsOverride` des
3D-Modells). Am echten Fahrzeug wäre das ein Stellgliedtest (schreibend); der Editor ist dort
ausgeblendet und eine laufende Show stoppt beim Wechsel auf das echte Fahrzeug. Vorlagen mit
schnellem Takt bleiben bei mindestens 120 ms je Schritt.

### Codierung (Phase 3)

`CodingService.WriteAsync`: 1. aktuellen Stand lesen, 2. Backup als JSON mit SHA-256 ablegen
(`Dokumente\TrackCore\Codierung-Backups`), 3. schreiben, 4. zurücklesen und Byte für Byte
vergleichen. Weicht etwas ab, wird das Backup sofort zurückgeschrieben. Backups werden beim
Laden über den SHA-256 geprüft. Am echten Fahrzeug braucht es später den Codier-Index je
Steuergerät und bestätigte Bitpositionen. Bis dahin bleibt Codieren auf den Simulator
beschränkt.

### Datenstände und Kennfeld-Werkstatt (Phase 4)

Der **Prüfstand im Simulator** (Abschnitt 8) führt eine Freigabeliste
(`Dokumente\TrackCore\Pruefstand\freigaben.json`): Jede gemessene Datei wird mit ihrem
SHA-256 als „gesperrt“ oder „Prüfstand bestanden“ eingetragen. Eine Sperre ist **endgültig**.
Erst eine geänderte Datei (neuer Hash) bekommt eine neue Chance. „Bestanden“ gilt für das Motormodell und ist
**keine** Freigabe für ein echtes Fahrzeug.

Die **Kennfeld-Werkstatt** (`TrackCore.Tuning/EcuFiles`) bearbeitet echte .bin-Dateien und spricht nie mit dem Fahrzeug:

| Schritt | Klasse | Regel |
|---|---|---|
| Kennung | `EcuFileInspector` | Steuergerätefamilie, Bosch-Nummern 0281/0261 und 1037/1039, Größe, SHA-256; erkennt verschlüsselte, leere und Simulator-Dateien |
| Vergleich | `ByteDiff`, `EcuWorkshop` | Original gegen eigene Datei; Kennungen des verbundenen Fahrzeugs werden mitgeprüft. Falsches Steuergerät, andere Softwarenummer, Simulator-, leere und verschlüsselte Dateien sperren den Export |
| Kennfelder | `MapDefinitionReader`, `MapFinder` | Namen und Adressen kommen aus der Definition des Benutzers (`.xdf`, `.csv`). Ohne sie sucht der Finder Strukturen aus Länge, Achsen und Daten und nennt sie „vermutlich Kennfeld“ |
| Vorlage | `MapSearch`, `EcuTemplates` | `Vorlagen/EDC16C1-Vorlage.csv` beschreibt fünf Kennfelder über Aufbau, Achsen und Wertebereich (`suche` statt Adresse). Ein Zweck gilt erst als erkannt, wenn mehrere passende Kennfelder innerhalb von 4 KiB liegen (Begrenzer drei, Sollwerte zwei gleicher Größe); so fielen an sechs echten EDC16C31-Dateien alle Scheintreffer weg. Eigene Definitionen ergänzt die Vorlage beim M47TU. Bestätigte Adressen für die EDC16C1 gibt es nicht öffentlich, deshalb liefert TrackCore keine mit. Treffer im Original heißen „vermutet“, fehlende stehen als „nicht prüfbar“ |
| Export | `FlashExport` | Prüfsummen rechnen, eindeutiger Name, Prüfbericht. Ohne nachgewiesenes Verfahren `PRUEFSUMME-OFFEN` im Namen. `Create` lehnt gesperrte Dateien selbst ab, nicht nur die Oberfläche |
| Stufen | `StageProfiles`, `StageBuilder`, `OriginalCheck` | Stage 1 und 2 für den M47TU: Verhältnis Stufe/Serie aus den Prüfstands-Kennlinien, übertragen auf die Kennfelder des Originals; Lade- und Raildruck steigen erst ab der oberen Lasthälfte. Verlangt sicher erkannte Kennfelder und ein Original auf Serienniveau. Eine Selbstkontrolle verwirft jede Änderung außerhalb der angehobenen Kennfelder |
| Sperre | `FlashLock` | Urteil über den Export: Grenze überschritten, Fehlerbefund oder getuntes Original sperrt; beim M47TU auch „nicht prüfbar“. Vermutete Adressen, unbekannte Änderungen und Werte nahe der Grenze sind zu bestätigen |
| Abgastemperatur | `FullLoad`, `ThermalModel` | Überträgt die Änderungen an Begrenzern, Fahrerwunsch, Lade- und Raildruck auf das Motormodell und lässt den virtuellen Prüfstand laufen. Rechnet mit weit geöffneter Rauchbegrenzung (Lambda 1,0), also eher zu heiß als zu kühl |
| Motorschutz | `MotorGuard` | Höchstwert des Originals plus Reserve: Ladedruck relativ +20 % (Diesel) / +30 % (Benziner) und 0,05 bar, Raildruck +5 %, Begrenzer +22 % (bis +33 % zu bestätigen). Beim M47TU gelten zusätzlich die festen Grenzen des Schadensmodells (1,75 bar, 1700 bar, 850 °C). Verschobene Achsen sind „nicht prüfbar“. Begrenzer auf Maximalwert gilt als aufgehoben. Ohne passende Definition „nicht prüfbar“, nie „in Ordnung“ |
| Prüfsummen | `ChecksumDetector`, `ChecksumCorrector` | Ein Verfahren gilt nur, wenn es am Original nachrechenbar ist (siehe unten) |

**Bosch-Blocksummen.** EDC16-Blöcke tragen am Anfang Start, Ende und die Kennung `FADECAFE CAFEAFFE`. Die Summe aller
32-Bit-Wörter plus `FADECAFE` ergibt `CAFEAFFE`; das letzte Wort gleicht aus. Jeder Block hat eine zweite, kleinere Summe.
An allen sechs echten Dateien ließ sich das nachrechnen. Passt eine Blocksumme schon im Original nicht, wurde die Datei
bearbeitet oder ist unvollständig ausgelesen.

**Prüfsummen ohne Vermutung.** Der Detektor sucht an jeder durch vier teilbaren Adresse Tabelleneinträge aus Start, Ende, Wert und
optional Kehrwert sowie CRC-32-Werte am Ende von Speicherblöcken und rechnet sie über laufende Summen nach (8, 16
und 32 Bit in beiden Byte-Reihenfolgen, drei CRC-32-Varianten). Einzelne Summen ohne Kehrwert zählen erst ab 64 KiB
oder mit einem zweiten gleichartigen Eintrag. Kontrolle gegen Scheintreffer: 881 Abbilder aus fremden Binärdateien
(938 MiB) ergaben keinen. Geänderte Bereiche außerhalb der nachgewiesenen Prüfsummen werden als Warnung genannt,
weil es dort weitere geben kann.

**Was bewusst fehlt: Auslesen und Schreiben am Steuergerät.** Weder Programmiersitzung noch Anmeldung (Seed/Key) noch
Flash-Dienste sind enthalten, `RequestPolicy` weist sie weiter ab. Offen ist je Steuergerät:

1. bestätigte Hardware- und Softwarenummer sowie Speicherlayout,
2. der Zugang zum Programmiermodus und das zugehörige Ladeprogramm,
3. ein Ablauf, der an einem Steuergerät auf dem Tisch erprobt ist, mit Wiederaufsetzen nach Abbruch,
   Batteriespannung ≥ 13,0 V und Backup als Vorbedingung.

EDC17, MEVD17 und neuere (`EcuFamilies.IsSigned`) prüfen zusätzlich eine Signatur des Herstellers. TrackCore umgeht sie
nicht und weist im Befund darauf hin. Bis die Punkte geklärt sind, liest und schreibt ein dafür gebautes Werkzeug;
die Werkstatt liefert die geprüfte Datei in `ReadyToFlash`. Sie ist bisher nur mit nachgebauten Dateien getestet.

Die Pipeline ist bewusst **generisch**: Sie prüft Integrität und Prüfsummen, egal welche Kennfelder verändert wurden.
Der Inhalt der Kennfelder liegt in deiner Verantwortung.

## 7. Fahrzeuge und Profile

### Katalog

`VehicleGenerations` (Marke, Baureihe, Bauzeit, Leitungen, Lichtmodul, Zugangssystem) und `VehicleCatalog`
(Modelle mit Motor, Bauzeit, Leistung) enthalten die Daten, `VehicleSelection` bildet daraus die Stufen
Marke → Baujahr → Baureihe → Modell. Eine Baureihe erscheint in einem Jahr nur, wenn es darin mindestens einen Motor
gab; ein Test prüft das für jedes Jahr jeder Baureihe. Beim Wechsel einer Stufe bleibt das ähnlichste Fahrzeug
gewählt (`Closest`). `VehicleSpec.WithYear` liefert dasselbe Modell mit anderem Baujahr.

Neun **Referenzfahrzeuge** (`VehicleSpec.IsReference`) haben von Hand abgestimmte Kennlinien. Die Daten der übrigen
Modelle stehen in zwei Textdateien; ihr Motormodell entsteht aus Hubraum, Leistung und Drehmoment (`DerivedVehicles`,
`EnginePhysics`) und wird im Test für jedes Fahrzeug gegen die Katalogleistung geprüft. Ihre Test-Maps sind ebenfalls
errechnet. Leistungsdaten und Bauzeiten stammen aus allgemeinem Wissen. Es fehlen V8 und V10, weil das Motormodell
höchstens sechs Zylinder kennt.

**Rechte:** `VehicleSpec.TuningUnlocked` ist die einzige Stelle, die Tuning freigibt: Referenzfahrzeuge und alle BMW
der E- und F-Baureihen (`VehicleGeneration.IsBmwEOrF`). Ohne Freigabe legt die App weder Prüfstand noch
Performance-Timer, Kennfeld-Werkstatt oder Stage-Check an und zeigt den Hinweis `VehicleSpec.TuningLockedNote`; auch die
Kommandozeile lehnt `pruefstand` ab, und das Hardware-Setup bleibt Serie. Am Zugriff auf das echte Fahrzeug ändert
die Freigabe nichts.

### Profile (`src/TrackCore.Core/Profiles/`)

`e46_m47tu.json` (E46 320cd), `e46_m57tu.json` (E46 330d), `e91_n47.json` (E91 318d),
`e90_n54.json` (E90/E92 335i), `f06_n57.json` (F06 640d), `golf4_arl.json`, `golf5_bkd.json` und
`golf6_cczb.json`. Alle anderen Fahrzeuge leiten ihr Simulator-Profil aus dem ähnlichsten dieser Profile ab
(`DerivedProfile`); am echten Fahrzeug gelten die Profile aus `LiveProfiles`. Simulator, Prüfstand, Kombi und
Service-Seite richten sich danach. Die Wahl in der Kopfzeile wird in `Einstellungen\fahrzeug.json`
gespeichert; ein Wechsel startet den Simulator mit dem neuen Fahrzeug neu. Die VW-Profile rechnen
Messwertblöcke mit den bekannten VAG-Formeln um (`VagFormula`). Im Simulator sprechen auch D-CAN- und
UDS-Fahrzeuge intern über die nachgebildete K-Line.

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
| DDE spricht KWP2000 (10400 Baud, Fast-Init) oder KWP2000* (9600 Baud) | Diagnosebeschreibungen nennen KWP2000*, Baudrate und Verhalten **unbestätigt**; die Erkennung probiert beides |
| Messwerte der DDE 5.0 über `2C 10`: Kennungen, Faktoren, Offsets | aus den BMW-Diagnosebeschreibungen `D50M47A`, `D50M47B1`, `D50M47A0` ([emdzej/ediabasx-docs-sgbd](https://github.com/emdzej/ediabasx-docs-sgbd)); verwendet werden nur Kennungen, die in allen dreien gleich sind. **Am Fahrzeug unbestätigt** |
| Batteriespannung und Zylinderwerte der DDE (`21 05`) | Kennung je nach DDE-Variante verschieden, deshalb nur im Simulator |
| Kombi-Status `0B` | Annahme, **unbestätigt** |
| ENET-Rahmen, BMW-Rahmen auf D-CAN, ISO-TP | mit frei zugänglichen Beschreibungen abgeglichen, gegen nachgebildete Steuergeräte getestet |
| VAG: TP2.0-Adressen, CAN-IDs, Moduladressen | aus dem Gedächtnis, **unbestätigt** |
| Fehlerspeicher DDE über KWP `18 02 FF 00` / `14 FF 00` / `17`, DS2 `04` / `05` | Annahme, **unbestätigt** |
| Fehlercode-Zuordnung und Reparaturhinweise (`Faults/dtc_m47tu.json`) | typisches M47TU-Werkstattwissen, je Code als „Zuordnung unbestätigt“ markiert |
| Stellglied-Kennungen der DDE 5 bis 7, Rücksetzen der Mengenmittelwert-Adaption (DDE 6) | aus den BMW-Diagnosebeschreibungen, **am Fahrzeug unbestätigt** |
| Adressen DSC, Airbag, Getriebe | Literatur und BMW-Diagnosebeschreibungen, **unbestätigt** |
| Codier-Layout (Byte/Bit) und DS2 `08`/`09` | **Modell des Simulators**, am echten Fahrzeug gesperrt |
| Messwertblock `21 F0` (Öl, Abgastemperatur, Moment, Leistung, Rauch, λ, Gang, Last) | gibt es **nur im Simulator** (`simulatorOnly`), wird am Kabel nie angefragt |
| Simulator-Werte, Kennlinien, Schadensgrenzen | plausibles Modell, **keine** Messwerte eines echten Motors |

## 8. Simulator (digitaler Zwilling)

`SimulatedVehicle.Create(profile)` liefert einen `VirtualKLineBus`, der sich wie ein
Kabel am Auto verhält:

- **Byte-genau:** Telegramme werden geparst, beantwortet, mit Echo zurückgespielt.
  Falsche Baudrate/Parität ⇒ keine Antwort (wie in echt).
- **DDE 5.0 (KWP2000):** braucht Fast-Init vor `81`, schläft nach P3max ein,
  Programmiersitzung wird abgelehnt (NRC 0x22). Fehlerspeicher `18`/`14`/`17`.
- **GM5, LSZ, Kombi (DS2):** Ident, Status, Fehlerspeicher `04`/`05`, Codierbereich `08`/`09`.
- **Fehler-Einspeisung:** Antworten verwerfen (%), Prüfsumme verfälschen (%), zusätzliche
  Latenz, „Antwort folgt“ (NRC 0x78), Kabel abgezogen, Echo an/aus.

### Motormodell M47TU (`EngineModel`)

Kennlinien aus einer `TuneMap` (Drehmomentbegrenzer, Ladedruck-Soll, Raildruck-Soll,
Rauchbegrenzer λmin, Überladeschutz, Abregeldrehzahl). Serie ≈ 150 PS / 330 Nm. Dazu
VNT-Lader mit Verzögerung, Common-Rail-Regelung, AGR, Abgastemperatur, Rauch,
Warmlauf und Bordspannung. Der Antriebsstrang kennt drei Lastarten: frei drehen
(ausgekuppelt), Straße (Gang 1–5, Masse, Roll-/Luftwiderstand, Kupplung schleift beim
Anfahren) und Prüfstand (4. Gang, Wirbelstrombremse „Fahrwiderstand“ oder „Drehzahl halten“).
Szenarien: Zündung an, Leerlauf, Gasstöße, Prüfstand-Volllastzug, Fahrpedal von Hand.

**14 typische Defekte** (VNT-Unterdruck, VNT klemmt, Ladeluftschlauch, HFM, AGR, Kraftstofffilter,
Druckregelventil, Injektor, Glühkerze, Glühsteuergerät, Drallklappen, Thermostat, Generator,
Abblendlicht) wirken auf das Modell. Eine **Eigendiagnose** mit Entprellzeiten legt daraus
Fehlercodes mit Status (tritt auf / vorhanden / gespeichert), Warnlampe, Häufigkeit und
Umweltbedingungen ab. Fehler, die den Notlauf auslösen, bleiben bis „Zündung aus“ vorhanden.

**Weitere Motoren:** Pumpe-Düse (ARL, BKD) hat keinen Raildruck, sondern Schaltzeiten je Zylinder. Die
Turbo-Benziner (N54, CCZB) rechnen mit λ, Zündwinkel und Klopfregelung; vier Defekte (Zündspule,
Klopfsensor, Steuerzeiten, Kurbelgehäuseentlüftung) gibt es nur dort. `Motion()` liefert Tempo und
Strecke für den Performance-Timer.

### Karosserie und Codierung (`BodyModel`)

Klemme 15, Zentralverriegelung (GM5), Licht und Blinker (LSZ) und Kombi lesen ihr Verhalten
**live aus dem simulierten Codierbereich**. Eine Codierung wirkt deshalb sofort:

| Parameter | Steuergerät | Wirkung im Simulator |
|---|---|---|
| Verriegeln beim Anfahren | GM5 | Schlösser zu ab 15 km/h, einmal je Fahrt |
| Entriegeln bei Zündung aus | GM5 | nach automatischem Verriegeln |
| Blinkerquittierung Ver-/Entriegeln | GM5 | 1× bzw. 2× alle Blinker |
| US-Tagfahrlicht | LSZ | Abblendlicht bei laufendem Motor und Lichtschalter 0 |
| Komfortblinker | LSZ | 3× Blinken beim Antippen |
| Kaltüberwachung | LSZ | Lampendefekt wird auch bei ausgeschaltetem Licht erkannt |
| Digitale Geschwindigkeit | Kombi | „xx km/h“ im Display |

### Prüfstand, Datenstände und Schadensmodell (`TrackCore.Tuning`)

- **Simulator-Datenstand (.bin, 64 KiB):** Kennung `E46-SIM-DDE` / `1037SIM001`, Beschreibung,
  Kennlinienbereich `0x1000–0x1FFF`, Programmcode `0x2000–0xEFFF`, zwei Checksummen wie bei
  einem echten Steuergerät: 16-Bit-Bereichssumme über die Kennlinien (`0xFFF4`) und CRC32 über
  alles (`0xFFF0`). `SimBin.Analyze` prüft Format, Kennung, Achse, Checksummen und
  Plausibilität, `CorrectChecksums` rechnet beide neu, `Diff` vergleicht mit Serie
  (benannte Bereiche).
- **Echte EDC16-Abbilder** (512 KiB / 1 MiB / 2 MiB) lehnt der Prüfstand ab und verweist auf die
  Kennfeld-Werkstatt: Ihr Layout ist dem Motormodell nicht bekannt.
- **Volllastmessung (`DynoRunner`):** Stufen 1500–5000 1/min (250er-Schritte, höchstens bis zur
  Abregeldrehzahl des Datenstands) im 4. Gang. Die Bremse hält jede Stufe 3 s, gemessen wird der
  Mittelwert der letzten 0,5 s. Läuft unabhängig von der Uhr in Sekundenbruchteilen; die App
  zeigt die Stufen danach nacheinander (Kurve wächst, Auto dreht in 3D auf der Rolle).
- **Schadensmodell (`DamageMonitor`):** Eine Grenze zählt, wenn sie länger als 0,3 s
  überschritten ist.

| Grenze | Bauteil | Art |
|---|---|---|
| Ladedruck relativ > 1,75 bar | Turbolader | Schaden |
| Raildruck > 1700 bar | Injektoren / Hochdruckpumpe | Schaden |
| Abgastemperatur > 850 °C | Kolben | Schaden |
| Drehmoment > 420 Nm | Kupplung / ZMS | Warnung |
| Rauchtrübung > 2,5 1/m | Rauchbegrenzer | Warnung |

  Ein Schaden – in der Messung oder im Live-Betrieb mit dem Fahrpedal – sperrt die Datei
  in der Freigabeliste (Abschnitt 6).

**Die vier Test-Maps (`TestMaps`, auch als .bin in `Dokumente\TrackCore\Maps`):**

| Test-Map | Ergebnis im Modell | Urteil |
|---|---|---|
| Original-Serie | 150 PS / 331 Nm | bestanden (Referenz) |
| Claude Stage 1 | ca. 186 PS / 398 Nm, Abgas deutlich < 850 °C | bestanden, motorsicher |
| Tuner-Map Aggressiv / Stage 2 | ca. 208 PS / 432 Nm, Lader/Rail/Abgas knapp unter der Grenze | bestanden mit Warnung (Drehmoment > 420 Nm) |
| Überzüchtetes Test-File | über 240 PS / 515 Nm, 2,1 bar, 1850 bar, λ 1,0 | Schaden an Lader, Einspritzanlage, Kolben → gesperrt |

Die Abgastemperatur im Modell wurde dafür nachkalibriert (Abhängigkeit von λ und Spritmenge),
damit eine sauber abgestimmte Stage 2 an der Grenze bleibt und erst das überzogene File
Schäden auslöst. Alle Werte sind Modellwerte, keine Messungen.

### Performance-Timer (`PerformanceRunner`)

Fährt aus dem Stand auf der virtuellen Straße durch alle Gänge und misst 0–50, 0–100, 80–120, 100–200 km/h
und 402 m. Die Zeiten werden zwischen zwei Rechenschritten interpoliert. Der gleiche Lauf wird immer
auch mit dem Serienstand gerechnet, damit der Vergleich dieselben Bedingungen hat. Beispiel
E46 320cd, Stage 1 gegen Serie: 0–100 in 8,8 s statt 9,6 s, 100–200 in 24,0 s statt 34,0 s.

### Hardware-Setup (`RaceHardware`, nur Simulator)

Für reine Rennstrecken- und Testfahrzeuge ohne Straßenzulassung. `EngineModel.Hardware` nimmt nur an, was es am
Fahrzeug gibt; gesperrte Fahrzeuge bleiben immer im Serienzustand.

| Umbau | Wirkung im Motormodell |
|---|---|
| Downpipe mit Sportkat | Gegendruck nach der Turbine sinkt (Serie bei Nennleistung rund 190 hPa plus Differenzdruck des Partikelfilters, danach rund 70 hPa). Daraus folgen weniger Ausschiebearbeit, besserer Wirkungsgrad, früheres Ansprechen des Laders und niedrigere Abgastemperatur |
| AGR verschlossen | keine Abgasrückführung bei Teillast, mehr Frischluft; bei Volllast kein Unterschied |
| Drallklappen entfernt | oben mehr Füllung, unter 2000 1/min etwas weniger Drehmoment |
| Vmax aufgehoben | die Abregelung bei 250 km/h (335i, 640d) entfällt |

Serie bedeutet Differenz null, die kalibrierten Serienwerte ändern sich nicht. `TopSpeed` rechnet die
Höchstgeschwindigkeit aus Volllastkurve, Übersetzung und Fahrwiderstand. Grenzen des Setups:

- kein Einfluss auf .bin-Dateien oder Kennfelder, keine unterdrückten Fehlercodes,
- kein Weg zum echten Fahrzeug: Nur `EngineModel` liest die Einstellung,
- Messungen mit Umbauten stehen nicht in der Freigabeliste, weder als bestanden noch als gesperrt,
- nach jedem Fahrzeugwechsel und Programmstart gilt wieder Serie.

### Injektor-Abgleich (`InjectorBalance`)

Liest je Zylinder Mengenkorrektur, Laufruhe und bei Pumpe-Düse die Schaltzeit und bewertet sie gegen
Grenzen je Fahrzeug: in Ordnung, beobachten oder verschlissen. Weicht nur die Laufruhe ab, die Menge
aber nicht, verweist die Seite auf Glühkerze oder Zündspule und Kompression. Die Grenzen sind
Richtwerte und nicht am Fahrzeug bestätigt.

## 9. Desktop-App

Karten und Bereiche sind `Expander`: Ein Klick auf die Überschrift klappt sie zu, `CollapseAllButton` oben rechts alle
auf einmal. Springt eine Seite zu einem Eintrag (`Cards.Reveal`), klappt er samt Bereich auf. Zugeklappt bleiben Karten
bis zum Beenden oder Fahrzeugwechsel. Warnungen, Hinweise und Messwert-Kacheln bleiben immer sichtbar.

Meldungen und Rückfragen gehören in eine `MessageArea` am unteren Rand der Seite oder Spalte, nie über den
Inhalt: So bleibt beim Ein- und Ausblenden jeder Knopf an seiner Stelle. `MessageTests` prüft das auf allen Seiten.

- **Verbindung:** Simulator oder echtes Fahrzeug (Adapter automatisch, K+DCAN, CAN-Adapter, ENET),
  automatische Erkennung mit Ergebniskarte (Fahrgestellnummer, Protokoll, Steuergeräte, Begründung),
  Kabel-Assistent (Abschnitt 4), Schalter „Nur-Lesen-Schutz“, Raw-Trace der laufenden oder letzten
  Verbindung mit einem Klick nach `Traces\` speichern, Szenario und Fehler-Einspeisung,
  Steuergeräte-Suche mit Ident-Feldern und Rohdaten.
- **Diagnose & Fehlerspeicher** (`VehicleScanViewModel`): Der Komplett-Fahrzeugscan (`VehicleScanService`) füllt die
  Kacheln mit Ampel, darunter steht je gefundenem Fehler eine Karte: Status, Warnlampe, Häufigkeit,
  Umweltbedingungen, Bedeutung, typische Ursachen (häufig/möglich/selten) und die geführte Fehlersuche
  (`GuidedDiagnosis` baut den Prüfplan aus der Wissensbasis und `WorkshopCatalog`) mit Sollzustand, Live-Werten,
  Bewertung und Notiz je Schritt. Einträge überstehen einen neuen Scan samt Bewertung. Löschen nach Rückfrage, vorher ein Bericht (`Berichte\`),
  danach ein Kontroll-Scan. Ein Steuergerät, das dabei nicht antwortet, gilt nicht als fehlerfrei. Ein begonnenes Löschen
  läuft auch nach „Abbrechen“ zu Ende, damit Meldung und Auftrag immer nennen, was gelöscht ist. **Fehler einbauen (Simulator)** schreibt einen Fehler sofort ins Steuergerät (LMM P0101, Ladedruck
  P0299, Glühkerze P0672, AGR P0402, Raildruck P0087, Abblendlicht LSZ 21, zufälliger Fehler) oder baut Defekte ein und aus.
- **Live-Daten:** Messwert-Auswahl, Kacheln mit Min/Max, Diagramme je Größe (Ist
  durchgezogen, Soll gestrichelt), Zeitfenster 15–120 s, CSV-Aufzeichnung (Semikolon,
  Dezimalkomma).
- **Tacho & Fahrpedal:** frei belegbare Rundinstrumente (Messwert, Sollwert-Marke,
  Bereich, Warn- und Grenzbereich, Unterspannungswarnung). Das Layout wird je
  Fahrzeug gespeichert (E46 320cd in `Einstellungen\tacho.json`, sonst `tacho_<fahrzeug>.json`). Fahrpedal 0–100 %, Last, Gang,
  Prüfstandsbremse, Motor starten/abstellen, Notlauf-Anzeige. Der Menüpunkt steht nur da, solange der
  Simulator läuft (`MainWindowViewModel.UpdateDashboardEntry`).
- **Codierung & Fahrzeug:** nur Fahrzeug und Codierungen. Die Vorschau ist über einen
  Splitter und −/+ in der Höhe verstellbar und schaltet per Klick zwischen 3D-Fahrzeug und
  Kombiinstrument um (beide teilen sich den Platz). Interaktive **3D-Ansicht** (`CarViewport`) des virtuellen Coupés:
  linke Maustaste drehen, rechte/mittlere oder Shift verschieben, Mausrad zoomen, Doppelklick
  zurück; Szene „Studio“ oder „Straße“ (Dämmerung, Straße läuft unter dem Auto durch, Räder
  drehen mit der Geschwindigkeit). Standlichtringe, Abblendlicht (mit Lichtkegel auf der
  Straße), Blinker, Rück- und Bremslicht leuchten nach dem `BodyModel`. Import eigener Modelle
  (.glb/.gltf/.obj, siehe unten). **Kombi** je Fahrzeug (Skalen und Farben von E46, E9x, F0x und VW), beim E46 (`ClusterPreview`): orange Beleuchtung, links klein Tank,
  Tacho 0–240 km/h mit Kilometerzähler, Drehzahlmesser 0–6000 mit variablem Vorwarnfeld
  (kalt ab 3000, warm ab 4500) und Rot ab 4750, unten im Drehzahlmesser die Verbrauchsanzeige
  0–30 l/100 km (im Stand am Anschlag), rechts klein Kühlmittel, Blinkerpfeile,
  Kontrollleuchten mit Text, Außentemperatur. Fahren & Bedienen: Zündung, Motor an/aus
  (jederzeit; das Auto rollt dann aus), Anfahren 30 km/h, schneller 80 km/h, Anhalten, ZV,
  Blinker, Lichtschalter. Das Auto steht, bis es losfahren soll. Die Seite startet den
  Simulator selbst, alle Knöpfe sind sofort bedienbar. **Codierliste** je Baureihe, beim E46 49 Funktionen in
  GM5, LSZ, Kombi, IHKA und PDC, nach Themen gruppiert und durchsuchbar, je Funktion Ist-Stand,
  „geändert“-Markierung und Testanleitung. Beim LSZ acht Schalter für die Kalt- und Warmüberwachung der Heckleuchten
  (`CodingCatalog.LampMonitoring`), `NcsTrace` überträgt sie in eine `FSW_PSW.TRC` von NCS Expert. **Lichtspiel-Editor**: Schritt-Sequenzer (Kanäle
  Abblendlicht, Fernlicht, Standlichtringe, Blinker links/rechts, Nebel, Rückleuchten), Takt,
  Wiederholen, Vorlagen, Speichern/Laden (`Lichtspiele\*.json`), live am 3D-Modell.
- **Werkstatt:** Stellglieder und Adaptionen (`ActuatorService`), Log-Viewer (`RecordingFile`). Zusammen mit der
  Diagnose-Seite arbeiten sie an einem Auftrag (`WorkshopJob`). Er sammelt Fehler, Prüfungen und Bewertungen
  für den Diagnosebericht (`WorkshopReport`: eine HTML-Datei ohne Verweise nach außen, `PdfPrinter` druckt sie mit dem
  vorhandenen Edge oder Chrome). Simulator und Fahrzeug teilen sich nie einen Auftrag.
- **Service & Check:** Gebrauchtwagen-Check (km- und FIN-Abgleich, siehe Abschnitt 6) mit
  Testfällen im Simulator (zurückgedrehter Tacho, getauschtes Steuergerät), Injektor-Abgleich mit
  Balken je Zylinder und Verschleißwarnung, Service-Intervalle
  (SIA beim E46, CBS bei E91/F06) zurücksetzen, Batterie registrieren (Kapazität, Bauart
  Blei-Säure/AGM, IBS), DPF mit Rußmasse, Aschebeladung, Differenzdruck und
  Zwangsregeneration mit Vorbedingungen.
- **Prüfstand:** Test-Maps (vier, bei Saugmotoren zwei) als Kacheln mit Urteil (motorsicher / an der Grenze /
  Motorschaden), eigene .bin laden/speichern oder Regler (Menge, Menge oben, Ladedruck, Rail,
  λmin, Überladeschutz). Prüfergebnis, Checksummen-Korrektur, Hex-Vergleich mit Serie.
  **Großes Leistungsdiagramm:** PS und Nm über der Drehzahl in zwei übereinanderliegenden
  Feldern mit gemeinsamer Drehzahlachse (je Feld eine y-Achse), Datenstand blau, Serie grau
  gestrichelt (schon vor der ersten Messung sichtbar), Spitzenwerte beschriftet, Warngrenze
  je Fahrzeug (Kupplung/ZMS), gemeinsames Fadenkreuz mit Ablesewerten. Die Kurve entsteht während der Messung;
  daneben läuft das Auto in 3D in der Prüfstandshalle (oder auf der Straße). Darunter
  weitere Messgrößen (Ladedruck, Rail, Abgas, Rauch) mit Grenzen. Alarm mit Bauteil und
  Begründung, Status der Freigabeliste, Live-Betrieb mit Fahrpedal und Bremsdrehzahl.
- **Hardware-Setup:** gemeinsame Karte in Prüfstand und Performance-Timer, gekennzeichnet mit „nur Simulator“.
- **Performance-Timer:** Lauf aus dem Stand mit großer Tempoanzeige, Kurve „Tempo über Zeit“
  (Datenstand blau, Serie grau gestrichelt), Streckenbild und fünf Ergebniskarten mit Differenz zur
  Serie.
- **Kennfeld-Werkstatt** (`EcuFileViewModel`, `HexDiffView`): Original laden, Stufe anwenden oder eigene Datei laden, Definition, Befunde,
  Motorschutz, Prüfsummen, geänderte Bereiche und Hex-Vergleich nebeneinander. Das Original bekommt eine
  schreibgeschützte Kopie in `Backups` und wird als Speicherziel abgelehnt. Schritt 4 exportiert Flash-Datei und
  Prüfbericht nach `ReadyToFlash`. Beim Fahrzeugwechsel bleiben die Dateien geladen und werden neu bewertet.
- **Live Stage-Check** (`StageCheckViewModel`, Logik in `StageCheck`): Kacheln Soll/Ist, zwei Diagramme, Vorkommnisse,
  Urteil. Bewertet wird nur unter Volllast bei warmem Motor; fehlende Messwerte zählen nie als „in Ordnung“. Lücken in der
  Messung setzen laufende Beobachtungen zurück. Der Fehlerspeicher der DDE wird vor und nach der Fahrt gelesen,
  dazwischen nur die Codes (eine Anfrage): 4 s nach einer Beschleunigung oder alle 15 s, nie unter Volllast. Neue Einträge
  lösen sofort Alarm aus. Ein Seitenwechsel beendet die Aufzeichnung nicht, Trennen wertet das bis dahin Gemessene aus. Im Simulator
  fährt die Seite zwei Beschleunigungen selbst. Ein Test fährt alle Turbo-Fahrzeuge mit allen Test-Maps und verlangt,
  dass keine gesunde Fahrt eine Abweichung meldet.
- **Telegramme:** jeder gesendete/empfangene Rahmen mit Zeitstempel, Filter, Pause,
  Export.
- **Kopfzeile:** Fahrzeugauswahl (Marke, Baujahr, Baureihe, Modell/Motor), Modus-Anzeige (Simulation orange / echtes
  Fahrzeug rot / nicht verbunden), „Nur-Lesen-Schutz an/aus“ und der Update-Knopf (Abschnitt 13).
- **Design:** dunkle Motorsport-Oberfläche mit Karten, Akzent Orange (#FF8A2B) und Cyan
  (#2BC4E8), Schrift Barlow / Barlow Semi Condensed (OFL, eingebettet), Navigation in Gruppen
  (Diagnose, Fahrzeug, Tuning, Protokoll), Beschriftungen in Satzschreibung.
- **Ablage** getrennt vom Programm unter `Dokumente\TrackCore\` (`AppFolders`):
  `Aufzeichnungen`, `Traces` (bis 0.3.0 `Mitschnitte`, wird umbenannt), `Berichte`, `Codierung-Backups`, `Pruefstand`,
  `Einstellungen` (`tacho*.json`, `3d-modell.json`, `fahrzeug.json`, `fahrgestellnummern.json`), `Lichtspiele`, `Maps`, `Backups` (bis 0.7 `Original-Dateien`, wird umbenannt), `ReadyToFlash`, `3D-Modelle`, `Logs`
  (`trackcore.log`, `stagecheck_*.csv`/`.txt`). Der erste Start übernimmt den früheren Ordner `Dokumente\Fluxbolt` (ohne ihn
  `Dokumente\E46Toolkit`) und den Ausweichordner `%LOCALAPPDATA%\Fluxbolt\Daten` (`AppFolders.Migrate`): umbenennen, oder
  fehlende Dateien kopieren, wenn es den neuen Ordner schon gibt oder eine Datei offen ist. Nichts wird überschrieben oder
  gelöscht. `Einstellungen\uebernommen.txt` merkt sich das, damit später gelöschte Dateien nicht zurückkommen.
  Setup, Update und Deinstallation fassen die Ablage nicht an.

### Start-Intro

`IntroWindow` läuft vor dem Hauptfenster: Blitz-Einschlag nach 0,4 s, Logo, Name, nach 2,1 s der Übergang.
`IntroScene` zeichnet im Render-Thread, währenddessen baut der UI-Thread das Hauptfenster auf und öffnet es hinter dem
stehenden Logo; braucht er länger, bleibt das Logo so lange da. Der Ton (`Assets/start.wav`, erzeugt von `tools/make_sound.py`) startet mit dem ersten Bild und hat den
Einschlag an derselben Stelle. `StartSound` spielt ihn über `PlaySoundW` aus dem Speicher; stumm schaltet ihn
`Einstellungen\start-sound-aus.txt`. Ein Fehler im Intro landet im Protokoll und hält den Start nicht auf.

### Start und Schutznetz

`Program.Main` installiert zuerst `CrashGuard`, erst danach wird Avalonia geladen. Der Start darf an keinem
Zustand des Rechners scheitern:

| Lage | Verhalten |
|---|---|
| „Dokumente“ nicht beschreibbar | `AppFolders` macht eine Schreibprobe und weicht nach `%LOCALAPPDATA%\TrackCore\Daten` aus, zuletzt nach `%TEMP%`; Hinweis im Fenster |
| Einstellung beschädigt | Standardwert; eine beschädigte Freigabeliste wird als `freigaben.defekt.json` aufgehoben. Ist sie nur gerade nicht lesbar, wird sie nicht überschrieben (Sperren bleiben) |
| Unerwarteter Fehler beim Aufbau der Seiten | Abgesicherter Start mit Standardwerten in `%LOCALAPPDATA%\TrackCore\Abgesichert` |
| Prozess stirbt vor dem Fenster (Grafiktreiber) | `StartMarker` erkennt es beim nächsten Start und schaltet bis zur nächsten Version auf Software-Darstellung |
| Fehler beim Fahrzeugwechsel | Rückkehr zum bisherigen Fahrzeug |
| Fehler bei der Bedienung | Protokoll und Hinweis, die App läuft weiter (höchstens 25-mal je Sitzung) |
| Alles andere | `crash.log` und Windows-Meldung, Rückgabewert 1 |

Nicht abfangbar sind Fehler, bevor .NET läuft, etwa ein fehlender TEMP-Ordner: Dorthin entpackt die EXE ihre
Bibliotheken. Solche Fehler stehen nur in der Windows-Ereignisanzeige.

### 3D-Ansicht

Eigener Software-Renderer (`Rendering/`), damit die App ohne GPU-Abhängigkeit überall gleich
aussieht: Z-Puffer, Gouraud-Beleuchtung mit eigenem Licht-Set je Szene, Umgebungsspiegelung mit
Fresnel auf Lack und Glas, Leuchten als additive Glühpunkte mit Tiefentest, Lichtkegel und
Schatten auf dem Boden, Nebel auf der Straße, Spiegelbild des Fahrzeugs im glänzenden Studio-
und Hallenboden.

**Bildtakt.** Der Renderer rechnet parallel (Eckpunkte in Stücken, Rasterung in Bildstreifen;
ein Kern bleibt für UI und Compositor frei). `CarViewport` rendert nie synchron auf dem
UI-Thread: Ein Bild ist in Arbeit, das fertige wird im Bildschirmtakt angezeigt
(Doppelpuffer). Die Auflösung passt sich an, damit rund 60 Bilder/s erreicht werden; in Ruhe
folgt ein scharfes Standbild, das bei der nächsten Bewegung sofort abbricht. Rundinstrumente und
Kombi zeichnen ihr Zifferblatt einmal als Ebene, nur die Zeiger laufen je Bild (weich
nachgeführt). Richtwerte auf 4 Kernen bei 900×400: Studio 12 ms, Straße 13 ms, Prüfstand 13 ms.

**Spiegelbild.** Böden mit `Reflectivity > 0` spiegeln das Fahrzeug: Nach dem Fahrzeug wird
eine an y = 0 gespiegelte Kopie gezeichnet, die die schon berechneten Farben übernimmt (keine
zweite Schattierung) und nur Vorderseiten zeigt; was das Fahrzeug verdeckt, fällt beim
Tiefentest weg. Der Boden mischt sich danach über die markierten Pixel.

**Szenen.** *Studio*: Drehteller, glänzender Boden. *Straße* bei Dämmerung: Fahrbahn mit
Bankett, Leitlinie, Leitpfosten, Schutzplanke, Nadel- und Laubbäume, Waldrand und Hügel; alles,
was vorbeizieht, wiederholt sich lückenlos, die Wiese ändert sich nur quer zur Fahrtrichtung.
*Prüfstand*: Werkstatthalle mit Stahlstützen, Trapezblech, Fensterband, Rolltor und
LED-Leuchten; Grube mit Doppel-Scheitelrollen (gerändelt, drehen mit), Riffelblech-Abdeckung
und Sicherheitsmarkierung; Kühlluftgebläse auf fahrbarem Gestell vor der Front; Spanngurte mit
Ratschen zu Bodenankern, Radkeile; Werkzeugwagen, Reifenstapel, Messplatz mit Leistungskurve.

- **Eingebautes Modell** (`E46CoupeModel`): prozedurales Coupé in E46-Proportionen
  (4,51 m × 1,76 m × 1,40 m, Radstand 2,73 m, rund 42 000 Dreiecke): Karosserie aus
  Querschnitten mit Radlauf-Verbreiterungen, Schulterlinie und Einzug, flache Motorhaube,
  kurzes hohes Heck; Glashaus mit Hofmeister-Knick und B-Säule; Doppelscheinwerfer unter
  Klarglas mit Reflektoren und Standlichtringen, Blinker außen; Niere mit Chromrahmen und
  Stäben; Frontschürze mit Nebelscheinwerfern und Lufteinlass; zweiteilige L-Rückleuchten
  (Brems-, Blink-, Schluss- und Rückfahrlicht); Kennzeichen, Logo, Außenspiegel, Türgriffe,
  Fugen, seitlicher Blinker, Diffusor, Endrohr; 5-Doppelspeichen-Felgen mit Bremsscheibe und
  Sattel. Koordinaten: Meter, Y oben, +Z vorn, +X linke Seite.
- **Import** (`ModelImporter`, `CarModelLibrary`): .glb/.gltf (Knoten-Transformationen,
  Materialfarben, Texturen, eingebettete und externe Puffer; Draco/Meshopt werden mit Hinweis
  abgelehnt) und .obj (Gruppen, .mtl-Farben und -Texturen, negative Indizes). Das Modell wird
  automatisch aufgestellt (Z-oben erkannt), auf 4,49 m skaliert, auf den Boden gestellt und
  nach vorn gedreht (Scheinwerfer vorn). Leuchten und Räder werden an den Teilenamen erkannt
  (headlight/scheinwerfer, tail/rücklicht, brake, indicator/blinker, wheel/rad/felge …) und
  leuchten bzw. drehen dann wie beim eingebauten Modell. Höchstens 600 000 Dreiecke und
  200 MB. Die Datei wird nach `3D-Modelle` kopiert, die Wahl in `Einstellungen\3d-modell.json`
  gespeichert.

Technisch: MVVM. Alle Seiten holen Live-Werte über einen gemeinsamen `LiveDataHub`. Er fragt
die Vereinigung aller angemeldeten Messwerte in **einer** Schleife ab, damit sich die Seiten
nicht gegenseitig den Bus wegnehmen. Seiten melden sich beim Anzeigen an und beim Verlassen
ab. Ergebnisse gehen per Dispatcher auf den UI-Thread.

## 10. Kommandozeile

```
trackcore-cli ports                                   COM-Ports (FTDI markiert, Latenz)
trackcore-cli fahrzeuge                               Fahrzeuge mit Kabel-Schalterstellung
trackcore-cli profile                                 Profil mit verified-Status
trackcore-cli scan  [--port COM3]                     Steuergeräte suchen
trackcore-cli live  [--port COM3] --values rpm,boost_act --csv lauf.csv --duration 30
trackcore-cli probe --port COM3 --ecu DDE --detect --lids 00-FF --ident 80-9F --out probe.json
trackcore-cli fehler [--port COM3] [--defekt VntVacuumLeak]   Fehlerspeicher mit Reparaturhilfe
trackcore-cli pruefstand --preset serie|stage1|stage2|motorschaden [--export datei.bin]
trackcore-cli pruefstand --bin datei.bin              Datei prüfen und messen (Exit-Code 2 bei Schaden)
```

`--fahrzeug id` wählt das Fahrzeug (Standard `e46-320cd`), `--baujahr` das Baujahr. Am Kabel liest die CLI nur E46-Diesel über K-Line. Ohne `--port` arbeitet die CLI **immer** mit dem Simulator. `--trace datei.txt` schreibt den
Telegramm-Mitschnitt mit.

## 11. Erster Test am echten Auto

**In der App:** Seite „Verbindung“ → „Echtes Fahrzeug“ → die Schritte rechts abarbeiten →
„Verbinden“ → erkanntes Fahrzeug prüfen → „Steuergeräte suchen“ → „Raw-Trace speichern“. Der Nur-Lesen-Schutz bleibt an. Die Datei
aus `Dokumente\TrackCore\Traces` enthält alle gesendeten und empfangenen Bytes mit Zeitstempel (sie
kann die Fahrgestellnummer enthalten).

**Mit der Kommandozeile (gründlicher):**

1. FTDI-Latenz auf 1 ms stellen (siehe Abschnitt 4), Kabel-Schalter auf K-Line.
2. Ladegerät anschließen, Zündung an (Klemme 15), Motor aus.
3. `trackcore-cli ports` → COM-Port des Kabels notieren.
4. `trackcore-cli scan --port COM3 --trace scan.txt`
   - Keine Antwort? Echo-Einstellung (`--echo on/off`) und `--dtr`/`--rts` probieren.
5. `trackcore-cli probe --port COM3 --ecu DDE --detect --lids 00-FF --ident 80-9F --out dde.json --trace probe.txt`
6. Motor im Leerlauf: `trackcore-cli live --port COM3 --duration 30 --csv leerlauf.csv`
   - Plausibel? Drehzahl ~800 1/min, Kühlmittel wie im Kombi, Batteriespannung ~14 V.
7. `scan.txt`, `probe.txt`, `dde.json` und `leerlauf.csv` zurückgeben: Damit werden
   Adressen, Blöcke und Byte-Positionen im Profil korrigiert und auf `verified: true`
   gesetzt.

Bis dahin sind am Fahrzeug nur die Identifikation und das Probe-Werkzeug sinnvoll. Live-Werte
mit „unbestätigt“-Markierung können falsch umgerechnet sein.

## 12. Phasen

| Phase | Inhalt | Stand |
|---|---|---|
| 1 | Grundgerüst, DS2/KWP2000, Simulator, Live-Daten, CLI, App | **fertig**, am Fahrzeug lesend |
| 2 | Fehlerspeicher lesen/löschen mit Reparaturhilfe | **fertig im Simulator**, am Fahrzeug lesen + löschen mit Bestätigung (Telegramme unbestätigt) |
| 3 | Codierung GM5/LSZ/Kombi mit Backup und Rücklese-Vergleich, virtuelles Fahrzeug | **fertig im Simulator**, am Fahrzeug gesperrt bis Codier-Index und Bits bestätigt sind |
| 4 | Datenstände prüfen, Checksummen, Prüfstand mit Schadensmodell, Freigabeliste | **fertig im Simulator** |
| 4a | Kennfeld-Werkstatt: echte .bin-Dateien vergleichen, prüfen, Prüfsummen korrigieren, EDC16C1-Vorlage, Stage 1 und 2, Motorschutz-Sperre, Flash-Export | **fertig**, an nachgebauten Dateien und sechs echten EDC16C31-Dateien geprüft, noch nicht an einem EDC16C1 und nicht am Fahrzeug |
| 4b | Motorsteuergerät am Fahrzeug auslesen und beschreiben | offen, braucht je Steuergerät Bosch-Nummer, bestätigtes Layout und ein Testgerät (Abschnitt 6) |
| 5 | Service & Check (km-/FIN-Abgleich, Injektor-Abgleich, Service, Batterie, DPF), Lichtspiel, Performance-Timer, Hardware-Setup | **fertig im Simulator**; am E46 später km/FIN lesend, sobald die Telegramme bestätigt sind |
| 6 | Kabel-Assistent, Nur-Lesen-Schutz, Raw-Trace für den ersten Test am E46 | **fertig**, am echten Fahrzeug noch nicht erprobt |
| 7 | D-CAN, ENET, KWP1281, TP2.0, UDS, automatische Erkennung, Fahrzeugkatalog | **fertig zum Lesen**, gegen nachgebildete Steuergeräte getestet, am echten Fahrzeug noch nicht erprobt |
| 8 | Live Stage-Check: Testfahrt nach dem Flashen auswerten | **fertig**, gegen Simulator und nachgebildete DDE getestet, am echten Fahrzeug noch nicht erprobt |

## 13. Bauen und Testen

```
dotnet build TrackCore.slnx
dotnet test  TrackCore.slnx
dotnet run --project src/TrackCore.App
dotnet run --project src/TrackCore.Cli -- scan
```

UI-Screenshots erzeugen: Umgebungsvariable `TRACKCORE_SCREENSHOT_DIR` auf einen Ordner setzen und
`dotnet test tests/TrackCore.App.Tests` ausführen.

### Windows-Build und Release

`.github/workflows/windows-build.yml` baut und testet jeden Push auf Windows. Danach entstehen:

| Datei | Zweck |
|---|---|
| `TrackCore-Setup.exe` | Installer (Inno Setup, `tools/installer/TrackCore.iss`): je Benutzer nach `%LOCALAPPDATA%\TrackCore`, ohne Administratorrechte, zwei Klicks („Installieren“, „Fertigstellen“), je ein Symbol auf dem Desktop und im Startmenü. Ersetzt ältere Einrichtungen mit .bat-Dateien und unter dem Namen Fluxbolt, Daten bleiben |
| `TrackCore-win-x64.zip` | Paket für den Update-Knopf: `TrackCore.exe` (eine Datei, .NET enthalten) und `LIESMICH.txt` |

`tools/ci/Windowstest.ps1` prüft beide auf dem Windows-Rechner, bevor etwas veröffentlicht wird: installieren über
nachgestellte alte Einrichtungen, einmal still und einmal mit den beiden Klicks im Setup, Start in neun Ausgangslagen
(Fenster da, reagiert, hat ein Symbol, liegt auf dem Bildschirm, schließt mit Rückgabewert 0), Start-Intro (ein
Lichtblitz, danach das Hauptfenster), Setup bei laufendem Programm, Update-Knopf, Startfehler mit `crash.log`,
Deinstallation. Kein Konsolenfenster heißt: Setup und Programm sind im PE-Kopf Fensterprogramme, und die Aufzeichnung
aller Programmstarts enthält keine Konsole.

Auf `main` erscheint danach das Release `v<Version>`, je `<Version>` aus `Directory.Build.props` einmal, mit dem
Abschnitt aus `CHANGELOG.md`. Das Vorab-Release „aktuell“ enthält nur noch das ZIP: Dort holt das `UPDATE.bat` der
Versionen 0.7 bis 0.10 sein Paket, danach hat auch diese Kopie den Update-Knopf.

Weil der Repository-Name auf einen Punkt endet (den Windows im Ordnernamen entfernt), holt der Workflow den Code selbst
nach `C:\TrackCore`.

### Update-Knopf

`UpdateViewModel` (Kopfzeile) steuert `AppUpdater`:

1. Neuestes Release über die GitHub-API lesen (`UpdateSource` in `TrackCore.App.csproj`, ohne Anmeldung) und die
   Version vergleichen. TrackCore übermittelt dabei nur seinen Namen.
2. `TrackCore-win-x64.zip` nach `%LOCALAPPDATA%\TrackCore\Update` laden, SHA-256 mit der Angabe von GitHub vergleichen,
   `TrackCore.exe` auspacken.
3. Die neue EXE mit `--austauschen <Ziel> <Prozess>` starten und die alte beenden. Die neue EXE ist der unsichtbare
   Helfer: Sie wartet auf das Ende der alten, kopiert sich als `.neu` daneben, benennt um (`.alt` bleibt als Rückweg),
   trägt die Version unter „Installierte Apps“ ein und startet das Programm. Ein laufendes Einzeldatei-Programm kann
   sich nicht selbst ersetzen, weil es Bibliotheken erst bei Bedarf aus der EXE liest.
4. Der erste gelungene Start löscht `Update` und `.alt`.

Scheitert der Austausch (20 Versuche in zehn Sekunden, etwa wegen eines Virenscanners), startet die alte Version wieder
und meldet es. Am echten Fahrzeug startet kein Update, weil der Neustart die Verbindung abbräche. Die Prüfsumme schützt vor
beschädigten Downloads, nicht vor einem übernommenen GitHub-Konto: Dafür bräuchte es ein Signaturzertifikat.
