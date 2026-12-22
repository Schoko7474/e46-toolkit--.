# Prüft das fertige Release-ZIP auf echtem Windows, bevor es veröffentlicht wird:
# einrichten mit Install-Desktop.bat, dann Fluxbolt.exe in den Ausgangslagen starten, an denen der Start schon
# einmal gescheitert ist. Jede Abweichung bricht den Build ab.
param(
    [Parameter(Mandatory)] [string] $Zip,
    [string] $Bilder = 'C:\starttest'
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Nur für den CI-Rechner: Der Test löscht Dokumente\Fluxbolt.' }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Fluxbolt -Name Win32 -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr SendMessageW(System.IntPtr window, uint message, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, int[] rect);'
New-Item $Bilder -ItemType Directory -Force | Out-Null

$docs = [Environment]::GetFolderPath('MyDocuments')
$daten = "$docs\Fluxbolt"
$lokal = "$env:LOCALAPPDATA\Fluxbolt"
$crashLog = "$daten\Logs\crash.log"

function Assert($condition, $text) { if (-not $condition) { throw "FEHLER: $text" } }

function Clear-Data {
    foreach ($path in $daten, "$lokal\Daten", "$lokal\Abgesichert", "$lokal\start.txt") {
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }
}

function Save-Data($file, $text) {
    New-Item (Split-Path "$daten\$file") -ItemType Directory -Force | Out-Null
    Set-Content "$daten\$file" $text -NoNewline
}

function Save-Screen($name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    [System.Drawing.Graphics]::FromImage($bitmap).CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save("$Bilder\$name.png")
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

function Get-Report {
    foreach ($log in $crashLog, "$daten\Logs\fluxbolt.log", "$lokal\Daten\Logs\crash.log") { if (Test-Path $log) { "--- $log"; Get-Content $log -Raw } }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-1) } -ErrorAction SilentlyContinue |
        Where-Object ProviderName -match 'NET Runtime|Application Error' | ForEach-Object { "--- $($_.ProviderName)"; $_.Message }
}

# Startet die App, wartet auf das Hauptfenster, lässt sie fünf Sekunden laufen und schließt sie wie ein Benutzer.
function Test-Start($name, $file = "$lokal\Fluxbolt.exe") {
    Start-Process $file
    $process = $null
    foreach ($i in 1..40) { if ($process = Get-Process Fluxbolt -ErrorAction SilentlyContinue | Select-Object -First 1) { break }; Start-Sleep -Milliseconds 250 }
    Assert $process "$name`: kein Prozess gestartet`n$(Get-Report)"
    $null = $process.Handle # hält den Rückgabewert fest
    Wait-Window $process 'Fluxbolt – Diagnose*'
    Start-Sleep 5
    $process.Refresh()
    Assert (-not $process.HasExited) "$name`: nach dem Öffnen abgestürzt`n$(Get-Report)"
    Assert $process.Responding "$name`: Fenster reagiert nicht"
    foreach ($size in 0, 1) {
        Assert ([Fluxbolt.Win32]::SendMessageW($process.MainWindowHandle, 0x7F, $size, 0) -ne 0) "$name`: Fenster ohne Symbol (Titelleiste/Taskleiste)"
    }
    # Titelleiste sichtbar (ein maximiertes Fenster ragt mit seinem Rahmen wenige Pixel über den Bildschirm)
    $rect = [int[]]::new(4); $null = [Fluxbolt.Win32]::GetWindowRect($process.MainWindowHandle, $rect)
    Assert ($rect[0] -ge -12 -and $rect[1] -ge -12) "$name`: Fenster ragt über den Bildschirmrand ($($rect -join ', '))"
    Save-Screen $name
    $null = $process.CloseMainWindow()
    Assert ($process.WaitForExit(15000)) "$name`: lässt sich nicht schließen"
    Assert ($process.ExitCode -eq 0) "$name`: Rückgabewert $($process.ExitCode)`n$(Get-Report)"
    Assert (-not (Test-Path $crashLog)) "$name`: Absturzprotokoll vorhanden`n$(Get-Report)"
    "ok  $name"
}

