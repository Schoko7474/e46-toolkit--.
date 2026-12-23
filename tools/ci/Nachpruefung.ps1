# Einmalige Prüfung nach der Veröffentlichung, nicht für main. Ohne Anmeldung bei GitHub, wie auf dem Laptop des Benutzers.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Bilder = 'C:\windowstest'
$Version = '0.12.0'

# Hilfsfunktionen und Pfade aus dem Windows-Test übernehmen
$ast = [System.Management.Automation.Language.Parser]::ParseFile("$PWD\tools\ci\Windowstest.ps1", [ref]$null, [ref]$null)
foreach ($statement in $ast.EndBlock.Statements) {
    $text = $statement.Extent.Text
    if ($statement -is [System.Management.Automation.Language.FunctionDefinitionAst] -or $text -match '^(Add-Type|New-Item \$Bilder|\$(desktop|startmenue|docs|daten|lokal|exe|crashLog|alteDaten|altLokal|eintrag|shell) = )') { . ([scriptblock]::Create($text)) }
}

$laden = 'C:\laden'
New-Item $laden -ItemType Directory -Force | Out-Null
$seite = 'https://github.com/Schoko7474/e46-toolkit--./releases'
Invoke-WebRequest "$seite/download/v0.11.0/TrackCore-Setup.exe" -OutFile "$laden\Setup-0.11.0.exe"
Invoke-WebRequest "$seite/latest/download/TrackCore-Setup.exe" -OutFile "$laden\TrackCore-Setup.exe"
Invoke-WebRequest "$seite/latest/download/TrackCore-win-x64.zip" -OutFile "$laden\TrackCore-win-x64.zip"
Expand-Archive "$laden\TrackCore-win-x64.zip" "$laden\zip" -Force
$Neu = "$laden\zip\TrackCore.exe"
Assert ((Get-Item $Neu).VersionInfo.ProductVersion -like "$Version*") "Das neueste Release enthält $((Get-Item $Neu).VersionInfo.ProductVersion)"
"ok  geladen: Setup $((Get-Item "$laden\TrackCore-Setup.exe").Length) Byte, ZIP $((Get-Item "$laden\TrackCore-win-x64.zip").Length) Byte"

# Ausgangslage wie beim Benutzer: das echte 0.11.0 aus dem Release, eingerichtet und benutzt
Clear-Data
Invoke-Setup "$laden\Setup-0.11.0.exe" 'setup-0.11.0'
Get-Process TrackCore -ErrorAction SilentlyContinue | Stop-Process -Force
Assert ((Get-ItemProperty $eintrag).DisplayVersion -eq '0.11.0') 'Das echte 0.11.0 ist nicht installiert'
Save-File "$daten\Einstellungen\fahrzeug.json" '{"id":"e46-320cd","year":2004}'
Save-File "$daten\Codierung-Backups\codierung_1.json" '{"bleibt":true}'

# Der Klick im echten 0.11.0
$process = Invoke-Update $exe 'nach-1-update'
Assert-Same $exe $Neu
Assert (Find-Element $process Name "TrackCore ist jetzt auf Version $Version. Deine Daten sind unverändert.") 'Der Hinweis nach dem Update fehlt'
Assert ((Get-ItemProperty $eintrag).DisplayVersion -eq $Version) 'Installierte Apps zeigt noch die alte Version'
Assert ((Get-Content "$daten\Codierung-Backups\codierung_1.json" -Raw) -eq '{"bleibt":true}') 'Backup verändert'
Assert ((Get-Content "$daten\Einstellungen\fahrzeug.json" -Raw) -match 'e46-320cd') 'Fahrzeugwahl verändert'
Close-App $process 'update'
"ok  das echte 0.11.0 hat sich per Knopf auf $Version aktualisiert, Daten unverändert"

# Danach ist nichts mehr zu tun
Start-Process $exe
$process = Wait-App $exe
(Find-Element $process AutomationId 'UpdateButton').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
foreach ($i in 1..40) { Start-Sleep -Milliseconds 500; if ($hinweis = Find-Element $process Name "Du hast die neueste Version ($Version).") { break } }
Save-Screen 'nach-2-neueste-version'
Assert $hinweis "Kein Hinweis auf die neueste Version`n$(Get-Report)"
Close-App $process 'neueste-version'
'ok  Knopf danach: "Du hast die neueste Version"'

# Das Setup aus dem Release auf einem Rechner mit 0.11.0
Invoke-Setup "$laden\Setup-0.11.0.exe" 'setup-0.11.0-noch-einmal'
Get-Process TrackCore -ErrorAction SilentlyContinue | Stop-Process -Force
Invoke-Setup "$laden\TrackCore-Setup.exe" 'setup-0.12.0'
Get-Process TrackCore -ErrorAction SilentlyContinue | Stop-Process -Force
Assert-Same $exe $Neu
Test-Intro 'nach-3-intro'
'Nachprüfung bestanden.'
