<p align="center"><img src="docs/img/logo-512.png" width="160" alt="TrackCore-Logo: Sechskant mit Tacho-Ring und Blitz"></p>

# TrackCore

**Diagnose · Codierung · Prüfstand & Kennfeld-Werkstatt** für BMW, VW, Audi, Seat und Škoda. TrackCore erkennt Protokoll,
Fahrgestellnummer und Fahrzeug selbst und bringt für jedes Fahrzeug einen **digitalen Zwilling** mit
(Motor, Karosserie, Kombi, 3D-Modell), damit alles erst am PC ausprobiert werden kann. Der Diagnose-Stack
ist eigenständig und läuft ohne EDIABAS/INPA.

### Fahrzeuge

Die Auswahl in der Kopfzeile geht in vier Schritten: **Marke → Baujahr → Baureihe → Modell/Motor**. Jeder
Schritt filtert den nächsten: Nach dem Baujahr erscheinen nur Baureihen und Motoren, die es in diesem Jahr gab
(2012 also F30, F10 und F06, aber kein E46). Beim Motor stehen Motorcode, Hubraum, PS und Nm. Hinterlegt sind
501 Modelle, davon 374 von BMW.

| Marke | Baureihen |
|---|---|
| BMW | 1er E81/E82/E87/E88, F20/F21 · 3er E36, E46, E90/E91/E92/E93, F30/F31/F34, G20/G21 · 4er F32/F33/F36, G22 · 5er E39, E60/E61, F10/F11, G30 · 6er E63/E64, F06/F12/F13 · X3 E83/F25, X5 E53/E70/F15 |
| VW | Golf 4/Bora, Golf 5, Golf 6, Golf 7/7.5 · Scirocco III, CC/Passat CC, Corrado · Passat B6/B7/B8, Polo 6R/6C |
| Audi | A3/S3 8L, 8P, 8V · A4 B6, B7, B8, B9 · A5 8T, F5 · A6 C6, C7 |
| Seat, Škoda | Leon 1M, 1P, 5F · Octavia 1Z, 5E |

Es fehlen V8- und V10-Motoren (auch in M-Modellen) sowie die M2/M3/M4 der F-Baureihen. Leistungsdaten und
Bauzeiten stammen aus allgemeinem Wissen, nicht aus einer BMW-Datenbank; einzelne Werte können abweichen.

**Alle Fahrzeuge** haben Diagnose, Codierung und Service & Check. **Tuning** (Prüfstand, Performance-Timer,
Kennfeld-Werkstatt, Live Stage-Check) gibt es für **alle BMW der E- und F-Baureihen** und drei VW. Bei allen anderen ist der
Bereich gesperrt. Neun Referenzfahrzeuge haben ein von Hand abgestimmtes Motormodell, bei den übrigen wird es
aus Hubraum, Leistung und Drehmoment gerechnet:

| Fahrzeug | Motor | Leistung Serie |
|---|---|---|
| BMW E46 320cd Coupé (nur Baujahr 2004) | M47TU, Common-Rail-Diesel | 150 PS / 330 Nm |
| BMW E46 330d (204 PS) | M57TU, Reihensechszylinder-Diesel | 204 PS / 410 Nm |
| BMW E91 318d Touring | N47, Diesel mit DPF | 143 PS / 300 Nm |
| BMW E90 335i und E92 335i | N54, Biturbo-Benziner | 306 PS / 400 Nm |
| BMW F06 640d Gran Coupé | N57Z, Biturbo-Diesel mit DPF | 313 PS / 630 Nm |
| VW Golf 4 1.9 TDI | ARL, Pumpe-Düse | 150 PS / 320 Nm |
| VW Golf 5 2.0 TDI | BKD, Pumpe-Düse | 140 PS / 320 Nm |
| VW Golf 6 GTI | CCZB, Turbo-Benziner | 211 PS / 280 Nm |

Das 3D-Modell ist bei allen Fahrzeugen das E46 Coupé; eigene Modelle lassen sich importieren.

### Welcher Adapter für welches Fahrzeug

| Adapter | Fahrzeuge | Protokoll |
|---|---|---|
| K+DCAN-Kabel (FTDI), Schalter auf K-Line (Pin 7+8 gebrückt) | BMW E36, E39, E46, X3 E83, X5 E53 · ältere VAG-Fahrzeuge wie Golf 4 | DS2, KWP2000 · KWP1281 |
| K+DCAN-Kabel (FTDI), Schalter auf D-CAN | BMW E8x, E9x, E60/E61, E63/E64, X5 E70, F-Baureihen | D-CAN |
| ENET-Kabel (Netzwerk) | BMW F- und G-Baureihen | UDS über Ethernet |
| CAN-Adapter mit SLCAN-Befehlssatz | VW, Audi, Seat, Škoda ab etwa 2003 | TP2.0, UDS |

Ein K+DCAN-Kabel kann das CAN-Protokoll der VAG-Fahrzeuge nicht. Die App sagt das vor dem Verbinden.

> Private Nutzung an eigenen Motorsport-, Show- und Testfahrzeugen ohne Straßenzulassung,
> nur auf abgesperrtem Privatgelände, Prüfstand oder Rennstrecke. Am echten Fahrzeug ist die
> App **nur lesend**. Fehlerspeicher-Löschen braucht eine Bestätigung je Vorgang. Codieren und
> Service laufen bisher **nur im Simulator**, Datenstände und Prüfstand grundsätzlich. Keine Wegfahrsperren- und keine
> Abgas-Abschaltfunktionen.

