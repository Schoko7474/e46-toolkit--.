# Fluxbolt – Architektur

App-Name: **Fluxbolt** (markenneutral; Logo: Blitz in einem Rundinstrument, Dunkelblau/Cyan/Weiß).
Die Lösung heißt intern weiter `E46Toolkit.slnx`, die Projekte `E46.*` – das Fahrzeug ist ein
Profil, kein Produktname.

Stand: Phase 1 am Fahrzeug (lesen). Phasen 2–4 (Fehlerspeicher, Codierung, Prüfstand) laufen
als digitaler Zwilling im Simulator. Fahrzeug: BMW E46 320cd,
M47D20TÜ (M47TU, 150 PS), Motorsteuergerät DDE 5.0 (vermutlich Bosch EDC16C1, Bestätigung über
die Bosch-Nummer 0281… folgt).

> **Rahmen.** Private Nutzung an eigenen Motorsport-/Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Gelände, Prüfstand oder Rennstrecke. Fluxbolt enthält keine
> Wegfahrsperren-Funktionen (EWS) und keine Funktionen, die gezielt Abgas- oder
> Sicherheitssysteme abschalten. Die Datei-Pipeline für Phase 4 prüft die **technische
> Integrität** einer .bin-Datei (Kennung, Bereiche, Prüfsummen), nicht deren Kennfeldinhalt.

---

## 1. Überblick

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ E46.App (Avalonia, MVVM)                    E46.Cli (Kommandozeile „e46“)      │
│  Verbindung · Tacho · Live-Daten ·          ports · profile · scan · live ·    │
│  Fehlerspeicher · Codierung & Fahrzeug ·    probe · fehler · pruefstand        │
│  Prüfstand · Telegramme   (LiveDataHub)                                       │
└───────┬──────────────────────────────────────────┬──────────────────┬────────┘
        │                                          │                  │
┌───────▼──────────────────────────────────────────▼───────┐ ┌────────▼────────┐
│ E46.Diagnostics  EcuScanner · LiveDataService ·          │ │ E46.Tuning       │
│  FaultMemoryService · CodingService · CsvRecorder · Probe│ │ SimBin · Dyno ·  │
└───────┬──────────────────────────────────────────────────┘ │ DamageMonitor ·  │
        │                                                    │ ApprovalStore    │
┌───────▼──────────────────────────────────────────────────┐ └────────┬────────┘
│ E46.Protocols  DiagnosticBus (Sperre, Policy je Anfrage, │          │
│  Wiederholung, Keepalive) · DS2 · KWP2000 · KLineLink    │          │
└───────┬──────────────────────────────────────────────────┘          │
        │ IKLineTransport (Bytes, Baudrate/Parität, Fast-Init)        │
   ┌────┴─────────────────────────┐                                   │
┌──▼─────────────────────────┐ ┌──▼─────────────────────────────────────▼──────┐
│ E46.Transport              │ │ E46.Simulator  VirtualKLineBus ·               │
│ SerialKLineTransport (FTDI)│ │ DDE/GM5/LSZ/Kombi · EngineModel (Kennlinien,   │
│ PortDiscovery (Latenz)     │ │ Defekte, Eigendiagnose) · BodyModel (ZV, Licht)│
└────────────────────────────┘ └────────────────────────────────────────────────┘
        │                                          │
