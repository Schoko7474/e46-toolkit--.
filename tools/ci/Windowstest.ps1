# Prüft auf echtem Windows, was gleich veröffentlicht wird: Setup, Programmstart in den Ausgangslagen, an denen er schon
# einmal gescheitert ist, Update-Knopf und Deinstallation. Jede Abweichung bricht den Build ab.
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Setup = 'TrackCore-Setup.exe',
    [string] $Zip = 'TrackCore-win-x64.zip',
    [string] $Neu = 'app\TrackCore.exe',
    [string] $Alt = 'alt\TrackCore.exe', # Version 0.0.1, sucht Updates auf diesem Rechner statt bei GitHub
    [string] $Bilder = 'C:\windowstest'
)

$ErrorActionPreference = 'Stop'
$Setup, $Zip, $Neu, $Alt = $Setup, $Zip, $Neu, $Alt | ForEach-Object { (Resolve-Path $_).Path }
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Nur für den CI-Rechner: Der Test löscht Dokumente\TrackCore.' }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace TrackCore -Name Win32 -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr SendMessageW(System.IntPtr window, uint message, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, int[] rect);'
New-Item $Bilder -ItemType Directory -Force | Out-Null
Register-CimIndicationEvent -ClassName Win32_ProcessStartTrace -SourceIdentifier Programmstart # Auswertung am Ende: keine Konsole

$desktop = [Environment]::GetFolderPath('Desktop')
$startmenue = [Environment]::GetFolderPath('Programs')
$docs = [Environment]::GetFolderPath('MyDocuments')
$daten = "$docs\TrackCore"
$lokal = "$env:LOCALAPPDATA\TrackCore"
$exe = "$lokal\TrackCore.exe"
$crashLog = "$daten\Logs\crash.log"
$alteDaten = "$docs\Fluxbolt" # Name bis Version 0.6
$altLokal = "$env:LOCALAPPDATA\Fluxbolt"
$eintrag = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{5E98510A-0FF8-4A6D-ADF5-08218460C50E}_is1'
$shell = New-Object -ComObject WScript.Shell

function Assert($condition, $text) { if (-not $condition) { throw "FEHLER: $text" } }

function Assert-Same($file, $expected) { Assert ((Get-FileHash $file).Hash -eq (Get-FileHash $expected).Hash) "$file ist nicht $expected" }

function Clear-Data {
    foreach ($path in $daten, $alteDaten, $altLokal, "$lokal\Daten", "$lokal\Abgesichert", "$lokal\start.txt") {
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }
}

function Save-File($path, $text) {
    New-Item (Split-Path $path) -ItemType Directory -Force | Out-Null
    Set-Content $path $text -NoNewline
}

function Save-Link($path, $target) { $link = $shell.CreateShortcut($path); $link.TargetPath = $target; $link.Save() }

function Get-Screen {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    [System.Drawing.Graphics]::FromImage($bitmap).CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap
}

function Save-Screen($name) { (Get-Screen).Save("$Bilder\$name.png") }

function Get-Report {
    foreach ($log in $crashLog, "$daten\Logs\trackcore.log", "$lokal\Daten\Logs\crash.log") { if (Test-Path $log) { "--- $log"; Get-Content $log -Raw } }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-1) } -ErrorAction SilentlyContinue |
        Where-Object ProviderName -match 'NET Runtime|Application Error' | ForEach-Object { "--- $($_.ProviderName)"; $_.Message }
}

function Wait-Window($process, $title) {
    foreach ($i in 1..60) {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
        if ($process.HasExited) { throw "FEHLER: beendet mit Code 0x$('{0:X8}' -f $process.ExitCode)`n$(Get-Report)" }
        if ($process.MainWindowTitle) { break }
    }
    Assert ($process.MainWindowTitle -like $title) "Fenster '$($process.MainWindowTitle)' statt '$title'`n$(Get-Report)"
}

