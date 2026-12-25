# Änderungen

## 0.12.2 – 2026-12-25: Fehler löschen ohne falsche Entwarnung

Aktualisieren: in TrackCore auf „Nach Updates suchen“ klicken. Neu installieren: `TrackCore-Setup.exe` unter *Releases*.

### Behoben
- **Keine falsche Entwarnung:** War nach dem Löschen die Zündung aus oder das Kabel ab, meldete TrackCore trotzdem „Kontroll-Scan ohne diese Fehler“. Jetzt steht dort „Kontrolle nicht möglich“ mit dem Namen des Steuergeräts. Antwortet kein einziges Steuergerät, steht oben auch nicht mehr „keine Fehler gespeichert“. Der Diagnosebericht zählt Fehler, die sich nicht mehr prüfen ließen, jetzt eigens auf.
- **Löschen unterbrochen:** Nach „Abbrechen“ oder einem gezogenen Kabel nennt TrackCore jedes Steuergerät, das schon gelöscht ist, und die Textdatei mit dem Stand davor. Auch im Diagnosebericht steht es. „Abbrechen“ lässt das laufende Steuergerät noch fertig werden und hält vor dem nächsten an.
- **Der wahre Grund:** Antwortete ein Steuergerät beim Löschen gar nicht, hieß es bisher, es habe abgelehnt. Jetzt steht der wirkliche Grund dabei.
- **Fehler aus dem Live Stage-Check:** Hatte beim Fahrzeugscan kein Steuergerät geantwortet, verschwand ein danach gelesener Motorfehler beim nächsten Seitenwechsel wieder. Er bleibt jetzt stehen.
- **Ein Code, zwei Einträge:** Manche VW- und Audi-Steuergeräte melden denselben Code einmal als vorhanden und einmal als gespeichert. TrackCore zeigte dafür zweimal dieselbe Karte. Jetzt hat jeder Eintrag seine eigene, und im Bericht steht der vorhandene.
- **Offene Löschfrage:** Ein neuer Scan schließt sie, denn sie nannte noch die Fehler von vorher.
- **Seitenwechsel während des Scans:** Wer zurückkam, sah den vorigen Scan statt des laufenden.
- Der Hinweis zum Nur-Lesen-Schutz verlangte noch „Erst Fehler sichern“. Das erledigt TrackCore seit 0.12.0 selbst vor jedem Löschen.

### Grenzen
- Nach „Abbrechen“ wartet TrackCore noch auf das laufende Steuergerät. Antwortet es nicht, dauert das einige Sekunden.

Getestet: 541 Kern-Tests, 152 UI-Tests.

## 0.12.1 – 2026-12-25: Meldungen verschieben nichts mehr

Aktualisieren: in TrackCore auf „Nach Updates suchen“ klicken. Neu installieren: `TrackCore-Setup.exe` unter *Releases*.

### Behoben
- **Knöpfe bleiben unter dem Mauszeiger:** Erschien oder verschwand eine Meldung, rutschte bisher die ganze Seite, und ein schneller Klick traf den falschen Knopf. Meldungen und Rückfragen stehen jetzt auf allen Seiten am unteren Rand, der Inhalt darüber bewegt sich nicht mehr. Bestätigen musst du dieselben Schritte wie vorher.
- **Doppelklick bestätigt nichts:** Erscheint eine Rückfrage unter dem Mauszeiger, löst der zweite Klick eines Doppelklicks sie nicht aus.
- **Scan-Knöpfe stehen fest:** Nach einem Fahrzeugscan rückte „Alle Fehler löschen …“ genau an die Stelle von „Abbrechen“. Jetzt sind „Abbrechen“, „Bericht öffnen“ und „Ordner öffnen“ immer zu sehen und nur gesperrt, solange es nichts abzubrechen oder zu öffnen gibt. Auch die Kacheln der Steuergeräte wachsen beim Scan nicht mehr.
- **Kleines Fenster:** Meldungen im Log-Viewer waren dort vom Diagramm verdeckt.
- Der Hinweis des Fehlersimulators verschwindet mit dem nächsten Scan, der Hinweis zum NCS-Auszug mit der nächsten Meldung der Codierung.

### Geändert
- Hinweise des Fensters, etwa zum Update, stehen jetzt unten über der Statuszeile statt unter der Kopfzeile.
- Meldungen sind für Screenreader als Statusmeldung gekennzeichnet.

### Grenzen
- Die erste Meldung nach dem Öffnen einer Seite liest ein Screenreader unter Windows eventuell nicht von selbst vor. Erreichbar ist sie immer.

Getestet: 541 Kern-Tests, 141 UI-Tests.

## 0.12.0 – 2026-12-23: Start mit Blitz, aufgeräumtes Menü und zuklappbare Karten

Aktualisieren: in TrackCore auf „Nach Updates suchen“ klicken. Neu installieren: `TrackCore-Setup.exe` unter *Releases*.