┌───────▼──────────────────────────────────────────▼────────────────────────────┐
│ E46.Core  Fahrzeugprofil (JSON) · Fehlercode-Wissen · Codier-Katalog ·          │
│           Kennlinien (TuneMap) · Wertecodierung · Trace · Transport-Vertrag     │
└────────────────────────────────────────────────────────────────────────────────┘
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
| `src/E46.Core` | Fahrzeugprofil (Laden + strenge Prüfung), Wert-/Ident-Codierung, Trace-Puffer, Hex-Hilfen, Transport-Vertrag `IKLineTransport`, `LineSettings`, Fehlercodes (SAE J2012) + Reparaturwissen (`Faults/dtc_m47tu.json`), Codier-Katalog, Kennlinien `TuneMap` |
| `src/E46.Protocols` | DS2- und KWP2000-Rahmen, Clients, `KLineLink` (Echo-Behandlung), `DiagnosticBus` (Sperre, Policy, Wiederholung, Sitzungen, Keepalive), Fehlerklassen |
| `src/E46.Transport` | `SerialKLineTransport` (Lese-Thread, Fast-Init über Break), `PortDiscovery` (FTDI-Erkennung, Latenz-Timer aus der Registry) |
| `src/E46.Simulator` | Virtuelle K-Line mit DDE 5.0 (KWP2000), GM5, LSZ, Kombi (DS2), Motormodell mit Antriebsstrang, 14 typische Defekte mit Eigendiagnose, Karosserie (ZV, Licht, Blinker, Kombi) mit Codierspeicher, Fehler-Einspeisung |
| `src/E46.Diagnostics` | Steuergeräte-Suche, Live-Daten-Schleife (blockweise), Fehlerspeicher lesen/löschen, Codieren mit Backup und Rücklese-Vergleich, CSV-Aufzeichnung, Probe-Werkzeug für das echte Fahrzeug |
| `src/E46.Tuning` | Simulator-Datenstand (.bin) mit Checksummen, Prüfung und Korrektur, Hex-Vergleich, virtueller Prüfstand, Schadensmodell, Freigabeliste |
| `src/E46.Cli` | Kommandozeile `e46` |
| `src/E46.App` | Desktop-App `Fluxbolt.exe` (Avalonia), 3D-Software-Renderer, Import .glb/.gltf/.obj |
| `tests/E46.Tests` | 125 Tests: Rahmen (Golden-Telegramme), Profil, Echo/Policy, Simulator-Integration, Motormodell, Fehlerspeicher, Codierung, Bin-Prüfung, Prüfstand |
| `tests/E46.App.Tests` | 12 UI-Tests (ohne Bildschirm), erzeugen Screenshots |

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

### Grundregel: nur lesen

`RequestPolicy.ReadOnly` ist die Standard-Policy des Busses und erlaubt ausschließlich:

| Protokoll | Erlaubt |
|---|---|
| DS2 | `00` Identifikation, `04` Fehlerspeicher lesen, `0B` Status/Messwerte |
| KWP2000 | `81` StartCommunication, `82` StopCommunication, `3E` TesterPresent, `10 81` Standard-Diagnosesitzung, `1A` Ident lesen, `21` Messwertblock lesen, `22` Daten lesen, `18` Fehlerspeicher lesen, `17` Umweltbedingungen lesen |

Alles andere – z. B. Programmiersitzung `10 85`, Codierung schreiben, Flash-Dienste
`34/36/37` – wird **vor** dem Senden abgewiesen. Das ist durch Tests abgesichert.

### Freigabe je Anfrage

Schreibende Dienste laufen nur mit einer Freigabe, die der Aufrufer **für genau diese eine
Anfrage** mitgibt: `bus.RequestAsync(…, elevation: RequestPolicy.X)`. Die Standard-Policy
bleibt dabei „nur lesen“.

| Freigabe | Zusätzlich erlaubt | Wo |
|---|---|---|
| `FaultClear` | DS2 `05`, KWP `14` (Fehlerspeicher löschen) | Fahrzeug und Simulator. Die App löscht erst nach zwei Bestätigungen („Ursache behoben“, „Hinweise gelesen“), schreibt vorher einen Bericht und liest danach erneut (Vorher/Nachher). Kommt ein Code sofort wieder, wird das gemeldet. |
| `SimulatedCoding` | DS2 `08`/`09` (Codierbereich lesen/schreiben) | **nur Simulator** (`SimulatorOnly`). Am echten Kabel wird die Anfrage abgewiesen, weil das Codier-Layout nicht bestätigt ist. |

### Codierung (Phase 3)

`CodingService.WriteAsync`: 1. aktuellen Stand lesen, 2. Backup als JSON mit SHA-256 ablegen
(`Dokumente\Fluxbolt\Codierung-Backups`), 3. schreiben, 4. zurücklesen und Byte für Byte
vergleichen. Weicht etwas ab, wird das Backup sofort zurückgeschrieben. Backups werden beim
Laden über den SHA-256 geprüft. Am echten Fahrzeug braucht es später den Codier-Index je
Steuergerät und bestätigte Bitpositionen. Bis dahin bleibt Codieren auf den Simulator
beschränkt.

### Datenstände und Flashen (Phase 4)

Heute gibt es den **Prüfstand im Simulator** (Abschnitt 8). Er führt eine Freigabeliste
(`Dokumente\Fluxbolt\Pruefstand\freigaben.json`): Jede gemessene Datei wird mit ihrem
SHA-256 als „gesperrt“ oder „Prüfstand bestanden“ eingetragen. Eine Sperre ist **endgültig**.
Erst eine geänderte Datei (neuer Hash) bekommt eine neue Chance. „Bestanden“ ist **keine**
Flash-Freigabe, sondern eine Voraussetzung dafür.

Der spätere Flasher am Fahrzeug folgt diesem Ablauf:

1. *Freigabeliste:* Nur Dateien, die im Prüfstand ohne Bauteilschaden durchgelaufen sind.
2. *Preflight:* Ladegerät angeschlossen, Batteriespannung ≥ 13,0 V (live gemessen), Motor
   aus (Drehzahl 0), Laptop am Netzteil, Backup des Steuergeräts vorhanden.
3. *Datei-Prüfung:* Größe und Kennung passen zur gelesenen Hard-/Software-Nummer,
   Bereichskarte stimmt, Hex-Vergleich mit dem Backup, Prüfsummen prüfen und – nur mit
   verifiziertem Algorithmus – korrigieren.
4. *Zustandsautomat mit Journal:* Jeder Schritt wird protokolliert. Bricht der Vorgang ab,
   setzt die App an der richtigen Stelle wieder auf (Recovery).
5. *Spannungsüberwachung beim Schreiben:* Fällt die Spannung unter die Grenze, hält der
   Flasher vor dem nächsten Block an.
6. Alles zuerst vollständig gegen den Simulator, inklusive Abbrüchen und Spannungseinbrüchen.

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
| Fehlerspeicher DDE über KWP `18 02 FF 00` / `14 FF 00` / `17`, DS2 `04` / `05` | Annahme, **unbestätigt** |
| Fehlercode-Zuordnung und Reparaturhinweise (`Faults/dtc_m47tu.json`) | typisches M47TU-Werkstattwissen, je Code als „Zuordnung unbestätigt“ markiert |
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

### Prüfstand, Datenstände und Schadensmodell (`E46.Tuning`)

- **Simulator-Datenstand (.bin, 64 KiB):** Kennung `E46-SIM-DDE` / `1037SIM001`, Beschreibung,
  Kennlinienbereich `0x1000–0x1FFF`, Programmcode `0x2000–0xEFFF`, zwei Checksummen wie bei
  einem echten Steuergerät: 16-Bit-Bereichssumme über die Kennlinien (`0xFFF4`) und CRC32 über
  alles (`0xFFF0`). `SimBin.Analyze` prüft Format, Kennung, Achse, Checksummen und
  Plausibilität, `CorrectChecksums` rechnet beide neu, `Diff` vergleicht mit Serie
  (benannte Bereiche).
- **Echte EDC16-Abbilder** (512 KiB / 1 MiB / 2 MiB) werden erkannt und abgelehnt: Deren
  Layout und Checksummen-Verfahren sind nicht umgesetzt.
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

**Die vier Test-Maps (`TestMaps`, auch als .bin in `Dokumente\Fluxbolt\Maps`):**

| Test-Map | Ergebnis im Modell | Urteil |
|---|---|---|
| Original-Serie | 150 PS / 331 Nm | bestanden (Referenz) |
| Claude Stage 1 | ca. 186 PS / 398 Nm, Abgas deutlich < 850 °C | bestanden, motorsicher |
| Tuner-Map Aggressiv / Stage 2 | ca. 208 PS / 432 Nm, Lader/Rail/Abgas knapp unter der Grenze | bestanden mit Warnung (Drehmoment > 420 Nm) |
| Überzüchtetes Test-File | über 240 PS / 515 Nm, 2,1 bar, 1850 bar, λ 1,0 | Schaden an Lader, Einspritzanlage, Kolben → gesperrt |

Die Abgastemperatur im Modell wurde dafür nachkalibriert (Abhängigkeit von λ und Spritmenge),
damit eine sauber abgestimmte Stage 2 an der Grenze bleibt und erst das überzogene File
Schäden auslöst. Alle Werte sind Modellwerte, keine Messungen.

## 9. Desktop-App

- **Verbindung:** Simulator oder K+DCAN-Kabel (COM-Port, Echo, DTR/RTS,
  Latenz-Warnung), Szenario und Fehler-Einspeisung, Steuergeräte-Suche mit
  Ident-Feldern und Rohdaten.
- **Tacho & Fahrpedal:** frei belegbare Rundinstrumente (Messwert, Sollwert-Marke,
  Bereich, Warn- und Grenzbereich, Unterspannungswarnung). Das Layout wird in
  `Einstellungen\tacho.json` gespeichert. Im Simulator: Fahrpedal 0–100 %, Last, Gang,
  Prüfstandsbremse, Motor starten/abstellen, Notlauf-Anzeige.
- **Live-Daten:** Messwert-Auswahl, Kacheln mit Min/Max, Diagramme je Größe (Ist
  durchgezogen, Soll gestrichelt), Zeitfenster 15–120 s, CSV-Aufzeichnung (Semikolon,
  Dezimalkomma).
