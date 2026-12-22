# Prüft UPDATE.bat gegen das veröffentlichte Release: den Umstieg von Fluxbolt 0.6 und das normale Update.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Nur für den CI-Rechner: Der Test ersetzt die eingerichtete App.' }

$neu = 'C:\e46\app\TrackCore.exe'
$lokal = "$env:LOCALAPPDATA\TrackCore"
$altLokal = "$env:LOCALAPPDATA\Fluxbolt"
$daten = "$([Environment]::GetFolderPath('MyDocuments'))\Fluxbolt\Einstellungen\update-test.json"
$env:TRACKCORE_UPDATE_NOSTART = $env:FLUXBOLT_UPDATE_NOSTART = '1'

function Assert($condition, $text) { if (-not $condition) { throw "FEHLER: $text" } }
function Assert-New($file) { Assert ((Test-Path $file) -and (Get-FileHash $file).Hash -eq (Get-FileHash $neu).Hash) "$file ist nicht die neue Version" }
function Assert-Gone($path) { Assert (-not (Test-Path $path)) "$path ist noch da" }
function Set-Old($file) { New-Item (Split-Path $file) -ItemType Directory -Force | Out-Null; Set-Content $file 'alte Version' }
function Invoke-Update($folder, $vorher = 'ver>nul') {
    cmd /c "$vorher& cd /d `"$folder`" && call UPDATE.bat < nul"
    Assert ($LASTEXITCODE -eq 0) "UPDATE.bat in ${folder}: Code $LASTEXITCODE"
}

if (Test-Path $lokal) { Remove-Item $lokal -Recurse -Force }
New-Item (Split-Path $daten) -ItemType Directory -Force | Out-Null
Set-Content $daten '{"bleibt":true}'

# --- Umstieg wie auf dem PC eines Benutzers: Ordner und Installation von 0.6 mit dem UPDATE.bat von damals
$zip = 'C:\update-test\Fluxbolt für Jörg'
Set-Old "$zip\Fluxbolt.exe"
Set-Old "$altLokal\Fluxbolt.exe"
git -C C:\e46 fetch --quiet --depth 1 origin 2f9e04aa57634c032aa72dcf0ee41351cf58db21
git -C C:\e46 show 2f9e04a:UPDATE.bat | Set-Content "$zip\UPDATE.bat" -Encoding ascii
Assert ((Get-Content "$zip\UPDATE.bat" -Raw) -match 'Fluxbolt-win-x64\.zip') 'UPDATE.bat von 0.6 nicht gefunden'

# Wie beim Doppelklick: ohne die Module dieser PowerShell 7, mit denen der alte UPDATE.bat nicht entpacken kann
Invoke-Update $zip 'set PSModulePath='
Assert-New "$zip\Fluxbolt.exe"
Assert-New "$altLokal\Fluxbolt.exe"
Assert ((Get-Content "$zip\UPDATE.bat" -Raw) -match 'TrackCore-win-x64\.zip') 'Der alte Updater hat den neuen nicht mitgebracht'
'ok  Fluxbolt 0.6 lädt die neue Version'

Invoke-Update $zip
Assert-New "$zip\TrackCore.exe"
Assert-New "$lokal\TrackCore.exe"
Assert-Gone "$zip\Fluxbolt.exe"
Assert-Gone $altLokal
'ok  zweites Update schließt den Umstieg ab'

# --- Doppelklick auf UPDATE.bat im Ordner der alten Installation
Remove-Item $lokal -Recurse -Force
Set-Old "$altLokal\Fluxbolt.exe"
Copy-Item "$zip\UPDATE.bat", "$zip\Install-Desktop.bat" $altLokal
Invoke-Update $altLokal
Assert-New "$lokal\TrackCore.exe"
Assert-Gone $altLokal
'ok  alte Installation zieht als Ganzes um'

# --- Normales Update
Set-Old "$zip\TrackCore.exe"
Set-Old "$lokal\TrackCore.exe"
Remove-Item "$zip\LIESMICH.txt"
Invoke-Update $zip
Assert-New "$zip\TrackCore.exe"
Assert-New "$lokal\TrackCore.exe"
Assert (Test-Path "$zip\LIESMICH.txt") 'LIESMICH.txt fehlt'
Assert ((Get-Content $daten -Raw).Trim() -eq '{"bleibt":true}') 'Benutzerdaten verändert'
'ok  Update ersetzt nur Programmdateien'