### Neu
- **Start-Intro:** Ein Blitz schlägt mit Donner ein, daraus leuchtet das TrackCore-Logo auf, darunter erscheint der Name. Nach rund zweieinhalb Sekunden öffnet sich das Hauptfenster. Stumm schaltest du den Start über das Zahnrad oben rechts mit „Start-Sound“.
- **Eine Seite „Diagnose & Fehlerspeicher“** statt drei: oben der Komplett-Fahrzeugscan mit den Kacheln aller Steuergeräte und „Alle Fehler löschen“, darunter nur die Fehler, die wirklich gespeichert sind. Jeder Fehler öffnet dort seine geführte Fehlersuche. Bewertungen und Notizen bleiben bei einem neuen Scan erhalten.
- **Alles zuklappbar:** Ein Klick auf die Überschrift klappt eine Karte zu, „Alle zuklappen“ oben rechts die ganze Seite. Springt TrackCore zu einem Test oder Fehler, klappt die passende Karte von selbst auf.
- **Injektor-Abschaltung gesichert:** Der Zylinder-Selektivtest zeigt eine Warnung und gibt die Zylinder-Knöpfe erst nach fünf Klicks auf den Sicherheits-Schalter frei. Wer die Seite verlässt, sperrt ihn wieder.

### Geändert
- „Tacho & Fahrpedal“ steht nur noch im Menü, solange der Simulator läuft. Am echten Fahrzeug zeigen die „Live-Daten“ dieselben Messwerte.
- Der Kasten „Kabel, Schalter und Stecker“ ist weg. Den passenden Hinweis zum gewählten Fahrzeug gibt die Seite „Verbindung“.
- Vor dem Löschen fragt TrackCore einmal nach statt zweimal und sichert die Fehler vorher immer in einer Textdatei.
- TrackCore rechnet das 3D-Modell beim Start nebenher. Das Hauptfenster wartet nicht mehr darauf.

### Grenzen
- Die Injektor-Abschaltung bleibt am echten Fahrzeug ganz gesperrt, weil kein Telegramm dafür belegt ist. Die Freigabe mit fünf Klicks wirkt im Simulator.
- Nach einem Neustart sind alle Karten wieder aufgeklappt.

Getestet: 541 Kern-Tests, 129 UI-Tests, dazu Setup, Start mit Intro, Update-Knopf und Deinstallation auf Windows in der CI.

## 0.11.0 – 2026-12-23: Setup, Update-Knopf und LED-Schalter

Download: `TrackCore-Setup.exe` unter *Releases*, doppelklicken, *Installieren*, *Fertigstellen*. Eine vorhandene Einrichtung
löst das Setup ab, deine Daten in `Dokumente\TrackCore` bleiben.

### Neu
- **TrackCore-Setup.exe:** Installiert TrackCore wie jedes Windows-Programm, ohne Administratorrechte und Konsolenfenster. Danach gibt es ein Symbol auf dem Desktop und eines im Startmenü, entfernt wird es über die Windows-Einstellungen.
- **„Nach Updates suchen“** oben in der App: Ein Klick sucht die neueste Version auf GitHub, lädt und prüft sie, tauscht das Programm unsichtbar aus und startet es neu. Klappt etwas nicht, läuft die bisherige Version weiter, und der Grund steht oben im Fenster.
- **LED-Rückleuchten (LSZ):** Acht Schalter für die Kalt- und Warmüberwachung von Rückfahrscheinwerfer, Bremslicht, Standlicht/Rücklicht und Kennzeichenlicht (`KALTUEBERWACHUNG_RFS`, `WARMUEBERWACHUNG_RFS` …). Mit „LED-Rückleuchten nachgerüstet“ zeigt das virtuelle Auto das Flackern und was die Schalter bewirken.
- **Für das echte Auto:** TrackCore überträgt diese Schalter in die Datei `FSW_PSW.TRC` von NCS Expert und speichert sie als `FSW_PSW.MAN` zum Codieren.
- Der Fehlerspeicher hat jetzt den Knopf „Geführte Fehlersuche“.

### Geändert
- Projektordner, Lösung, Namespaces und Release-Dateien heißen einheitlich TrackCore.
- Lehnt ein VW-Steuergerät mit KWP1281 das Lesen des Fehlerspeichers ab, meldet TrackCore das jetzt als Lesefehler statt „keine Fehler“.
- `START.bat`, `UPDATE.bat`, `Install-Desktop.bat` und `Fluxbolt-win-x64.zip` entfallen. Ein vorhandenes `UPDATE.bat` aus 0.7 bis 0.10 bringt eine Kopie aus dem ZIP noch auf den neuesten Stand, danach übernimmt der Knopf in der App. In einem Git-Ordner endet es mit einer Fehlermeldung: Dort bitte das Setup nehmen.

### Grenzen
- TrackCore codiert das LSZ im echten Auto nicht selbst. Der Weg über NCS Expert ist noch an keiner Datei aus einem Fahrzeug erprobt.
- Für den Rückfahrscheinwerfer nennt die BMW-Diagnosebeschreibung des E46-LSZ (ab 09/2001) keinen eigenen Ausgang. Flackert er weiter, liegt es eher an der LED, der Masse oder dem Rückfahrlichtschalter.
- Setup und Programm sind nicht signiert. Windows fragt beim ersten Start des Setups deshalb nach.

