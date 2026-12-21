# Änderungen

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