# Wartet auf das Programm an genau diesem Ort (der Update-Helfer heißt auch TrackCore.exe) und sein Hauptfenster.
function Wait-App($file) {
    $process = $null
    foreach ($i in 1..120) {
        if ($process = Get-Process TrackCore -ErrorAction SilentlyContinue | Where-Object Path -eq $file | Select-Object -First 1) { break }
        Start-Sleep -Milliseconds 250
    }
    Assert $process "Kein Prozess $file`n$(Get-Report)"
    $null = $process.Handle # hält den Rückgabewert fest
    Wait-Window $process 'TrackCore – Diagnose*'
    Start-Sleep 5
    $process
}

function Close-App($process, $name) {
    $null = $process.CloseMainWindow()
    Assert ($process.WaitForExit(15000)) "$name`: lässt sich nicht schließen"
    Assert ($process.ExitCode -eq 0) "$name`: Rückgabewert $($process.ExitCode)`n$(Get-Report)"
    Assert (-not (Test-Path $crashLog)) "$name`: Absturzprotokoll vorhanden`n$(Get-Report)"
}

# Startet die App, wartet auf das Hauptfenster, lässt sie fünf Sekunden laufen und schließt sie wie ein Benutzer.
function Test-Start($name, $start = $exe, $file = $exe) {
    Start-Process $start
    $process = Wait-App $file
    $process.Refresh()
    Assert (-not $process.HasExited) "$name`: nach dem Öffnen abgestürzt`n$(Get-Report)"
    Assert $process.Responding "$name`: Fenster reagiert nicht"
    foreach ($size in 0, 1) {
        Assert ([TrackCore.Win32]::SendMessageW($process.MainWindowHandle, 0x7F, $size, 0) -ne 0) "$name`: Fenster ohne Symbol (Titelleiste/Taskleiste)"
    }
    # Titelleiste sichtbar (ein maximiertes Fenster ragt mit seinem Rahmen wenige Pixel über den Bildschirm)
    $rect = [int[]]::new(4); $null = [TrackCore.Win32]::GetWindowRect($process.MainWindowHandle, $rect)
    Assert ($rect[0] -ge -12 -and $rect[1] -ge -12) "$name`: Fenster ragt über den Bildschirmrand ($($rect -join ', '))"
    Save-Screen $name
    Close-App $process $name
    "ok  $name"
}

# Startet die App und filmt den Bildschirm: erst dunkel, dann ein einziger Lichtblitz. Steht das Logo, öffnet sich dahinter
# das Hauptfenster.
function Test-Intro($name) {
    $uhr = [System.Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process $exe -PassThru
    $film = do {
        $bild = Get-Screen
        $klein = [System.Drawing.Bitmap]::new($bild, 8, 6)
        $licht = foreach ($x in 0..7) { foreach ($y in 0..5) { $klein.GetPixel($x, $y).GetBrightness() } }
        $process.Refresh()
        [pscustomobject]@{ Zeit = $uhr.Elapsed.TotalSeconds; Licht = ($licht | Measure-Object -Average).Average; Bild = $bild }
    } until ($process.MainWindowTitle -like 'TrackCore – Diagnose*' -or $uhr.Elapsed.TotalSeconds -gt 30)

    $verlauf = ($film | ForEach-Object { '{0:0.00}:{1:0.00}' -f $_.Zeit, $_.Licht }) -join ' '
    $dunkel = $film | Where-Object Licht -LT 0.15 | Select-Object -First 1
    $blitz = $film | Where-Object Zeit -GE $dunkel.Zeit | Sort-Object Licht | Select-Object -Last 1
    $blitz.Bild.Save("$Bilder\$name-blitz.png")
    $film[-2].Bild.Save("$Bilder\$name-logo.png")
    Assert ($blitz.Licht -gt 0.35) "$name`: kein Lichtblitz ($verlauf)"
    Assert (-not ($film | Where-Object { $_.Zeit -gt $blitz.Zeit + 0.4 -and $_.Licht -gt 0.3 })) "$name`: mehr als ein Lichtblitz ($verlauf)"
    $danach = $film[-1].Zeit - $blitz.Zeit
    Assert ($danach -gt 0.9 -and $danach -lt 6) "$name`: Hauptfenster $danach s nach dem Blitz ($verlauf)"
    $film.Bild | ForEach-Object Dispose
    Close-App (Wait-App $exe) $name
    'ok  {0}: Blitz nach {1:0.0} s, Hauptfenster {2:0.0} s später, {3} Bilder' -f $name, $blitz.Zeit, $danach, $film.Count
}

function Invoke-Setup($file, $log) {
    $process = Start-Process $file "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$Bilder\$log.log`"" -PassThru -Wait
    Assert ($process.ExitCode -eq 0) "${file}: Code $($process.ExitCode)`n$(Get-Content "$Bilder\$log.log" -Raw)"
}

# Bedienelement in irgendeinem Fenster des Prozesses (null = nicht da)
function Find-Element($process, $property, $value) {
    $eigene = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $gesucht = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::"${property}Property", $value)
    foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $eigene)) {
        if ($found = $window.FindFirst('Descendants', $gesucht)) { return $found }
    }
}