Getestet: 541 Kern-Tests, 120 UI-Tests, dazu Setup, Start, Update-Knopf und Deinstallation auf Windows in der CI.

## 0.10.0 – 2026-12-23: Werkstatt-Module

Download: `TrackCore-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken;
eine vorhandene Installation aktualisiert `UPDATE.bat`.

### Neu
- **Komplett-Fahrzeugscan:** Ein Klick fragt alle Steuergeräte nacheinander ab. Kacheln zeigen mit Farbe und Text, ob ein Gerät fehlerfrei ist, Fehler gespeichert hat oder nicht antwortet. „Alle Fehlerspeicher löschen“ scannt danach von selbst noch einmal und nennt Fehler, die sofort wieder da sind.
- **DSC, Airbag und Automatikgetriebe** sind jetzt bei allen Fahrzeugen dabei.
- **Stellglieder & Adaptionen:** Kühlerlüfter, Vorförderpumpe, Ladedrucksteller, AGR, Zylinder-Selektivtest mit Vergleich und Zeigertest; Lernwerte für LMM, Ladedruck, Raildruck, Drosselklappe/AGR, Getriebe und Lenkwinkel zurücksetzen.
- **Geführte Fehlersuche:** Prüfplan je Fehlercode mit Live-Werten, Sprung zu Stellglied-Test, Log und Adaption, Bewertung und Notiz je Schritt.
- **Log-Viewer:** Messfahrten öffnen, bis zu acht Kurven übereinanderlegen, zoomen und ablesen. Verschiedene Einheiten teilen sich eine Prozentachse, Soll und Ist derselben Größe immer denselben Maßstab.
- **Diagnosebericht** als PDF (mit dem vorhandenen Edge oder Chrome gedruckt) und HTML in `Dokumente\TrackCore\Berichte`: Fahrzeug, FIN, Kilometerstand, Steuergeräte, gefundene und gelöschte Fehler, Prüfungen, Batterie, Wartung und Gebrauchtwagen-Check.
- **Kabel, Schalter und Stecker:** Hinweise für K-Line, D-CAN, ENET und die drei VAG-Leitungen direkt auf der Scan-Seite.

### Geändert
- Ohne Nur-Lesen-Schutz sind am Fahrzeug neben dem Löschen auch dokumentierte Stellglied-Tests möglich.

### Grenzen
- Am echten Fahrzeug ist nur freigegeben, was für das Steuergerät dokumentiert ist: vier Stellglieder bei BMW-Dieseln mit DDE 5 bis 7, ein Lernwert bei DDE 6 und die Stellglieddiagnose bei VW mit KWP1281. Alles andere ist mit Grund und Handprüfung gesperrt.
- An einem echten Fahrzeug ist noch keine dieser Funktionen bestätigt.

Getestet: 535 Kern-Tests, 116 UI-Tests und der Starttest auf Windows in der CI.

## 0.9.0 – 2026-12-23: Stage 1 und 2 auf dem eigenen Original

Download: `TrackCore-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken;
eine vorhandene Installation aktualisiert `UPDATE.bat`.

### Neu
- **Tuning-Stufen in der Kennfeld-Werkstatt (E46 320cd, M47TU mit EDC16C1):** „TrackCore Stage 1“ (ca. 185 PS / 400 Nm) und „Stage 2 Sport“ (ca. 205 PS / 435 Nm, nur mit verstärkter Kupplung) werden auf deine ausgelesene Original-`.bin` angewendet. Verändert werden nur Werte in erkannten Kennfeldern: Ladedruck-Sollwert, Drehmomentbegrenzer, Fahrerwunsch und bei Stage 2 der Raildruck. Softwarestand, Kennungen und Wegfahrsperren-Daten bleiben Byte für Byte gleich. Fehlt ein Kennfeld oder ist das Original schon verändert, entsteht keine Datei.
- **Motorschutz-Sperre:** Dateien über den Grenzen für Ladedruck, Raildruck, Drehmomentbegrenzer oder Abgastemperatur lassen sich nicht mehr exportieren, auch nicht über „Prüfsummen korrigieren“. Beim M47TU gilt das auch für alles, was sich nicht prüfen lässt. Das Motorschaden-Profil des Prüfstands bleibt damit im Simulator. Weniger schwere Punkte sind vor dem Export zu bestätigen.
- **Abgastemperatur im Motorschutz-Check:** Das Prüfstandsmodell schätzt sie aus den geänderten Kennfeldern (nur M47TU).
- **Export „Für MPPS V18“** mit Checkliste neben dem Knopf und im Prüfbericht: Ladegerät mit mindestens 13,0 V, Zündung Stufe 2, zweites Backup.
- **Bosch-Blocksummen:** Die Prüfsummen der EDC16-Blöcke werden erkannt und neu gerechnet. Stimmen sie schon im Original nicht, warnt die Werkstatt vor einer bearbeiteten oder unvollständigen Datei.
- **Live Stage-Check** (bisher „Stage-Check“): liest den Fehlerspeicher der DDE jetzt auch während der Fahrt, nach jeder Beschleunigung und sonst alle 15 Sekunden, und schlägt bei einem neuen Eintrag sofort Alarm. Soll/Ist, Luftmasse und Kühlmittel sind grün, solange sie im Rahmen liegen.
- Die EDC16C1-Adressliste liegt als `.csv` in `Dokumente\TrackCore\Maps`.

