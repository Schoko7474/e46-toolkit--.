# Änderungen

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