# --- Kein Konsolenfenster: Subsystem 2 (GUI) im PE-Kopf
foreach ($file in $Setup, $Neu) {
    $bytes = [byte[]]::new(4096)
    $stream = [IO.File]::OpenRead($file); $null = $stream.Read($bytes, 0, $bytes.Length); $stream.Dispose()
    Assert ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3C) + 0x5C) -eq 2) "$file öffnet ein Konsolenfenster (Subsystem ist nicht GUI)"
}
'ok  Setup und Programm ohne Konsole'

# --- Installieren über Fluxbolt 0.6 und TrackCore 0.10, beide mit den .bat-Dateien von damals eingerichtet
foreach ($folder in $altLokal, $lokal) {
    Save-File "$folder\Daten\Logs\alt.log" 'altes Protokoll' # Ausweichordner bei gesperrtem „Dokumente“
    foreach ($file in 'UPDATE.bat', 'Install-Desktop.bat', 'LIESMICH.txt') { Save-File "$folder\$file" 'alt' }
}
Save-File "$altLokal\Fluxbolt.exe" 'alt'
Save-File $exe 'alt'
foreach ($folder in $desktop, $startmenue) {
    Save-Link "$folder\Fluxbolt.lnk" "$altLokal\Fluxbolt.exe"
    Save-Link "$folder\TrackCore.lnk" $exe
}
$fremd = "$desktop\Mein Fluxbolt-Ordner.lnk"
Save-Link $fremd $docs

foreach ($lauf in 1, 2) { Invoke-Setup $Setup "setup-$lauf" }
Assert-Same $exe $Neu
Assert (Test-Path $fremd) 'Eine fremde Verknüpfung wurde gelöscht'
Remove-Item $fremd
foreach ($folder in $desktop, $startmenue) {
    $links = @(Get-ChildItem $folder -Filter *.lnk -Recurse | Where-Object Name -match 'TrackCore|Fluxbolt')
    Assert ($links.Count -eq 1 -and $links[0].Name -eq 'TrackCore.lnk') "In $folder liegen: $($links.Name -join ', ')"
    Assert ($shell.CreateShortcut($links[0].FullName).TargetPath -eq $exe) "$($links[0].FullName) zeigt nicht auf $exe"
}
$reste = @(Get-ChildItem $lokal, $altLokal -File -Recurse | Where-Object Name -match '\.bat$|LIESMICH|Fluxbolt')
Assert ($reste.Count -eq 0) "Übrig geblieben: $($reste.FullName -join ', ')"
foreach ($folder in $altLokal, $lokal) { Assert (Test-Path "$folder\Daten\Logs\alt.log") "Daten in $folder wurden gelöscht" }
Assert ((Get-ItemProperty $eintrag).DisplayVersion -eq $Version) "Installierte Apps zeigt Version $((Get-ItemProperty $eintrag).DisplayVersion)"
'ok  installiert: ein Symbol auf dem Desktop, eines im Startmenü, Daten unberührt'