### Geändert
- Die EDC16C1-Vorlage schreibt einem Kennfeld nur noch dann einen Zweck zu, wenn mehrere passende dicht beieinander liegen. Einzelne Treffer heißen „Zweck offen“. Neu ist die Ladedruck-Obergrenze über dem Luftdruck.
- Kennfelder, die in einer eigenen `.xdf` oder `.csv` fehlen, prüft TrackCore beim 320cd trotzdem mit.
- Simulator-Dateien, verschlüsselte Dateien, eine andere Softwarenummer und ein fremdes Steuergerät sperren den Export, statt nur zu warnen.

### Grenzen
- PS und Nm stammen aus dem Prüfstandsmodell. Rauchbegrenzung und Ladedruck-Obergrenze bleiben Serie, am Fahrzeug kann deshalb weniger ankommen.
- Suche, Prüfsummen und Sperre sind an sechs echten Dateien eines verwandten Steuergeräts geprüft (EDC16C31, M47TU), aber noch an keiner EDC16C1-Datei. Gefundene Adressen bleiben „vermutet“.
- Mit MPPS geschrieben und am echten 320cd gefahren wurde noch nichts davon.

Getestet: 505 Kern-Tests, 111 UI-Tests und der Starttest auf Windows in der CI.

## 0.8.0 – 2026-12-22: Vom Kennfeld bis zur Testfahrt

Download: `TrackCore-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken;
eine vorhandene Installation aktualisiert `UPDATE.bat`.

### Neu
- **Kennfeld-Werkstatt, EDC16C1-Vorlage:** Beim E46 320cd ist die Definition schon gewählt. Sie sucht Ladedruck, Raildruck, Fahrerwunsch und Drehmomentbegrenzer in deinem Original, damit der Motorschutz-Check ohne `.xdf` arbeitet. Gefundene Adressen heißen „vermutet“ und lassen sich als `.csv` speichern.
- **Kennfeld-Werkstatt, Schritt 4 „Fertige Flash-Datei exportieren“:** legt die Datei mit neu gerechneten Prüfsummen und Prüfbericht in `Dokumente\TrackCore\ReadyToFlash` ab. Das Original wird beim Laden schreibgeschützt nach `Dokumente\TrackCore\Backups` kopiert (der alte Ordner `Original-Dateien` wird umbenannt).
- **Stage-Check** (Gruppe „Tuning“): Testfahrt nach dem Flashen mit Soll gegen Ist bei Ladedruck, Raildruck und Luftmasse, dazu Einspritzmenge und Kühlmittel. Warnt sofort, wenn der Lader den Druck nicht hält, der Raildruck einbricht oder das Steuergerät in den Notlauf geht. Am Ende steht ein klares Urteil, Messwerte und Auswertung liegen in `Dokumente\TrackCore\Logs`. Auch im Simulator.
- **Echte Live-Werte der DDE 5.0:** Kennungen und Umrechnung stammen jetzt aus veröffentlichten BMW-Diagnosebeschreibungen statt aus Platzhaltern. Dazu spricht TrackCore KWP2000*, das BMW-eigene Format der E46-Steuergeräte.

### Geändert
- Der Nur-Lesen-Schutz lässt zusätzlich `2C 10` durch, die BMW-Abfrage für Messwerte. Alle anderen Varianten dieses Dienstes bleiben gesperrt.
- Batteriespannung und Zylinderwerte der DDE gibt es beim E46 320cd nur noch im Simulator, weil ihre Kennung je nach DDE-Variante verschieden ist.

### Behoben
- Simulator: Nach einem Volllastlauf blieb beim Aufstellen der Ladedruck stehen, das Steuergerät meldete dann Überladung.

### Grenzen
- Auslesen und Schreiben des Steuergeräts bleibt Sache deines Flash-Kabels und seines Programms.
- Lässt sich das Prüfsummen-Verfahren am Original nicht nachweisen, steht `PRUEFSUMME-OFFEN` im Dateinamen. Dann muss das Flash-Programm die Prüfsummen korrigieren.
- Vorlage und Export sind mit nachgebauten Dateien getestet, die Live-Werte gegen ein nachgebildetes Steuergerät. Am echten 320cd ist beides noch nicht bestätigt. Vor der ersten Testfahrt die Werte im Leerlauf ansehen.

Getestet: 478 Kern-Tests, 108 UI-Tests und der Starttest auf Windows in der CI.

## 0.7.0 – 2026-12-22: Fluxbolt heißt jetzt TrackCore

Download: `TrackCore-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken.
**Vorhandene Installation:** `UPDATE.bat` zweimal doppelklicken. Der erste Lauf holt die neue Version noch unter dem
alten Dateinamen, der zweite ersetzt Programmdateien und Verknüpfungen.

