# Einmalige Prüfung, nicht für main: die neuen Seiten auf echtem Windows bedienen, wie es ein Benutzer täte.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Bilder = 'C:\windowstest'

# Hilfsfunktionen und Pfade aus dem Windows-Test übernehmen
$ast = [System.Management.Automation.Language.Parser]::ParseFile("$PWD\tools\ci\Windowstest.ps1", [ref]$null, [ref]$null)
foreach ($statement in $ast.EndBlock.Statements) {
    $text = $statement.Extent.Text
    if ($statement -is [System.Management.Automation.Language.FunctionDefinitionAst] -or $text -match '^(Add-Type|New-Item \$Bilder|\$(desktop|startmenue|docs|daten|lokal|exe|crashLog|alteDaten|altLokal|eintrag|shell) = )') { . ([scriptblock]::Create($text)) }
}
$exe = (Resolve-Path 'app\TrackCore.exe').Path

function Wait-Element($name, $seconds = 20) {
    foreach ($i in 1..($seconds * 4)) {
        if (($element = Find-Element $process Name $name) -and $element.Current.IsEnabled) { return $element }
        Start-Sleep -Milliseconds 250
    }
    Save-Screen 'rundgang-fehler'
    throw "FEHLER: '$name' ist nicht da oder nicht bedienbar`n$(Get-Report)"
}

function Click($name) {
    (Wait-Element $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}

function Open-Page($title) {
    $element = Wait-Element $title
    while ($element.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) {
        $element = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($element)
        Assert $element "'$title' steht nicht im Menü"
    }
    $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 1
}

function Get-Texts {
    $eigene = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $eigene)) {
        $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }
    }
}

Clear-Data
Start-Process $exe
$process = Wait-App $exe
$tacho = 'Tacho & Fahrpedal'
$menue = Get-Texts
Assert ($tacho -notin $menue) 'Tacho steht ohne Simulator im Menü'
foreach ($alt in 'Fehlerspeicher', 'Komplett-Fahrzeugscan', 'Geführte Fehlersuche') { Assert ($alt -notin $menue) "Alter Menüpunkt '$alt' ist noch da" }
'ok  Menü ohne Verbindung: kein Tacho, keine der drei alten Seiten'

Click 'Verbinden'
$null = Wait-Element $tacho
Save-Screen 'rundgang-1-verbunden'
'ok  Simulator läuft, Tacho steht im Menü'

Open-Page 'Diagnose & Fehlerspeicher'
Save-Screen 'rundgang-2-diagnose'
Assert (-not ((Get-Texts) -match 'Kabel, Schalter')) 'Der Kabel-Kasten ist noch da'
Click 'Komplett-Fahrzeugscan starten'
$null = Wait-Element 'Komplett-Fahrzeugscan starten' 60
Start-Sleep 1
Save-Screen 'rundgang-3-gescannt'
$texte = Get-Texts
"    $(($texte -match 'erreichbar|gespeichert') -join ' | ')"
Assert (Find-Element $process Name 'Alle Fehler löschen …') 'Knopf zum Löschen fehlt'
'ok  Scan auf der gemeinsamen Seite'

Open-Page 'Stellglieder & Adaptionen'
Assert (-not (Find-Element $process Name 'Zylinder 1')) 'Der Injektor-Test ist ohne Freigabe bedienbar'
$schalter = Wait-Element 'Sicherheits-Schalter: noch 5-mal klicken'
$schalter.SetFocus()
Start-Sleep 1
Save-Screen 'rundgang-4-injektor-gesperrt'
foreach ($rest in 5..1) {
    Assert (-not (Find-Element $process Name 'Zylinder 1')) "Freigabe zu früh, noch $rest Klicks offen"
    Click "Sicherheits-Schalter: noch $rest-mal klicken"
}
$null = Wait-Element 'Zylinder 1'
Save-Screen 'rundgang-5-injektor-frei'
'ok  Injektor-Test: erst nach fünf Klicks frei'

Click 'Alle zuklappen'
Start-Sleep 1
Save-Screen 'rundgang-6-zugeklappt'
$null = Wait-Element 'Alle aufklappen'
Click 'Alle aufklappen'
$null = Wait-Element 'Alle zuklappen'
Open-Page 'Live-Daten'
Open-Page 'Stellglieder & Adaptionen'
$null = Wait-Element 'Sicherheits-Schalter: noch 5-mal klicken'
'ok  alles zu- und aufgeklappt, nach dem Seitenwechsel wieder gesperrt'

Open-Page $tacho
Start-Sleep 2
Save-Screen 'rundgang-7-tacho'
Open-Page 'Verbindung'
Click 'Trennen'
foreach ($i in 1..40) { if ($tacho -notin (Get-Texts)) { break }; Start-Sleep -Milliseconds 250 }
Assert ($tacho -notin (Get-Texts)) 'Tacho bleibt nach dem Trennen im Menü'
'ok  nach dem Trennen ist der Tacho wieder weg'

Click 'Einstellungen'
$schalter = Find-Element $process AutomationId 'StartSoundSwitch'
Assert $schalter 'Schalter für den Start-Sound fehlt'
Save-Screen 'rundgang-8-einstellungen'
$merker = "$daten\Einstellungen\start-sound-aus.txt"
$schalter.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
Start-Sleep 1
Assert (Test-Path $merker) 'Stumm-Schalter ohne Wirkung'
$schalter.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
Start-Sleep 1
Assert (-not (Test-Path $merker)) 'Der Start-Sound lässt sich nicht wieder einschalten'
'ok  Start-Sound aus- und wieder eingeschaltet'
Close-App $process 'rundgang'
'Rundgang bestanden.'