| Diagnose & Fehlerspeicher: Scan mit Ampel | Geführte Fehlersuche direkt am gefundenen Fehler |
|---|---|
| ![Fahrzeugscan](docs/img/37_fahrzeugscan.png) | ![Geführte Fehlersuche](docs/img/38_gefuehrte_fehlersuche.png) |

| Start von TrackCore | Alle Karten zugeklappt |
|---|---|
| ![Start](docs/img/42_start.png) | ![Zugeklappt](docs/img/43_alles_zugeklappt.png) |

| Stellglieder & Adaptionen | Log-Viewer |
|---|---|
| ![Stellglieder](docs/img/39_stellglieder.png) | ![Log-Viewer](docs/img/40_log_viewer.png) |

| Codierung & Fahrzeug: 3D-Vorschau, Fahren, Codierliste | Lichtspiel-Editor („Show-Modus“) |
|---|---|
| ![Codierung](docs/img/08_codierung_fahrzeug.png) | ![Lichtspiel](docs/img/13_lichtspiel.png) |

| Fahrzeugauswahl in Stufen | Automatisch erkanntes Fahrzeug |
|---|---|
| ![Fahrzeugauswahl](docs/img/24_fahrzeugauswahl.png) | ![Erkennung](docs/img/23_fahrzeug_erkannt.png) |

| Kennfeld-Werkstatt: Befunde, Motorschutz, Prüfsummen | Hex-Vergleich mit dem Original |
|---|---|
| ![Kennfeld-Werkstatt](docs/img/29_kennfeld_werkstatt.png) | ![Hex-Vergleich](docs/img/30_hex_vergleich.png) |

| Stage 1 auf dem eigenen Original, Export für MPPS | Live Stage-Check: Auswertung der Testfahrt |
|---|---|
| ![Flash-Export](docs/img/31_flash_export.png) | ![Stage-Check](docs/img/33_stage_check_ergebnis.png) |

| Live Stage-Check während der Fahrt | Live Stage-Check: Notlauf erkannt |
|---|---|
| ![Testfahrt](docs/img/32_stage_check_fahrt.png) | ![Notlauf](docs/img/34_stage_check_abweichung.png) |

| Motorschutz-Sperre: zu hoher Ladedruck | Neuer Fehlereintrag während der Fahrt |
|---|---|
| ![Motorschutz-Sperre](docs/img/36_motorschutz_sperre.png) | ![Fehlereintrag](docs/img/35_stage_check_fehlereintrag.png) |

| Hardware-Setup im Performance-Timer (nur Simulator) | Fahrzeug ohne Tuning-Freigabe |
|---|---|
| ![Hardware-Setup](docs/img/26_timer_hardware.png) | ![Gesperrt](docs/img/27_tuning_gesperrt_scirocco3.png) |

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

| Motorschaden-Test: Datei gesperrt | Injektor-Abschaltung: fünf Klicks bis zur Freigabe |
|---|---|
| ![Schaden](docs/img/09_pruefstand_schaden.png) | ![Injektor-Sicherung](docs/img/44_injektor_gesichert.png) |

| Prüfstand mit E91 318d | Fehler einbauen (nur Simulator) |
|---|---|
| ![E91](docs/img/15_fahrzeug_e91.png) | ![Fehler auslösen](docs/img/08b_fehler_ausloesen.png) |

## Installieren (Windows)

1. **[TrackCore-Setup.exe](../../releases/latest/download/TrackCore-Setup.exe)** laden und doppelklicken.
2. Meldet Windows „Der Computer wurde durch Windows geschützt“: *Weitere Informationen → Trotzdem ausführen*. Das Setup
   ist nicht signiert.
3. *Installieren*, dann *Fertigstellen*. TrackCore startet und liegt mit einem Symbol auf dem Desktop und im Startmenü.

Administratorrechte und .NET sind nicht nötig, ein Konsolenfenster erscheint nie. Das Programm liegt in
`%LOCALAPPDATA%\TrackCore`. Eine ältere Einrichtung mit `Install-Desktop.bat` (bis 0.10) oder unter dem früheren Namen
Fluxbolt (bis 0.6) löst das Setup ab, samt Verknüpfungen. Alte Ordner mit `START.bat` oder `UPDATE.bat` werden nicht mehr
gebraucht.

**Entfernen:** Windows-Einstellungen → Apps → TrackCore → Deinstallieren. Deine Daten bleiben.

### Aktualisieren mit einem Klick

Oben in TrackCore auf **Nach Updates suchen** klicken. TrackCore fragt GitHub nach der neuesten Version, lädt sie, prüft
die Prüfsumme, tauscht sich unsichtbar aus und startet von selbst neu. `Dokumente\TrackCore` bleibt unverändert. Klappt
etwas nicht, läuft die bisherige Version weiter, und oben steht, woran es lag. Solange ein echtes Fahrzeug verbunden ist,
startet kein Update.

### Wenn TrackCore nicht startet

TrackCore meldet jeden Startfehler in einem Fenster und schreibt ihn nach
`Dokumente\TrackCore\Logs\crash.log`. Ist „Dokumente“ gesperrt, liegen Protokoll und Daten in
`%LOCALAPPDATA%\TrackCore\Daten`. `TrackCore.exe --absturztest` löst zur Probe einen Fehler aus.