# --- Setup mit Fenster, wie beim Doppelklick: zwei Klicks, dann läuft TrackCore
Clear-Data
Start-Process $Setup
foreach ($name in 'Installieren', 'Fertigstellen') {
    $knopf = $null
    foreach ($i in 1..120) {
        Start-Sleep -Milliseconds 500
        $assistent = Get-Process TrackCore-Setup.tmp -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($assistent -and ($knopf = Find-Element $assistent Name $name)) { break }
    }
    Save-Screen "setup-$name"
    Assert $knopf "Im Setup fehlt der Knopf „$name“"
    $null = [TrackCore.Win32]::SendMessageW($knopf.Current.NativeWindowHandle, 0xF5, 0, 0) # BM_CLICK
}
Close-App (Wait-App $exe) 'start-aus-dem-setup'
'ok  Setup mit Fenster: „Installieren“, „Fertigstellen“, TrackCore läuft'

# --- Startlagen
Clear-Data
Test-Start 'desktop-verknuepfung' "$desktop\TrackCore.lnk"
Assert (-not (Test-Path "$lokal\start.txt")) 'Startmerker nach erfolgreichem Start nicht entfernt'
Test-Start 'zweiter-start'

# Umstieg: Einstellungen, Protokolle und Backups aus Dokumente\Fluxbolt
function Save-OldData {
    Save-File "$alteDaten\Einstellungen\fahrzeug.json" '{"id":"e90-335i","year":2008}'
    Save-File "$alteDaten\Logs\fluxbolt.log" 'altes Protokoll'
    Save-File "$alteDaten\Codierung-Backups\codierung_alt.json" '{"alt":true}'
}
function Assert-Taken($name) {
    Assert ((Get-Content "$daten\Einstellungen\fahrzeug.json" -Raw) -match 'e90-335i') "$name`: Fahrzeugwahl nicht übernommen"
    Assert ((Get-Content "$daten\Logs\fluxbolt.log" -Raw) -eq 'altes Protokoll') "$name`: Protokoll nicht übernommen"
    Assert ((Get-Content "$daten\Codierung-Backups\codierung_alt.json" -Raw) -eq '{"alt":true}') "$name`: Backup nicht übernommen"
}
Clear-Data
Save-OldData
Test-Start 'daten-aus-fluxbolt'
Assert-Taken 'daten-aus-fluxbolt'
Assert (-not (Test-Path $alteDaten)) 'Der alte Datenordner wurde nicht umbenannt'

# Ein anderes Programm hält eine Datei offen: Umbenennen geht nicht, also kopieren
Clear-Data
Save-OldData
$offen = [IO.File]::Open("$alteDaten\Logs\fluxbolt.log", 'Open', 'Read', 'Read')
try { Test-Start 'daten-aus-fluxbolt-geoeffnet' } finally { $offen.Dispose() }
Assert-Taken 'daten-aus-fluxbolt-geoeffnet'
Assert (Test-Path "$alteDaten\Codierung-Backups\codierung_alt.json") 'Der alte Ordner sollte als Sicherung bleiben'

Clear-Data
Save-File "$daten\Einstellungen\fahrzeug.json" '{"id":"e46-325i","year":2003}'
Test-Start 'saugbenziner'

Clear-Data
Save-File "$daten\Einstellungen\fahrzeug.json" '{"id":"e90-335i","name":"BMW E90 335i"}'
Test-Start 'einstellungen-aus-0.4'

Clear-Data
Save-File "$daten\Einstellungen\fahrzeug.json" '{"id":"e46-320cd","year":null}'
Save-File "$daten\Einstellungen\tacho.json" '[null]'
Save-File "$daten\Pruefstand\freigaben.json" 'kaputt'
Test-Start 'beschaedigte-einstellungen'

Clear-Data
icacls $docs /deny "$($env:USERNAME):(OI)(CI)(W,AD,WD)" | Out-Null
try { Test-Start 'dokumente-gesperrt' } finally { icacls $docs /remove:d $env:USERNAME | Out-Null }
Assert (Test-Path "$lokal\Daten\Logs\trackcore.log") 'Ausweichordner wurde nicht benutzt'