### Neu
- **Neuer Name:** TrackCore mit dem Untertitel „Diagnose · Codierung · Prüfstand & Kennfeld-Werkstatt“ in Fenster, Titelleiste, Skripten, Release und Doku. Die Programmdatei heißt `TrackCore.exe`, das Protokoll `trackcore.log`.
- **Neues Logo:** dunkler Sechskant mit Tacho-Ring und leuchtendem Blitz, als Vektorgrafik in der Kopfzeile und als Windows-Symbol in zehn Größen von 16 bis 256 Pixel. Kleine Größen haben eine eigene, vereinfachte Zeichnung.
- **Daten kommen mit:** Der erste Start übernimmt `Dokumente\Fluxbolt` nach `Dokumente\TrackCore` – Einstellungen, Protokolle, Backups, Maps und alles andere – und meldet das oben im Fenster. Gibt es den neuen Ordner schon oder ist eine Datei geöffnet, werden fehlende Dateien kopiert, und der alte Ordner bleibt stehen. Überschrieben oder gelöscht wird nichts. Dasselbe gilt für den Ausweichordner `%LOCALAPPDATA%\Fluxbolt\Daten`.
- **`Install-Desktop.bat` löst die alte Installation ab:** Programmdateien in `%LOCALAPPDATA%\Fluxbolt` und die Verknüpfungen „Fluxbolt“ verschwinden, Daten dort bleiben.

### Gut zu wissen
- Hast du Fluxbolt.exe beim „Überwachten Ordnerzugriff“ von Windows zugelassen, braucht TrackCore.exe dieselbe Freigabe. TrackCore sagt das beim Start.
- Aus `FLUXBOLT_GITHUB_TOKEN` wird `TRACKCORE_GITHUB_TOKEN`. `UPDATE.bat` nimmt den alten Namen weiter an.
- Repository und Projektdateien (`E46Toolkit.slnx`, `E46.*`) heißen unverändert.

Getestet: 428 Kern-Tests, 100 UI-Tests, der Starttest und der Umstieg von Fluxbolt 0.6 auf Windows in der CI.

## 0.6.0 – 2026-12-22