### Aus dem Quellcode

Nur zum Entwickeln, mit dem [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```
dotnet run --project src/TrackCore.App
```

### Wo deine Daten liegen

Alles, was du erzeugst, liegt **getrennt vom Programm** in `Dokumente\TrackCore\`:

| Ordner | Inhalt |
|---|---|
| `Codierung-Backups\` | Backup (JSON + SHA-256) vor jedem Codier-Schreibvorgang |
| `Einstellungen\` | Tacho-Layout je Fahrzeug (`tacho.json`, `tacho_<fahrzeug>.json`), 3D-Modell-Wahl (`3d-modell.json`), Fahrzeugwahl (`fahrzeug.json`), bestätigte Fahrzeuge zu Fahrgestellnummern (`fahrgestellnummern.json`, nur lokal), Start-Sound aus (`start-sound-aus.txt`) |
| `Lichtspiele\` | eigene Lichtshows (JSON) aus dem Lichtspiel-Editor |
| `Logs\` | `trackcore.log` – Fehlerprotokoll der App, `crash.log` – Abstürze mit Ursache, `stagecheck_*.txt` und `.csv` – Auswertung und Messwerte der Testfahrten |
| `Maps\` | Test-Maps als .bin und eigene Dateien |
| `Backups\` | schreibgeschützte Kopie jeder in der Kennfeld-Werkstatt geladenen Originaldatei (hieß bis 0.7 `Original-Dateien\`, wird umbenannt) |
| `ReadyToFlash\` | fertige Flash-Dateien aus der Kennfeld-Werkstatt, jeweils mit Prüfbericht |
| `3D-Modelle\` | importierte .glb/.gltf/.obj (mit .mtl/.bin/Texturen) |
| `Pruefstand\` | Freigabeliste (SHA-256 je gemessenem Datenstand, Sperren) |
| `Traces\` | Raw-Traces der Verbindungen und Telegramm-Exporte (hieß bis 0.3.0 `Mitschnitte\`, wird umbenannt) |
| `Berichte\`, `Aufzeichnungen\` | Fehlerspeicher-Berichte, CSV |

Setup, Update und Deinstallation fassen diesen Ordner nicht an. Daten aus den früheren Ordnern `Dokumente\Fluxbolt`
(bis 0.6) und `Dokumente\E46Toolkit` (bis 0.1) übernimmt der erste Start: Normalerweise wird der Ordner nur umbenannt.
Gibt es `Dokumente\TrackCore` schon oder ist eine Datei gerade geöffnet, kopiert TrackCore die fehlenden Dateien, und der
alte Ordner bleibt als Sicherung stehen. Überschrieben oder gelöscht wird nichts.

## Was die App kann

Beim Start schlägt ein Blitz ein, daraus erscheint das Logo, nach rund zweieinhalb Sekunden öffnet sich das Hauptfenster.
Den Donner schaltest du über das Zahnrad oben rechts stumm („Start-Sound“).

Karten und Bereiche klappen mit einem Klick auf die Überschrift zu. „Alle zuklappen“ oben rechts nimmt sie alle auf einmal.

| Seite | Inhalt | Echtes Auto | Simulator |
|---|---|---|---|
| Verbindung | Simulator (je gewähltem Fahrzeug) oder echtes Fahrzeug. **Verbinden** probiert die passenden Protokolle durch, liest Fahrgestellnummer und Steuergeräte und stellt das Fahrzeug ein (siehe unten). **Kabel-Assistent**: Adapter erkennen, Latenz-Timer prüfen (1 ms), Schalterstellung je Fahrzeug, Zündung, Schutz. **Nur-Lesen-Schutz** (siehe unten). Steuergeräte-Suche. **Raw-Trace** mit einem Klick speichern | lesen | ja |
| Diagnose & Fehlerspeicher | **Komplett-Fahrzeugscan**: ein Klick fragt alle Steuergeräte ab (Motor, Getriebe, DSC, Airbag, GM5/FRM/CAS, LSZ, Kombi, IHKA, PDC), Kacheln mit Ampel. Darunter stehen nur die gefundenen Fehler, je Code (Diesel, Pumpe-Düse und Benziner) mit Bedeutung und typischen Ursachen. **Geführte Fehlersuche** direkt am Fehler: Sichtprüfung, Stellglied-Test, Live-Werte, Log, Adaption, Hinweise vor dem Löschen, jeder Schritt mit Bewertung und Notiz. Einzeln oder alle löschen nach Rückfrage, vorher ein Bericht, danach ein Kontroll-Scan. **Diagnosebericht** als PDF oder HTML. **Simulator: Fehler einbauen**: LMM, Ladedruck, Glühkerze, AGR, Raildruck, Abblendlicht, zufälliger Fehler | lesen, Löschen mit Bestätigung | ja |
| Live-Daten | Diagramme je Größe, Min/Max, CSV-Aufzeichnung | lesen | ja |
| Tacho & Fahrpedal | Frei belegbare Rundinstrumente (Drehzahl mit Warn- und Rotbereich je Motor, Geschwindigkeit, Ladedruck Soll/Ist, Rail, Luftmasse, Kühlmittel, Öl, Abgastemperatur, Batterie …), Layout wird gespeichert. Zeiger laufen im Bildschirmtakt weich nach. Fahrpedal 0–100 %, Last (frei drehen, Straße, Prüfstand mit Bremse). Steht nur im Menü, solange der Simulator läuft | – | ja |
| Stellglieder & Adaptionen | Kühlerlüfter, Vorförderpumpe, Ladedrucksteller, AGR, Injektor-Abschaltung (Zylinder-Selektivtest, erst nach fünf Klicks auf den Sicherheits-Schalter), Kombi-Zeigertest. Lernwerte zurücksetzen: LMM, Ladedruck, Raildruck, Drosselklappe/AGR, Getriebe, Lenkwinkel (siehe unten) | teilweise, mit Bestätigung | ja |
| Log-Viewer | Aufgezeichnete Fahrten (`.csv`) öffnen, bis zu acht Kurven übereinanderlegen, zoomen, mit dem Fadenkreuz ablesen | nur Dateien | nur Dateien |
| Codierung & Fahrzeug | **Vorschau** mit Splitter und Zoom, Umschalter „3D-Fahrzeug / Kombiinstrument“. 3D-Modell (drehen, zoomen, verschieben; Studio oder Straße bei Dämmerung) mit Standlichtringen, Abblend- und Fernlicht, Nebelscheinwerfern, Blinkern, Rück- und Bremslichtern, drehenden Rädern; Import eigener .glb/.gltf/.obj. **Fahren & Bedienen**: Zündung, Motor, Anfahren, schneller, Anhalten, ZV, Blinker, Licht. **Codierliste** passend zur Baureihe, beim E46 mit 49 Funktionen in GM5, LSZ, Kombi, IHKA und PDC (gruppiert, durchsuchbar, Wirkung am virtuellen Auto), darunter acht Schalter gegen flackernde LED-Rückleuchten (siehe unten), Backup und Rücklese-Vergleich. **Lichtspiel-Editor** (siehe unten) | gesperrt | ja |
| Service & Check | **Gebrauchtwagen-Check**: Kilometerstand aus Kombi, LSZ/FRM, CAS, DDE und Getriebe gleichzeitig lesen und vergleichen, FIN über alle Steuergeräte abgleichen (Alarm bei Abweichung). **Injektor-Abgleich**: Mengenkorrektur, Laufruhe und bei Pumpe-Düse die Schaltzeit je Zylinder als Balken, mit Warnung vor verschlissenen Injektoren. **Service-Intervalle** zurücksetzen. **Batterie registrieren** (Kapazität, Blei-Säure/AGM, IBS). **DPF**: Ruß, Asche, Differenzdruck, Zwangsregeneration mit Vorbedingungen (Kühlmittel > 75 °C, Motor läuft, Tank, keine Fehler) | lesen (km, FIN) | ja |
| Prüfstand | **Test-Maps** je Fahrzeug (vier, bei Saugmotoren zwei) oder eigene .bin, Prüfung und Checksummen-Korrektur, Hex-Vergleich mit Serie. **Volllastmessung** im Prüfstandsgang: großes Diagramm PS und Nm über Drehzahl, gestrichelte Serienkurve, die Kurve entsteht während der Messung, das Auto dreht dazu in 3D in der Prüfstandshalle (oder fährt auf der Straße). Schadensmodell je Motor (Lader, Rail, Abgas, Kupplung). Ein Schaden sperrt die Datei (SHA-256). Live-Betrieb mit Fahrpedal. **Hardware-Setup** (siehe unten). Nur für die freigegebenen Fahrzeuge | – | ja |
| Performance-Timer | Beschleunigungslauf auf der virtuellen Straße: 0–100, 80–120, 100–200 km/h und Viertelmeile, immer mit einem Vergleichslauf auf dem Serienstand. Tempo-Kurve, Streckenbild und Ergebniskarten mit der Differenz zur Serie. Mit Hardware-Setup. Nur für die freigegebenen Fahrzeuge | – | ja |
| Telegramme | Jeder Rahmen mit Zeitstempel, Filter, Export | ja | ja |
| Kennfeld-Werkstatt | Stage 1 oder 2 auf das eigene Original anwenden (E46 320cd) oder echte .bin-Dateien vergleichen, Motorschutz und Prüfsummen prüfen, Flash-Datei mit Prüfbericht exportieren (siehe unten) | nur Dateien | nur Dateien |
| Live Stage-Check | Testfahrt nach dem Flashen: Soll gegen Ist bei Ladedruck, Raildruck und Luftmasse, dazu Einspritzmenge, Kühlmittel und Fehlerspeicher. Warnt sofort, urteilt am Ende und speichert ein Log (siehe unten) | lesen | ja |

### LED-Rückleuchten: Flackern abschalten (Fahrzeuge mit LSZ, z. B. E46)

Das Lichtschaltzentrum prüft Lampen auf Ausfall: ausgeschaltete mit kurzen Stromstößen (Kaltüberwachung), eingeschaltete
mit kurzen Unterbrechungen (Warmüberwachung). LEDs blitzen oder flackern dabei. Unter *Codierung & Fahrzeug → LSZ* gibt
es für Rückfahrscheinwerfer, Bremslicht, Standlicht/Rücklicht und Kennzeichenlicht je einen Schalter für beide Prüfungen:
`KALTUEBERWACHUNG_RFS`, `WARMUEBERWACHUNG_RFS`, `…_BL`, `…_SL`, `…_KZL`. „LED-Rückleuchten nachgerüstet“ zeigt die Wirkung
am virtuellen Auto.

**Am echten Auto** schreibt TrackCore nicht selbst: Welches Byte zu welcher Lampe gehört, hängt vom Codierindex des LSZ ab
und ist hier nicht hinterlegt, ein falsches Byte kann andere Lichtfunktionen verstellen. NCS Expert kennt die Zuordnung.
„LED-Flackern am echten Auto abschalten“ öffnet die dort gelesene `FSW_PSW.TRC`, stellt genau die gewählten Einträge auf
`nicht_aktiv` und speichert das Ergebnis als `FSW_PSW.MAN` zum Codieren. An einer Datei aus einem echten Fahrzeug ist das
noch nicht erprobt.

![Schalter für die LED-Nachrüstung](docs/img/41_led_schalter.png)

**Rückfahrscheinwerfer am E46:** Die BMW-Diagnosebeschreibung des LSZ (ab 09/2001) nennt für ihn weder einen Ausgang noch
einen Fehlercode. Bleibt das Flackern nach dem Codieren, liegt es eher an der LED selbst, an der Masse oder am
Rückfahrlichtschalter. Blitzt eine Leuchte nur ausgeschaltet auf, ist es die Kaltüberwachung, flackert sie nur
eingeschaltet, die Warmüberwachung.

### Stellglieder und Adaptionen am echten Fahrzeug

Im Simulator geht alles. Am Fahrzeug sendet TrackCore nur Telegramme, die für das Steuergerät dokumentiert sind, und
nur bei ausgeschaltetem Nur-Lesen-Schutz, passendem Motorzustand und nach Bestätigung. Jede Ansteuerung endet von selbst.

| Fahrzeug | Freigegeben | Gesperrt (mit Grund und Handprüfung in der App) |
|---|---|---|
| BMW Diesel, E-Baureihen mit DDE 5 bis 7 | Kühlerlüfter, Vorförderpumpe, Ladedrucksteller, AGR | Zylinder-Selektivtest, Zeigertest |
| BMW Diesel, F-Baureihen mit DDE 7 | die Bauteile mit dokumentierter UDS-Kennung | übrige Prüfungen |
| BMW Diesel mit DDE 6 | zusätzlich: Lernwert Luftmasse/Einspritzmenge zurücksetzen | übrige Adaptionen |
| VW mit KWP1281 (Golf 4, Bora) | Stellglieddiagnose in der Reihenfolge des Steuergeräts | Adaptionen |
| BMW Benziner, VAG über CAN | – | alle |

Keines dieser Telegramme ist bisher an einem echten Fahrzeug bestätigt.

### Kennfeld-Werkstatt (echte .bin-Dateien)

Für BMW E- und F-Modelle, die als reine Rennstrecken- und Driftfahrzeuge laufen. Die Seite arbeitet **nur mit Dateien**:

1. **Original laden** (das ausgelesene Backup). TrackCore zeigt Steuergerätefamilie, Bosch-Hardware- und
   Softwarenummer und legt eine Sicherungskopie an. Das Original wird nie überschrieben.
2. **Tuning-Stufe wählen** (E46 320cd) oder **eigene Datei laden.** Die Stufe wird auf dein Original angewendet, siehe
   unten. Bei eigenen Dateien prüft TrackCore gegen das Original. Die Befunde nennen falsche Größe, andere Hardware oder Software, verschlüsselte oder leere
   Dateien. Ist ein Fahrzeug verbunden, werden dessen Kennungen mit der Datei verglichen.
3. **Definition.** Beim E46 320cd ist die eingebaute **EDC16C1-Vorlage** schon gewählt. Sie sucht Ladedruck-Sollwert,
   Raildruck-Sollwert, Fahrerwunsch und Drehmomentbegrenzer am Aufbau (Achsen, Wertebereich, Verlauf) in deinem Original.
   Ein Zweck gilt nur als erkannt, wenn mehrere passende Kennfelder dicht beieinander liegen. Feste Adressen wären je
   Softwarestand anders. Treffer heißen deshalb „vermutet“, und was nicht gefunden wird, bleibt
   „nicht prüfbar“, nie „in Ordnung“. Die gefundene Liste lässt sich als `.csv` speichern und anpassen. Eine eigene
   Definition (`.xdf` von TunerPro oder `.csv`) hat Vorrang. Der **Motorschutz-Check** bewertet damit gegen dein Original.
4. **Fertige Flash-Datei exportieren** („Für MPPS V18 exportieren“). Ein Klick rechnet die Prüfsummen neu und legt die Datei mit Fahrzeug,
   Softwarenummer und Datum im Namen samt Prüfbericht in `ReadyToFlash\` ab, bereit für MPPS, KESS und ähnliche
   Werkzeuge. TrackCore rechnet nur Prüfsummen neu, deren Verfahren sich am Original nachweisen lässt. Gelingt das nicht,
   steht `PRUEFSUMME-OFFEN` im Dateinamen: Dann muss dein Flash-Programm die Prüfsummen korrigieren.

Dazu gibt es einen **Hex-Vergleich** Original gegen eigene Datei, jeder geänderte Bereich mit Adresse zum Anklicken.

**Tuning-Stufen für den E46 320cd (M47TU, EDC16C1)**

| Stufe | Ziel im Prüfstandsmodell | Was sich ändert |
|---|---|---|
| TrackCore Stage 1 | ca. 185 PS / 400 Nm | Ladedruck-Sollwert bis 2,71 bar absolut, Drehmomentbegrenzer und Fahrerwunsch bis +21 %, Raildruck bleibt Serie |
| Stage 2 Sport | ca. 205 PS / 435 Nm | Ladedruck-Sollwert bis 2,75 bar absolut, Begrenzer bis +30 % vom Serien-Höchstwert, Raildruck bis 1670 bar. Nur mit verstärkter Kupplung |

Geändert werden nur diese Kennfelder, Lade- und Raildruck erst ab der oberen Lasthälfte. Softwarestand, Kennungen und Wegfahrsperren-Daten
bleiben Byte für Byte gleich. Rauchbegrenzung, Ladedruck-Obergrenze und Drehzahl-Abregelung bleiben Serie; am Fahrzeug
kann deshalb weniger ankommen als im Modell. Fehlt ein Kennfeld oder ist das Original schon verändert, entsteht keine
Datei.

**Motorschutz-Sperre.** Über den Grenzen lässt sich nichts exportieren, eine Bestätigung öffnet die Sperre nicht. Für den
M47TU gilt:

| Größe | Gesperrt ab |
|---|---|
| Ladedruck (Sollwert und Obergrenze) | Original +20 % und 0,05 bar, höchstens 1,75 bar Überdruck |
| Raildruck | Original +5 %, höchstens 1700 bar |
| Drehmomentbegrenzer | Original +33 %, zu bestätigen ab +22 % |
| Abgastemperatur im Prüfstandsmodell | 850 °C, zu bestätigen ab 825 °C |

Gesperrt sind auch Dateien, bei denen sich eine dieser Größen nicht prüfen lässt, ein schon getuntes „Original“, eine andere
Softwarenummer, Simulator-Dateien (darunter das Motorschaden-Profil) und alles, was auf dem virtuellen Prüfstand den
Motor zerstört hat. Änderungen an Stellen, die TrackCore nicht kennt, sind nur zu bestätigen: Ob etwa ein Rauch- oder
Bauteilschutz-Kennfeld ausgehebelt ist, kann die Werkstatt nicht beurteilen.

CSV-Aufbau (`art`: ladedruck, raildruck, begrenzer, fahrerwunsch oder leer):

```
name;art;adresse;zeilen;spalten;typ;faktor;offset;einheit
Ladedruck-Soll;ladedruck;0x4103C;12;16;u16be;1;0;hPa
```

**Auslesen und Schreiben über OBD ist nicht eingebaut.** Dafür fehlen je Steuergerät ein bestätigtes Speicherlayout,
der Zugang zum Programmiermodus und ein am echten Gerät erprobter Ablauf; ein Fehler dabei macht das Steuergerät
unbrauchbar. EDC17 und MEVD17 prüfen zusätzlich eine Signatur, dort genügen richtige Prüfsummen nicht. Zum Lesen und
Schreiben braucht es weiter ein dafür gebautes Flash-Werkzeug. Kennfeldsuche, Prüfsummen und Sperre sind an sechs echten
Dateien des verwandten EDC16C31 (M47TU) nachgeprüft, noch nicht an einem EDC16C1. Geflasht und gefahren ist noch keine
Datei aus der Werkstatt.

### Live Stage-Check (Testfahrt nach dem Flashen)

Prüft über das K+DCAN-Kabel, ob der Motor den Sollwerten der Stage folgt. Am Fahrzeug wird nur gelesen.

1. Zündung an, verbinden und im Leerlauf unter „Live-Daten“ nachsehen, ob die Werte plausibel sind.
2. Motor warm fahren, „Testfahrt starten“. TrackCore liest den Fehlerspeicher der DDE vorher,
   nach jeder Beschleunigung, sonst alle 15 Sekunden und am Ende. Unter Volllast nicht, das würde die Messung bremsen.
3. Zwei- bis dreimal im 3. oder 4. Gang Vollgas geben und einige Sekunden halten. Bei „Vom Gas gehen“ sofort abbrechen.
4. „Beenden und auswerten“: „Stage läuft sauber“, „Abweichung bei Ladedruck erkannt“, „Notlauf …“ oder ausdrücklich
   kein Urteil, wenn zu wenig Volllast gemessen wurde oder Werte fehlen. Messwerte (`.csv`) und Auswertung (`.txt`)
   landen in `Logs\`.

| Gemeldet wird | Grenze |
|---|---|
| Ladedruck wird nicht gehalten | 1 s lang mehr als 150 hPa bzw. 8 % unter Soll, nachdem der Lader Zeit zum Aufbau hatte |
| Überladung | 0,5 s lang mehr als 200 hPa über Soll |
| Raildruck bricht ein | 0,5 s lang mehr als 100 bar (Benziner 25 bar) bzw. 8 % unter Soll |
| Notlauf, Leistungsbegrenzung | 2 s Vollgas, aber der Ladedruck-Sollwert liegt weit unter der Serie |
| Fehlerspeicher | jeder neue oder wieder aktive Eintrag im Motorsteuergerät |
| Kühlmittel | Hinweis ab 105 °C, „sofort vom Gas“ ab 110 °C |
| Luftmasse | nur Hinweis, wenn sie 1,5 s lang mehr als 15 % unter Soll liegt |

Bewertet wird ab 70 % Fahrpedal, 35 % der Höchstdrehzahl und 70 °C Kühlmittel. Die Grenzen sind Faustwerte und ersetzen
keinen Leistungsprüfstand. Ohne Fahrzeug zeigt „Im Simulator ausprobieren“ denselben Ablauf.

Die Messwert-Kennungen der DDE 5.0 stammen aus veröffentlichten BMW-Diagnosebeschreibungen und sind **am Fahrzeug noch
nicht bestätigt**. Andere Fahrzeuge liefern über OBD oft keine Sollwerte; die Seite sagt dann, was nicht prüfbar ist.

> Nur auf der Rennstrecke oder abgesperrtem Gelände. Den Laptop bedient eine zweite Person.

### Automatische Erkennung

„Verbinden“ mit „Echtes Fahrzeug“ macht alles in einem Schritt:

1. Protokolle durchprobieren, die der angeschlossene Adapter kann: K-Line, D-CAN, TP2.0, UDS, ENET.
2. Fahrgestellnummer und Kennungen von Motorsteuergerät, Kombi und Karosserie lesen.
3. Marke, Baureihe, Motor und Baujahr daraus ableiten und einstellen.

VAG-Fahrgestellnummern enthalten Baureihe und Modelljahr. BMW-Nummern verraten das Modell nur über eine
Werkstabelle, die nicht frei verfügbar ist: Passen mehrere Modelle, fragt die App einmal nach und merkt sich
die Antwort für diese Fahrgestellnummer auf dem PC.

### Nur-Lesen-Schutz

Der Schalter steht gut sichtbar auf der Seite „Verbindung“ und in der Kopfzeile. Er ist bei jedem
Start **an** und nach dem Trennen vom Fahrzeug wieder an. Solange er an ist, lässt der Diagnose-Bus am
echten Fahrzeug nur diese Befehle auf die Leitung: Steuergeräte identifizieren (Bosch-Nummer,
Fahrgestellnummer), Live-Daten und Fehlerspeicher lesen. Alles andere wird abgewiesen, bevor ein Byte
gesendet ist. Ausschalten braucht eine Bestätigung und ermöglicht am Fahrzeug das Löschen des
Fehlerspeichers und die freigegebenen Stellglied-Tests. Codieren, Service-Schreibzugriffe und Flashen bleiben
auch dann gesperrt.

### Codierliste (Simulator)

Die Liste richtet sich nach der Baureihe: Zeigertest für F-, G- und neuere VAG-Fahrzeuge, Regenschließen,
Tränenwischen und Start-Stopp-Memory, wo es die Technik gibt. Für den E46 orientiert sie sich an dem, was
gängige Codier-Werkzeuge anbieten:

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

### Lichtspiel („BimmerLights“ und „VAG-Lichtspiel“, nur virtuell)

Eine frei programmierbare Lichtshow für Show- und Track-Fahrzeuge: Schritt-Sequenzer mit
Abblendlicht, Fernlicht, Standlichtringen, Blinkern links und rechts, Nebelscheinwerfern und
Rückleuchten, Takt 50–1000 ms, Wiederholen, Vorlagen (Begrüßung, Wechselblinken, Stroboskop,
Herzschlag Angel Eyes, Lauflicht, Finale; bei VAG Coming Home, Leaving Home, Abbiegelicht-Welle), Speichern und Laden als JSON. Die Show läuft live am 3D-Modell. Am echten
Fahrzeug wäre das ein Stellgliedtest (schreibend) – der Editor ist dort ausgeblendet.

### Test-Maps (nur Simulator)

| Test-Map | Ergebnis im Modell | Urteil |
|---|---|---|
| Original-Serie | 150 PS / 330 Nm | motorsicher (Referenz) |
| Claude Stage 1 | ca. 186 PS / 398 Nm | motorsicher |
| Tuner-Map Aggressiv / Stage 2 | ca. 208 PS / 432 Nm | an der Grenze (Drehmoment über 420 Nm, Kupplung/ZMS) |
| Überzüchtetes Test-File | über 240 PS, Lader/Injektoren/Kolben | Motorschaden, Datei gesperrt |

Werte für den E46 320cd. Die anderen Fahrzeuge haben eigene Test-Maps und Grenzen, die Benziner auch
eine Klopfregelung. Saugmotoren haben nur Serie und Stage 1:

| Fahrzeug | Serie | Stage 1 | Stage 2 (an der Grenze) |
|---|---|---|---|
| E46 330d | 205 PS / 408 Nm | 248 PS / 488 Nm | 269 PS / 542 Nm |
| E90 335i | 309 PS / 404 Nm | 343 PS / 448 Nm | 366 PS / 486 Nm |
| Golf 4 1.9 TDI ARL | 151 PS / 319 Nm | 181 PS / 373 Nm | 191 PS / 409 Nm |
| Golf 5 2.0 TDI BKD | 142 PS / 319 Nm | 173 PS / 384 Nm | 186 PS / 418 Nm |
| Golf 6 GTI CCZB | 215 PS / 285 Nm | 242 PS / 319 Nm | 254 PS / 341 Nm |

Die Werte stammen aus dem Motormodell des Simulators, nicht von einem echten Prüfstand. Die
Dateien liegen zusätzlich als .bin in `Dokumente\TrackCore\Maps`.

### Hardware-Setup (nur Simulator)

Für reine Rennstrecken- und Testfahrzeuge ohne Straßenzulassung rechnen Prüfstand und Performance-Timer
mit umgebauter Hardware: Downpipe mit Sportkat (bei DPF-Fahrzeugen ohne Filter), verschlossene
Abgasrückführung, entfernte Drallklappen und aufgehobene Vmax-Begrenzung. Das Modell ändert Abgasgegendruck,
Ansprechen des Laders, Abgastemperatur und Füllung. Werte mit Seriendatenstand:

| Fahrzeug | Leistung | 0–100 km/h | 100–200 km/h | Höchstgeschwindigkeit |
|---|---|---|---|---|
| E46 320cd | 150 → 154 PS | 9,6 → 9,2 s | 34,0 → 32,2 s | 222 → 224 km/h |
| E91 318d | 143 → 151 PS | 10,1 → 9,5 s | 45,2 → 39,3 s | 213 → 217 km/h |
| E92 335i | 309 → 317 PS | 6,1 → 6,0 s | 13,9 → 13,5 s | 250 (begrenzt) → 284 km/h |
| F06 640d | 313 → 338 PS | 6,0 → 5,7 s | 14,7 → 13,4 s | 250 (begrenzt) → 288 km/h |

Das Setup verändert **ausschließlich das Motormodell**. Es schreibt nichts in .bin-Dateien, unterdrückt keine
Fehlercodes, erreicht nie das echte Fahrzeug, und Messungen damit zählen nicht für die Freigabe eines Datenstands.

Adressen, Messwert-Positionen, Fehlercode-Zuordnung und Codier-Bits sind noch **nicht am
echten Fahrzeug bestätigt**. Die App kennzeichnet sie als „unbestätigt“. Wie man sie bestätigt,
steht in [docs/ARCHITEKTUR.md](docs/ARCHITEKTUR.md#11-erster-test-am-echten-auto).

## Kommandozeile

Ohne `--port` arbeitet die Kommandozeile immer mit dem Simulator.

```
dotnet run --project src/TrackCore.Cli -- fahrzeuge
dotnet run --project src/TrackCore.Cli -- scan --fahrzeug golf6-gti-cczb
dotnet run --project src/TrackCore.Cli -- live --scenario dyno --duration 20 --csv lauf.csv
dotnet run --project src/TrackCore.Cli -- fehler --defekt VntVacuumLeak
dotnet run --project src/TrackCore.Cli -- pruefstand --fahrzeug e90-335i --preset stage1
dotnet run --project src/TrackCore.Cli -- pruefstand --preset stage2 --export stage2.bin
dotnet run --project src/TrackCore.Cli -- pruefstand --bin stage2.bin
dotnet run --project src/TrackCore.Cli -- scan --port COM3 --trace scan.txt
```

## Tests

```
dotnet test TrackCore.slnx
```

541 Kern-Tests (Telegramme, alle Protokolle gegen nachgebildete Steuergeräte, automatische Erkennung,
Fahrzeugkatalog, Sicherheits-Policy, Motormodelle aller Fahrzeuge, Hardware-Setup, Fehlerspeicher,
Codierliste mit Wirkung, Lichtspiel, Service-Funktionen, Injektor-Abgleich, Performance-Timer, Bin-Prüfung,
Checksummen, Prüfstand, Test-Maps, Freigabeliste, Kennfeld-Werkstatt, Stage-Check, Werkstatt-Module) und 152 App-Tests (alle Seiten, Meldungen ohne Verrutschen, Unterbrechungen beim Scannen und Löschen, Start-Intro, zuklappbare Karten, Update-Knopf, Start mit jedem Fahrzeug
und mit beschädigten Einstellungen, Kabel-Assistent und
Nur-Lesen-Schutz, Fahrzeugauswahl, gesperrte Fahrzeuge,
Tacho-Tab nach vielen Wechseln, Fehler-Knöpfe bis zum Löschen, Prüfstand, Fahrzeugwechsel,
Service & Check, Lichtspiel am 3D-Modell, 3D-Renderer, .obj/.glb-Import, Kombi). Die UI-Tests
laufen ohne Bildschirm und erzeugen Screenshots (`TRACKCORE_SCREENSHOT_DIR`).

## Aufbau

```
src/TrackCore.Core          Fahrzeuge und Profile (JSON), Fehlercode-Wissen, Codier-Katalog,
                            Kennlinien, Lichtspiel, Service-Telegramme
src/TrackCore.Protocols     DS2, KWP2000, KWP2000*, KWP1281, D-CAN, ENET, TP2.0, UDS, DiagnosticBus mit Nur-Lese-Policy
src/TrackCore.Transport     Serielles K-Line-Kabel (FTDI), Port-Erkennung
src/TrackCore.Simulator     Virtuelle Fahrzeuge: Motormodelle, Steuergeräte, Karosserie, Service, Defekte
src/TrackCore.Diagnostics   Automatische Erkennung, Suche, Live-Daten, Fehlerspeicher, Codierung (Backup), Service, Injektor-Abgleich, CSV
src/TrackCore.Tuning        Simulator-.bin, Checksummen, Prüfstand, Performance-Timer, Schadensmodell, Freigabeliste
src/TrackCore.Cli           Kommandozeile „trackcore-cli“
src/TrackCore.App           Desktop-App „TrackCore“ (Avalonia), 3D-Software-Renderer, Import .glb/.obj
tests/                      xUnit-Tests (Kern + UI)
docs/ARCHITEKTUR.md         Architektur, Sicherheitskonzept, Protokolle, Phasen
tools/installer/            TrackCore-Setup.exe (Inno Setup)
tools/ci/                   Windows-Test: Setup, Start, Update-Knopf, Deinstallation
```