Clear-Data
$datei = (Get-Item $exe).VersionInfo.FileVersion
Set-Content "$lokal\start.txt" "$datei|grafikkarte|0" -NoNewline
Test-Start 'nach-grafikabsturz'
Assert ((Get-Content "$lokal\start.txt" -Raw) -like "$datei|software|*") 'Nach einem abgebrochenen Start wurde nicht ohne Grafikkarte gezeichnet'

# --- Start-Intro, mit Grafikschnittstelle und ohne
Clear-Data
Test-Intro 'intro'
Set-Content "$lokal\start.txt" "$datei|grafikkarte|0" -NoNewline
Test-Intro 'intro-ohne-grafikkarte'

# --- Setup, während TrackCore läuft
Clear-Data
Start-Process $exe
$process = Wait-App $exe
Invoke-Setup $Setup 'setup-waehrend-trackcore-laeuft'
Assert $process.HasExited 'Das Setup hat das laufende TrackCore nicht beendet'
Assert-Same $exe $Neu
'ok  Setup beendet das laufende Programm und ersetzt es'

# --- Update-Knopf. Statt GitHub antwortet ein Server auf diesem Rechner.
$quelle = 'C:\update-quelle'
New-Item $quelle -ItemType Directory -Force | Out-Null
Copy-Item $Zip $quelle
@{
    tag_name = "v$Version"
    assets   = @(@{
            name                 = 'TrackCore-win-x64.zip'
            size                 = (Get-Item $Zip).Length
            digest               = "sha256:$((Get-FileHash $Zip).Hash.ToLowerInvariant())"
            browser_download_url = 'http://127.0.0.1:8123/TrackCore-win-x64.zip'
        })
} | ConvertTo-Json -Depth 3 | Set-Content "$quelle\latest.json"

# Drückt in der alten Version den Knopf und gibt das Programm zurück, das danach von selbst läuft.
function Invoke-Update($file, $name) {
    Start-Process $file
    $process = Wait-App $file
    $button = Find-Element $process AutomationId 'UpdateButton'
    Assert $button 'Der Update-Knopf ist nicht zu finden'
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
    Save-Screen "$name-laedt"
    Assert ($process.WaitForExit(120000)) "$name`: Die alte Version hat sich nicht beendet`n$(Get-Report)"
    $process = Wait-App $file
    Save-Screen $name
    $process
}

$server = Start-Process python "-m http.server 8123 --bind 127.0.0.1 --directory $quelle" -PassThru -WindowStyle Hidden
try {
    $eigene = [ordered]@{
        "$daten\Einstellungen\fahrzeug.json"         = '{"id":"e46-320cd","year":2004}'
        "$daten\Codierung-Backups\codierung_1.json"  = '{"bleibt":true}'
        "$daten\Maps\eigene.bin"                     = 'eigene Datei'
    }
    foreach ($path in $eigene.Keys) { Save-File $path $eigene[$path] }

    # Installierte Kopie
    Copy-Item $Alt $exe -Force
    Set-ItemProperty $eintrag DisplayVersion '0.0.1'
    $process = Invoke-Update $exe 'update'
    Assert-Same $exe $Neu
    Assert (Find-Element $process Name "TrackCore ist jetzt auf Version $Version. Deine Daten sind unverändert.") 'Der Hinweis nach dem Update fehlt'
    Assert ((Get-ItemProperty $eintrag).DisplayVersion -eq $Version) 'Installierte Apps zeigt noch die alte Version'
    foreach ($path in $eigene.Keys) { Assert ((Get-Content $path -Raw) -eq $eigene[$path]) "$path wurde verändert" }
    Assert (-not (Test-Path "$lokal\Update")) 'Der Download-Ordner ist noch da'
    foreach ($rest in "$exe.alt", "$exe.neu") { Assert (-not (Test-Path $rest)) "$rest ist noch da" }
    Close-App $process 'update'
    'ok  Update-Knopf: neue Version läuft, Daten unverändert'

    # Kopie aus dem ZIP in einem Ordner mit Leerzeichen und Umlaut, die Programmdatei ist gesperrt:
    # Die alte Version muss wieder starten und es sagen.
    $ordner = 'C:\zip-test\TrackCore für Jörg'
    Expand-Archive $Zip $ordner -Force
    Assert-Same "$ordner\TrackCore.exe" $Neu
    Copy-Item $Alt "$ordner\TrackCore.exe" -Force
    $gesperrt = [IO.File]::Open("$ordner\TrackCore.exe", 'Open', 'Read', 'Read')
    try { $process = Invoke-Update "$ordner\TrackCore.exe" 'update-gescheitert' } finally { $gesperrt.Dispose() }
    Assert-Same "$ordner\TrackCore.exe" $Alt
    Assert ((Get-Content "$daten\Logs\trackcore.log" -Raw) -match 'austauschen') 'Der Grund steht nicht im Protokoll'
    Close-App $process 'update-gescheitert'
    'ok  gescheitertes Update: Die alte Version läuft weiter'

    # Nach dem Entsperren klappt derselbe Klick auch dort.
    $process = Invoke-Update "$ordner\TrackCore.exe" 'update-zip-ordner'
    Assert-Same "$ordner\TrackCore.exe" $Neu
    Close-App $process 'update-zip-ordner'
    'ok  Update-Knopf in einer Kopie ohne Installation'
}
finally {
    Stop-Process -Id $server.Id
}