Download: `Fluxbolt-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken;
einen vorhandenen Ordner aktualisiert `UPDATE.bat`.

### Neu
- **Fahrzeugauswahl in neuer Reihenfolge:** Marke → Baujahr → Baureihe → Modell/Motor. Nach dem Baujahr erscheinen nur Baureihen und Motoren, die es in diesem Jahr gab. Beim Motor stehen Motorcode, Hubraum, PS und Nm.
- **501 statt 233 Modelle.** Neu bei BMW: 1er (E81/E82/E87/E88, F20/F21), E93, F34, 6er (E63/E64, F12/F13), X3 (E83, F25) und X5 (E53, E70, F15), dazu viele weitere Motoren in den vorhandenen Baureihen.
- **Tuning für alle BMW E- und F-Baureihen:** Prüfstand, Test-Maps und Performance-Timer gibt es jetzt für jedes dieser Modelle, mit errechnetem Motormodell. Die neun bisherigen Fahrzeuge behalten ihre abgestimmten Modelle.
- **Kennfeld-Werkstatt für echte .bin-Dateien** (ersetzt den Platzhalter „ECU-Flasher“): Original und eigene Datei vergleichen, geänderte Kennfelder mit Adresse, Hex-Vergleich nebeneinander, Motorschutz-Check für Ladedruck, Raildruck und Begrenzer, Prüfsummen prüfen, korrigieren und speichern. Definitionen als `.xdf` oder `.csv`. Kein Kennfeldinhalt wird gesperrt.

### Grenzen
- **Auslesen und Schreiben über OBD ist nicht eingebaut.** Dafür fehlen je Steuergerät ein bestätigtes Speicherlayout, der Zugang zum Programmiermodus und ein erprobter Ablauf. EDC17 und MEVD17 prüfen zusätzlich eine Signatur des Herstellers. Zum Lesen und Schreiben braucht es weiter ein Flash-Werkzeug.
- Prüfsummen korrigiert Fluxbolt nur, wenn sich das Verfahren am Original nachrechnen lässt.
- Der Motorschutz-Check braucht eine Definition mit Adressen. Ohne sie steht dort „nicht prüfbar“.
- Die Werkstatt ist mit nachgebauten Dateien getestet, noch nicht mit einem echten Datenstand.
- V8- und V10-Motoren sowie die M2/M3/M4 der F-Baureihen fehlen. Leistungsdaten und Bauzeiten stammen aus allgemeinem Wissen, einzelne Werte können abweichen.

Getestet: 428 Kern-Tests, 94 UI-Tests und der Starttest auf Windows in der CI.

## 0.5.1 – 2026-12-22

Download: `Fluxbolt-win-x64.zip` unter *Releases*. ZIP entpacken und `Install-Desktop.bat` doppelklicken;
einen vorhandenen Ordner aktualisiert `UPDATE.bat`.

### Behoben: Fluxbolt schloss sich oder startete nicht
- **Alle Saugbenziner** (z. B. E36/E46 316i bis 330i, M3): Die App beendete sich, sobald man so ein Fahrzeug wählte. Die Seite „Fehlerspeicher“ suchte einen Ladedruckfehler, den es ohne Turbolader nicht gibt.
- **Gesperrter Dokumente-Ordner** (überwachter Ordnerzugriff von Windows, OneDrive, fehlende Rechte): Der Start brach ohne Meldung und ohne Protokoll ab. Jetzt speichert Fluxbolt in `%LOCALAPPDATA%\Fluxbolt\Daten` und zeigt oben im Fenster, warum.
- **Beschädigte Einstellungen** (Fahrzeugwahl, Tacho-Belegung, Freigabeliste) verhindern den Start nicht mehr. Eine beschädigte Freigabeliste bleibt als `freigaben.defekt.json` erhalten.
- **Fahrzeugwechsel oder Trennen**, während eine Seite noch liest, beendete die App.
- Auf kleinen oder stark skalierten Bildschirmen öffnet das Fenster maximiert, statt über den Rand zu ragen.

### Neu
- **Schutznetz:** Jeder Fehler, der die App beendet, steht in `Dokumente\Fluxbolt\Logs\crash.log` und erscheint als Windows-Meldung. Fehler bei der Bedienung beenden die App nicht mehr, sie meldet sie oben im Fenster.
- **Abgesicherter Start:** Lassen sich die Einstellungen gar nicht laden, startet Fluxbolt mit Standardwerten. Bricht ein Start schon vor dem Fenster ab (z. B. im Grafiktreiber), zeichnet der nächste ohne Grafikkarte.
- **`Install-Desktop.bat`** richtet Fluxbolt in `%LOCALAPPDATA%\Fluxbolt` ein und legt „Fluxbolt“ mit Blitz-Logo auf den Desktop und ins Startmenü, ohne Administratorrechte. `UPDATE.bat` aktualisiert diese Kopie mit.
- **Starttest auf Windows:** Der Build richtet das fertige ZIP ein und startet `Fluxbolt.exe` in sieben Ausgangslagen. Scheitert ein Start, wird nichts veröffentlicht.

Getestet: 369 Kern-Tests, 92 UI-Tests und der Starttest auf Windows in der CI.

## 0.5.0 – 2026-12-22

Download: `Fluxbolt-win-x64.zip` unter *Releases*. ZIP entpacken und `Fluxbolt.exe` starten;
einen vorhandenen Ordner aktualisiert `UPDATE.bat`.

### Neu
- **Fahrzeugauswahl in Stufen:** Marke → Baureihe → Modell → Baujahr. 233 Modelle von BMW, VW, Audi, Seat und Škoda, vom E36 und Corrado bis zu G20, Golf 7.5 und A4 B9.
- **Tuning nur für freigegebene Fahrzeuge:** Prüfstand und Performance-Timer gibt es für E46 320cd (Baujahr 2004), E46 330d, E91 318d, E90/E92 335i, F06 640d, Golf 4 1.9 TDI, Golf 5 2.0 TDI und Golf 6 GTI. Alle anderen Fahrzeuge zeigen dort: „Für dieses Fahrzeugprofil sind nur Diagnose, Codierung & Service hinterlegt“.
- **Verbinden erkennt das Fahrzeug:** Ein Klick probiert die Protokolle durch, liest Fahrgestellnummer und Steuergeräte und stellt Marke, Baureihe, Motor und Baujahr ein. Passen bei BMW mehrere Modelle, fragt die App einmal nach und merkt sich die Antwort auf dem PC.
- **Neue Protokolle zum Lesen:** D-CAN (BMW E9x, E60, F-Serie), ENET (BMW F- und G-Serie), TP2.0 und UDS (VAG) und KWP1281 (ältere VAG). Für VAG über CAN ist ein CAN-Adapter mit SLCAN-Befehlssatz nötig, das K+DCAN-Kabel kann das nicht.
- **Hardware-Assistent:** prüft den Latenz-Timer (1 ms), zeigt die Schalterstellung (Pin 7+8 oder D-CAN) je Fahrzeug und warnt, wenn der Adapter nicht zum Fahrzeug passt.
- **Hardware-Setup im Simulator:** Downpipe mit Sportkat, verschlossenes AGR, entfernte Drallklappen und aufgehobene Vmax-Begrenzung für reine Rennstrecken- und Testfahrzeuge. Wirkt auf Abgasgegendruck, Ansprechen des Laders, Abgastemperatur, Leistungskurve und Zeiten. Dazu zeigt der Prüfstand den Abgasgegendruck und die gerechnete Höchstgeschwindigkeit.
- **Codierliste je Baureihe:** neu sind Zeigertest, Regenschließen, Tränenwischen und Start-Stopp-Memory, wo es die Technik gibt.
- **VAG-Lichtspiel** mit Coming Home, Leaving Home und Abbiegelicht-Welle.

### Behoben
- **Blinker im 3D-Modell:** Das Scheinwerferglas ragte über den Blinker. Er sitzt jetzt links wie rechts frei an der Fahrzeugecke.
- Aufklappfenster benutzen dieselbe Schrift wie die restliche App.

### Grenzen
- **Am echten Fahrzeug liest Fluxbolt nur:** Kennungen, Fahrgestellnummer, Fehlerspeicher und Live-Daten, soweit das Steuergerät antwortet. Löschen geht nur mit Bestätigung. Codieren, Service zurücksetzen, Batterie registrieren und DPF-Regeneration laufen weiter nur im Simulator.
- Alle Verbindungen sind mit nachgebildeten Steuergeräten getestet, noch nicht an einem Auto. Vor allem die Adressen der VAG-Steuergeräte sind unbestätigt.
- Die Kommandozeile liest am Kabel weiterhin nur die E46-Diesel über K-Line.
- Leistungsdaten der Fahrzeuge ohne Tuning-Freigabe sind Katalogwerte für das Motormodell, keine Messungen.

### Sicherheit
Das Hardware-Setup verändert nur das Motormodell: keine .bin-Dateien, keine unterdrückten Fehlercodes, keine Wirkung am echten Fahrzeug, keine Freigabe eines Datenstands. Es gibt weiterhin keine Wegfahrsperren- und keine Abgas-Abschaltfunktionen für echte Steuergeräte. Nur für Test-, Show- und Trackfahrzeuge auf abgesperrtem Gelände.

Getestet: 368 Kern-Tests und 60 UI-Tests, Windows-Build in der CI.

## 0.4.0 – 2026-12-22

Download: `Fluxbolt-win-x64.zip` unter *Releases*. ZIP entpacken und `Fluxbolt.exe` starten;
einen vorhandenen Ordner aktualisiert `UPDATE.bat`.

### Behoben
- **Linker Blinker im 3D-Modell** leuchtet und blinkt jetzt wie der rechte.
- **E46 320cd** steht überall mit Baujahr 2004.
- **Tacho-Layout je Fahrzeug:** Jedes Fahrzeug außer dem E46 320cd speichert sein Layout jetzt in einer eigenen Datei. Ein eigenes Layout für E91 oder F06 muss einmal neu eingerichtet werden.

### Neu
- **Fünf Fahrzeuge** im Simulator: BMW E46 330d (M57TU, 204 PS), BMW E90 335i (N54, 306 PS), VW Golf 4 1.9 TDI (ARL, 150 PS), VW Golf 5 2.0 TDI (BKD, 140 PS) und VW Golf 6 GTI (CCZB, 211 PS). Jedes hat ein eigenes Motormodell, Steuergeräte, Kennlinien, Test-Maps, Defekte mit Reparaturhilfe und ein eigenes Kombi. Die Benziner haben λ, Zündwinkel und Klopfregelung, die Pumpe-Düse-Motoren Schaltzeiten je Zylinder.
- **Performance-Timer:** 0–100, 80–120, 100–200 km/h und Viertelmeile auf der virtuellen Straße, mit Kurve und Vergleich zum Serienstand.
- **Injektor-Abgleich** unter „Service & Check“: Mengenkorrektur und Laufruhe je Zylinder als Balken, mit Warnung vor verschlissenen Injektoren.
- **Kabel-Assistent** auf der Seite „Verbindung“: erkennt das FTDI-Kabel, prüft den Latenz-Timer (16 ms auf 1 ms, mit Anleitung) und zeigt die Schalterstellung am Kabel für jedes Fahrzeug.
- **Nur-Lesen-Schutz:** Schalter für die Verbindung mit dem echten Fahrzeug, bei jedem Start an. Er lässt nur Identifikation, Live-Daten und Fehlerspeicher-Lesen durch und sperrt alles andere, bevor ein Byte gesendet wird.
- **Raw-Trace mit einem Klick** nach `Dokumente\Fluxbolt\Traces`. Der bisherige Ordner `Mitschnitte` wird umbenannt, die Dateien bleiben erhalten.
- **Kommandozeile:** `fahrzeuge` listet alle Fahrzeuge, `--fahrzeug` wählt eines aus.

### Grenzen
- Am echten Fahrzeug laufen nur E46 320cd und E46 330d über K-Line, nur lesend. Alle anderen Fahrzeuge laufen nur im Simulator: Dem Golf 4 fehlt der 5-Baud-Aufbau (KWP1281), den übrigen die Diagnose über CAN.
- Die Verbindung zum echten Fahrzeug ist mit nachgebildeten Kabeln getestet, noch nicht an einem Auto. Adressen, Messwerte und die Grenzen beim Injektor-Abgleich sind deshalb unbestätigt.
- Das 3D-Modell ist bei allen Fahrzeugen das E46 Coupé.

### Sicherheit (unverändert)
Codieren, Service-Funktionen, DPF-Regeneration und Lichtspiel laufen nur im Simulator. EWS/CAS und die VW-Wegfahrsperre werden nur für Kilometerstand und FIN gelesen. Es gibt keine Wegfahrsperren- und keine Abgas-Abschaltfunktionen (kein AGR-, DPF- oder Drallklappen-Off, kein Ausblenden von Fehlercodes). Nur für Test-, Show- und Trackfahrzeuge auf abgesperrtem Gelände.

Getestet: 281 Kern-Tests und 56 UI-Tests, Windows-Build in der CI.

## 0.3.0 – 2026-12-21

Download: `Fluxbolt-win-x64.zip` unter *Releases*. ZIP entpacken und `Fluxbolt.exe` starten;
einen vorhandenen Ordner aktualisiert `UPDATE.bat`.

### Behoben
- **Tab „Tacho & Fahrpedal“ fror ein:** Beim Verlassen schrieben die versteckten Anzeige-Auswahllisten `null` in die Anzeigen, das nächste Öffnen warf einen Fehler und der Tab blieb hängen. Die Listen entstehen jetzt nur im Bearbeiten-Modus, Fehler beim Seitenwechsel landen im Protokoll. Ein Test wechselt mehrfach zwischen dem Tacho und allen anderen Seiten hin und her.
- **Ruckeln in Tacho und 3D:** Der 3D-Renderer rechnet parallel und nie mehr auf dem UI-Thread. Die Bilder laufen im Bildschirmtakt mit Doppelpuffer und dynamischer Auflösung (Ziel rund 60 Bilder/s), in Ruhe folgt ein scharfes Standbild. Rundinstrumente und Kombi zeichnen ihr Zifferblatt nur einmal, die Zeiger laufen weich nach.

### Neu
- **Drei Fahrzeuge** in der Kopfzeile und im Simulator: E46 320cd (M47TU, 150 PS / 330 Nm), E91 318d (N47, 143 PS / 300 Nm, DPF) und F06 640d Gran Coupé (N57Z Biturbo, 313 PS / 630 Nm, DPF). Jedes hat eigene Steuergeräte, Kennlinien, Test-Maps, Prüfstandsgrenzen und ein eigenes Kombi.
- **Service & Check:**
  - Gebrauchtwagen-Check: liest Kilometerstand und FIN aus Kombi, LSZ/FRM, EWS/CAS, DDE und Getriebe und meldet Abweichungen. Mit Testfällen wie zurückgedrehtem Tacho oder getauschtem Steuergerät.
  - Service zurücksetzen: SIA beim E46, CBS beim E91 und F06.
  - Batterie registrieren: Kapazität und Bauart wählen, mit IBS beim E91 und F06.
  - DPF: Ruß, Asche und Differenzdruck anzeigen, Zwangsregeneration mit geprüften Vorbedingungen (unter anderem Kühlmittel über 75 °C).
- **Codierliste mit 42 Funktionen** in GM5, LSZ, Kombi, IHKA und PDC, gruppiert und durchsuchbar. Beispiele: Tagfahrlicht und US-Standlicht, Heimleuchten, Komfortöffnen und -schließen, Spiegel anklappen, Blinkerquittierung, Tippblinken, digitale Geschwindigkeit, Sitzheizungs-Memory. Jede Funktion wirkt am virtuellen Auto.
- **Lichtspiel-Editor (Show-Modus):** Ein Schritt-Sequenzer steuert Abblendlicht, Fernlicht, Standlichtringe, Blinker, Nebelscheinwerfer und Rückleuchten. Einstellbar sind Takt und Wiederholen, dazu gibt es sechs Vorlagen und Speichern/Laden. Die Show läuft live am 3D-Modell, nur am virtuellen Fahrzeug.

### Überarbeitet
- **Design:** dunkle Motorsport-Oberfläche mit Karten, Schrift Barlow, Navigation in Gruppen und Fahrzeugauswahl im Kopfbereich.
- **Codierung & Fahrzeug:** Die Seite zeigt nur noch Fahrzeug und Codierungen, „Fehler auslösen“ steht jetzt im Fehlerspeicher. Die Vorschau lässt sich mit Splitter und −/+ in der Größe ändern und per Knopf zwischen 3D-Fahrzeug und Kombiinstrument umschalten.
- **3D:**
  - Das E46 Coupé ist neu modelliert: Proportionen, Doppelscheinwerfer mit Standlichtringen, Nieren, Stoßfänger mit Nebelscheinwerfern, Hofmeister-Knick, L-Rückleuchten und Felgen.
  - Die Prüfstandshalle hat Hallenlicht, gerändelte Doppel-Scheitelrollen, ein Kühlluftgebläse, Spanngurte, Stahlstützen und einen glänzenden Boden, in dem sich das Auto spiegelt.
  - Die Straße hat Bankette, eine Schutzplanke, mehr Bäume und einen Waldrand. Die Bewegung läuft gleichmäßig.

### Sicherheit (unverändert)
Am echten Fahrzeug ist Fluxbolt nur lesend. Fehlerspeicher löschen braucht eine Bestätigung je Vorgang. Codieren, Service-Funktionen, DPF-Regeneration und Lichtspiel laufen nur im Simulator. EWS/CAS wird nur für Kilometerstand und FIN gelesen. Es gibt keine Wegfahrsperren- und keine Abgas-Abschaltfunktionen. Nur für Test-, Show- und Trackfahrzeuge auf abgesperrtem Gelände.

Getestet: 184 Kern-Tests und 29 UI-Tests, Windows-Build in der CI.