- **Fehlerspeicher:** alle Steuergeräte lesen. Je Eintrag Status, Warnlampe, Häufigkeit,
  Umweltbedingungen, Bedeutung, typische Ursachen (häufig/möglich/selten), Prüfschritte mit
  Sollzustand und Live-Werten, Hinweise vor dem Löschen. Löschen mit Bestätigung, Bericht
  (`Berichte\`). Im Simulator Defekte ein-/ausbauen und Volllastzüge fahren.
- **Codierung & Fahrzeug:** interaktive **3D-Ansicht** (`CarViewport`) des virtuellen Coupés:
  linke Maustaste drehen, rechte/mittlere oder Shift verschieben, Mausrad zoomen, Doppelklick
  zurück; Szene „Studio“ oder „Straße“ (Dämmerung, Straße läuft unter dem Auto durch, Räder
  drehen mit der Geschwindigkeit). Standlichtringe, Abblendlicht (mit Lichtkegel auf der
  Straße), Blinker, Rück- und Bremslicht leuchten nach dem `BodyModel`. Import eigener Modelle
  (.glb/.gltf/.obj, siehe unten). **Fehler-Knöpfe** schreiben einen Fehler sofort ins
  Steuergerät (LMM P0101, Ladedruck P0299, Glühkerze P0672, AGR P0402, Raildruck P0087,
  Abblendlicht LSZ 21, zufälliger M47-Fehler); „Zum Fehlerspeicher“ springt zum Auslesen.
  **Kombi** im E46-Diesel-Stil (`ClusterPreview`): orange Beleuchtung, links klein Tank,
  Tacho 0–240 km/h mit Kilometerzähler, Drehzahlmesser 0–6000 mit variablem Vorwarnfeld
  (kalt ab 3000, warm ab 4500) und Rot ab 4750, unten im Drehzahlmesser die Verbrauchsanzeige
  0–30 l/100 km (im Stand am Anschlag), rechts klein Kühlmittel, Blinkerpfeile,
  Kontrollleuchten mit Text, Außentemperatur. Fahren & Bedienen: Zündung, Motor an/aus
  (jederzeit; das Auto rollt dann aus), Anfahren 30 km/h, schneller 80 km/h, Anhalten, ZV,
  Blinker, Lichtschalter. Das Auto steht, bis es losfahren soll. Die Seite startet den
  Simulator selbst, alle Knöpfe sind sofort bedienbar. Codierparameter je Steuergerät mit
  Ist-Stand, „geändert“-Markierung und Testanleitung.
- **Prüfstand:** vier Test-Maps als Kacheln mit Urteil (motorsicher / an der Grenze /
  Motorschaden), eigene .bin laden/speichern oder Regler (Menge, Menge oben, Ladedruck, Rail,
  λmin, Überladeschutz). Prüfergebnis, Checksummen-Korrektur, Hex-Vergleich mit Serie.
  **Großes Leistungsdiagramm:** PS und Nm über der Drehzahl in zwei übereinanderliegenden
  Feldern mit gemeinsamer Drehzahlachse (je Feld eine y-Achse), Datenstand blau, Serie grau
  gestrichelt (schon vor der ersten Messung sichtbar), Spitzenwerte beschriftet, Warngrenze
  420 Nm, gemeinsames Fadenkreuz mit Ablesewerten. Die Kurve entsteht während der Messung;
  daneben läuft das Auto in 3D auf dem Rollenprüfstand (oder auf der Straße). Darunter
  weitere Messgrößen (Ladedruck, Rail, Abgas, Rauch) mit Grenzen. Alarm mit Bauteil und
  Begründung, Status der Freigabeliste, Live-Betrieb mit Fahrpedal und Bremsdrehzahl.
- **Telegramme:** jeder gesendete/empfangene Rahmen mit Zeitstempel, Filter, Pause,
  Export.
- **Kopfzeile:** Modus-Anzeige (SIMULATION orange / LIVE-FAHRZEUG rot / nicht verbunden) und
  „NUR LESEN · FREIGABE JE AKTION“.
- **Ablage** getrennt vom Programm unter `Dokumente\Fluxbolt\` (`AppFolders`):
  `Aufzeichnungen`, `Mitschnitte`, `Berichte`, `Codierung-Backups`, `Pruefstand`,
  `Einstellungen` (`tacho.json`, `3d-modell.json`), `Maps`, `3D-Modelle`, `Logs`
  (`fluxbolt.log`). Der frühere Ordner `Dokumente\E46Toolkit` wird beim ersten Start
  übernommen (umbenannt, oder fehlende Dateien kopiert – nichts wird überschrieben).
  `UPDATE.bat` und `START.bat` ersetzen nur Programmdateien.

### 3D-Ansicht

Eigener Software-Renderer (`Rendering/`), damit die App ohne GPU-Abhängigkeit überall gleich
aussieht: Z-Puffer, Gouraud-Beleuchtung mit eigenem Licht-Set je Szene, Umgebungsspiegelung mit
Fresnel auf Lack und Glas, Leuchten als additive Glühpunkte mit Tiefentest, Lichtkegel und
Schatten auf dem Boden, Nebel auf der Straße. Gerendert wird im Hintergrund (rund 20–45 ms
für 1200×560), nach 0,3 s Ruhe in doppelter Auflösung.

- **Eingebautes Modell** (`E46CoupeModel`): prozedurales Coupé in E46-Proportionen
  (4,49 m × 1,76 m, Radstand 2,73 m, rund 32 000 Dreiecke): Karosserie mit Radläufen,
  Glashaus, Doppelscheinwerfer mit Standlichtringen, Niere als Gestaltungsmerkmal (kein
  Hersteller-Emblem), L-förmige Heckleuchten, Spiegel, Türfugen, 5-Doppelspeichen-Felgen
  mit Bremsscheibe und Sattel. Koordinaten: Meter, Y oben, +Z vorn, +X linke Seite.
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
e46 ports                                   COM-Ports (FTDI markiert, Latenz)
e46 profile                                 Profil mit verified-Status
e46 scan  [--port COM3]                     Steuergeräte suchen
e46 live  [--port COM3] --values rpm,boost_act --csv lauf.csv --duration 30
e46 probe --port COM3 --ecu DDE --detect --lids 00-FF --ident 80-9F --out probe.json
e46 fehler [--port COM3] [--defekt VntVacuumLeak]   Fehlerspeicher mit Reparaturhilfe
e46 pruefstand --preset serie|stage1|stage2|motorschaden [--export datei.bin]
e46 pruefstand --bin datei.bin              Datei prüfen und messen (Exit-Code 2 bei Schaden)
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
| 1 | Grundgerüst, DS2/KWP2000, Simulator, Live-Daten, CLI, App | **fertig**, am Fahrzeug lesend |
| 2 | Fehlerspeicher lesen/löschen mit Reparaturhilfe | **fertig im Simulator**, am Fahrzeug lesen + löschen mit Bestätigung (Telegramme unbestätigt) |
| 3 | Codierung GM5/LSZ/Kombi mit Backup und Rücklese-Vergleich, virtuelles Fahrzeug | **fertig im Simulator**, am Fahrzeug gesperrt bis Codier-Index und Bits bestätigt sind |
| 4 | Datenstände prüfen, Checksummen, Prüfstand mit Schadensmodell, Freigabeliste | **fertig im Simulator** |
| 4b | DDE am Fahrzeug lesen und flashen | offen, braucht Bosch-Nummer 0281… und bestätigtes Layout |

## 13. Bauen und Testen

```
dotnet build E46Toolkit.slnx
dotnet test  E46Toolkit.slnx
dotnet run --project src/E46.App
dotnet run --project src/E46.Cli -- scan
```

UI-Screenshots erzeugen: Umgebungsvariable `E46_SCREENSHOT_DIR` auf einen Ordner setzen und
`dotnet test tests/E46.App.Tests` ausführen.

Windows-Build: `.github/workflows/windows-build.yml` baut und testet jeden Push auf Windows.
Danach erzeugt der Build über `START.bat /nurbauen` die eigenständige `Fluxbolt.exe` (mit
eingebettetem Symbol `app.ico`), prüft Produktname und Symbol und lädt sie als Artefakt und
als Release „aktuell“ (`Fluxbolt-win-x64.zip` mit `UPDATE.bat` und `LIESMICH.txt`) hoch.
Anschließend testet der Workflow `UPDATE.bat` in einem ZIP-Ordner mit alter EXE: Die EXE muss
ersetzt werden, eine Datei in `Dokumente\Fluxbolt` muss erhalten bleiben.

Update auf dem PC: `UPDATE.bat` (Git-Ordner: `git fetch`, eigene Änderungen per `git stash`
sichern, `git pull --ff-only`, App schließen, `START.bat /neu`; ZIP-Ordner: Release „aktuell“
laden – bei privatem Repository über `gh` oder `FLUXBOLT_GITHUB_TOKEN` –, App schließen, nur
`Fluxbolt.exe` tauschen). Die Datei läuft aus einer Kopie in `%TEMP%`, damit `git pull` sie
selbst ersetzen darf. Weil der Repository-Name auf einen Punkt endet
(den Windows im Ordnernamen entfernt), holt der Workflow den Code selbst nach `C:\e46`.