# --- Schutznetz: Ein Startfehler erscheint als Meldung und steht im Absturzprotokoll
Clear-Data
$process = Start-Process $exe '--absturztest' -PassThru
$null = $process.Handle
Wait-Window $process 'TrackCore – Fehler'
Save-Screen 'fehlermeldung'
$null = $process.CloseMainWindow()
Assert ($process.WaitForExit(10000)) 'Fehlermeldung lässt sich nicht schließen'
Assert ($process.ExitCode -eq 1) "Rückgabewert $($process.ExitCode) statt 1"
Assert ((Get-Content $crashLog -Raw) -match 'Absichtlicher Testfehler') 'crash.log ohne Ursache'
'ok  Fehlermeldung und crash.log'

# --- Deinstallieren: Programm und Symbole weg, Daten bleiben
Clear-Data
$bleibt = "$daten\Einstellungen\fahrzeug.json", "$lokal\Daten\Logs\alt.log"
foreach ($path in $bleibt) { Save-File $path 'bleibt' }
Invoke-Setup "$lokal\unins000.exe" 'deinstallation'
foreach ($i in 1..60) { if (-not (Test-Path "$lokal\unins000.exe")) { break }; Start-Sleep -Milliseconds 500 }
foreach ($path in $exe, "$lokal\unins000.exe", "$desktop\TrackCore.lnk", "$startmenue\TrackCore.lnk", $eintrag) { Assert (-not (Test-Path $path)) "$path ist noch da" }
foreach ($path in $bleibt) { Assert (Test-Path $path) "$path wurde gelöscht" }
'ok  deinstalliert, Daten behalten'
Clear-Data

# --- Kein Konsolenfenster: Weder Setup noch TrackCore noch deren Kinder haben eine Konsole gestartet
$unsere = [System.Collections.Generic.HashSet[uint32]]::new()
$konsolen = foreach ($start in Get-Event -SourceIdentifier Programmstart | ForEach-Object { $_.SourceEventArgs.NewEvent }) {
    if ($start.ProcessName -match '^(TrackCore|unins000)' -or $unsere.Contains($start.ParentProcessID)) {
        $null = $unsere.Add($start.ProcessID)
        if ($start.ProcessName -match '^(conhost|cmd|powershell|pwsh|OpenConsole|WindowsTerminal)') { $start.ProcessName }
    }
    else { $null = $unsere.Remove($start.ProcessID) } # Windows vergibt Nummern erneut
}
Assert ($unsere.Count -ge 20) "Nur $($unsere.Count) eigene Programmstarts aufgezeichnet"
Assert (-not $konsolen) "Konsole gestartet: $($konsolen -join ', ')"
"ok  kein Konsolenfenster bei $($unsere.Count) Programmstarts"
'Alle Windows-Tests bestanden.'