# --- Einrichten wie ein Benutzer: ZIP in einen Ordner mit Leerzeichen und Umlaut entpacken, Doppelklick
$ordner = 'C:\starttest-zip\Fluxbolt für Jörg'
Expand-Archive $Zip $ordner -Force
$env:FLUXBOLT_INSTALL_NOSTART = '1'
foreach ($lauf in 1..2) {
    cmd /c "`"$ordner\Install-Desktop.bat`" < nul"
    Assert ($LASTEXITCODE -eq 0) "Install-Desktop.bat, Lauf ${lauf}: Code $LASTEXITCODE"
}
foreach ($file in 'Fluxbolt.exe', 'UPDATE.bat', 'Install-Desktop.bat', 'LIESMICH.txt') { Assert (Test-Path "$lokal\$file") "$file fehlt in $lokal" }
Assert ((Get-FileHash "$lokal\Fluxbolt.exe").Hash -eq (Get-FileHash "$ordner\Fluxbolt.exe").Hash) 'Eingerichtete EXE weicht ab'
$shell = New-Object -ComObject WScript.Shell
$desktop = "$([Environment]::GetFolderPath('Desktop'))\Fluxbolt.lnk"
foreach ($link in $desktop, "$([Environment]::GetFolderPath('Programs'))\Fluxbolt.lnk") {
    Assert (Test-Path $link) "$link fehlt"
    $shortcut = $shell.CreateShortcut($link)
    Assert ($shortcut.TargetPath -eq "$lokal\Fluxbolt.exe") "$link zeigt auf $($shortcut.TargetPath)"
    Assert ($shortcut.IconLocation -eq "$lokal\Fluxbolt.exe,0") "$link hat das Symbol $($shortcut.IconLocation)"
}
'ok  eingerichtet, Verknüpfungen auf Desktop und im Startmenü'

# --- Fensterprogramm ohne Konsole: Subsystem 2 (GUI) im PE-Kopf
$bytes = [byte[]]::new(4096)
$stream = [IO.File]::OpenRead("$lokal\Fluxbolt.exe"); $null = $stream.Read($bytes, 0, $bytes.Length); $stream.Dispose()
Assert ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3C) + 0x5C) -eq 2) 'EXE öffnet ein Konsolenfenster (Subsystem ist nicht GUI)'
'ok  Fensterprogramm ohne Konsole'

# --- Startlagen
Clear-Data
Test-Start 'desktop-verknuepfung' $desktop
Assert (-not (Test-Path "$lokal\start.txt")) 'Startmerker nach erfolgreichem Start nicht entfernt'
Test-Start 'zweiter-start'

Clear-Data
Save-Data 'Einstellungen\fahrzeug.json' '{"id":"e46-325i","year":2003}'
Test-Start 'saugbenziner'

Clear-Data
Save-Data 'Einstellungen\fahrzeug.json' '{"id":"e90-335i","name":"BMW E90 335i"}'
Test-Start 'einstellungen-aus-0.4'

Clear-Data
Save-Data 'Einstellungen\fahrzeug.json' '{"id":"e46-320cd","year":null}'
Save-Data 'Einstellungen\tacho.json' '[null]'
Save-Data 'Pruefstand\freigaben.json' 'kaputt'
Test-Start 'beschaedigte-einstellungen'

Clear-Data
icacls $docs /deny "$($env:USERNAME):(OI)(CI)(W,AD,WD)" | Out-Null
try { Test-Start 'dokumente-gesperrt' } finally { icacls $docs /remove:d $env:USERNAME | Out-Null }
Assert (Test-Path "$lokal\Daten\Logs\fluxbolt.log") 'Ausweichordner wurde nicht benutzt'

Clear-Data
$version = (Get-Item "$lokal\Fluxbolt.exe").VersionInfo.FileVersion
Set-Content "$lokal\start.txt" "$version|grafikkarte|0" -NoNewline
Test-Start 'nach-grafikabsturz'
Assert ((Get-Content "$lokal\start.txt" -Raw) -like "$version|software|*") 'Nach einem abgebrochenen Start wurde nicht ohne Grafikkarte gezeichnet'

# --- Schutznetz: Ein Startfehler erscheint als Meldung und steht im Absturzprotokoll
Clear-Data
$process = Start-Process "$lokal\Fluxbolt.exe" '--absturztest' -PassThru
$null = $process.Handle
Wait-Window $process 'Fluxbolt – Fehler'
Save-Screen 'fehlermeldung'
$null = $process.CloseMainWindow()
Assert ($process.WaitForExit(10000)) 'Fehlermeldung lässt sich nicht schließen'
Assert ($process.ExitCode -eq 1) "Rückgabewert $($process.ExitCode) statt 1"
Assert ((Get-Content $crashLog -Raw) -match 'Absichtlicher Testfehler') 'crash.log ohne Ursache'
'ok  Fehlermeldung und crash.log'
Clear-Data
'Alle Starttests bestanden.'
