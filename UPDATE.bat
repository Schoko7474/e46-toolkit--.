@echo off
rem ======================================================================
rem  Fluxbolt aktualisieren (Doppelklick)
rem
rem  Holt den neuesten Stand von GitHub und ersetzt NUR Programmdateien.
rem  Deine Daten - Backups, Einstellungen, Logs, Maps, 3D-Modelle - liegen
rem  in "Dokumente\Fluxbolt" und werden nicht angefasst. Nichts muss von
rem  Hand geloescht werden.
rem
rem  Zwei Wege, automatisch gewaehlt:
rem   - Git-Ordner (mit START.bat und .git): git pull, neu bauen, starten.
rem     Eigene Aenderungen am Quellcode werden vorher per "git stash"
rem     gesichert (zurueckholen mit "git stash pop").
rem   - ZIP-Ordner (Fluxbolt.exe aus dem Release): neueste EXE aus dem
rem     Release "aktuell" laden und austauschen. Bei privatem Repository:
rem     GitHub CLI "gh" (einmal "gh auth login") oder Umgebungsvariable
rem     FLUXBOLT_GITHUB_TOKEN (Token mit Leserecht auf das Repository).
rem
rem  Eine mit Install-Desktop.bat eingerichtete Kopie in
rem  %LOCALAPPDATA%\Fluxbolt wird in beiden Faellen mit aktualisiert.
rem ======================================================================
setlocal EnableExtensions

rem Aus einer Kopie in TEMP laufen: "git pull" darf diese Datei ersetzen.
if /i not "%~1"=="/intern" (
  copy /y "%~f0" "%TEMP%\fluxbolt-update.bat" >nul
  call "%TEMP%\fluxbolt-update.bat" /intern "%~dp0" & exit /b
)

title Fluxbolt aktualisieren
cd /d "%~2"
set "REPO=Schoko7474/e46-toolkit--."
set "ASSET=Fluxbolt-win-x64.zip"
set "WORK=%TEMP%\fluxbolt-update"

set "DOCS="
for /f "usebackq delims=" %%d in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('MyDocuments')"`) do set "DOCS=%%d"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"

echo.
echo  ================================================================
echo   Fluxbolt-Update
echo   Programmordner: %CD%
echo   Deine Daten:    %DOCS%\Fluxbolt  (bleiben unveraendert)
echo  ================================================================
echo.

if not exist ".git" goto :zipupdate
where git >nul 2>nul
if errorlevel 1 goto :zipupdate

rem ---------------------------------------------------------------- Git
echo  [1/3] Neuesten Stand von GitHub holen ...
git fetch origin
if errorlevel 1 goto :fetchfailed

set "DIRTY="
for /f "delims=" %%s in ('git status --porcelain --untracked-files=no') do set "DIRTY=1"
if defined DIRTY (
  echo        Eigene Aenderungen gefunden - werden gesichert: git stash
  git stash push -m "Sicherung von UPDATE.bat %DATE% %TIME%"
  if errorlevel 1 goto :pullfailed
)

git pull --ff-only
if errorlevel 1 goto :pullfailed
for /f "delims=" %%i in ('git log -1 "--format=%%h %%s"') do echo        Stand: %%i

echo  [2/3] Laufende App schliessen ...
call :closeapp

echo  [3/3] Neu bauen und starten ...
call START.bat /neu
if errorlevel 1 goto :failed
call :updateinstalled "%CD%\app" "%CD%"
echo.
echo  Update fertig.
if defined DIRTY echo  Hinweis: Deine Quellcode-Aenderungen liegen in "git stash list".
timeout /t 5 >nul
exit /b 0

rem ---------------------------------------------------------------- ZIP
:zipupdate
set "TARGET=%CD%"
if exist "START.bat" set "TARGET=%CD%\app"
if exist "%WORK%" rd /s /q "%WORK%"
mkdir "%WORK%" >nul 2>nul

echo  [1/3] Neueste Version laden (Release "aktuell") ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ProgressPreference='SilentlyContinue'; try { Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/%REPO%/releases/download/aktuell/%ASSET%' -OutFile '%WORK%\%ASSET%'; exit 0 } catch { exit 1 }"
if exist "%WORK%\%ASSET%" goto :downloaded

where gh >nul 2>nul
if not errorlevel 1 (
  echo        Privates Repository - lade ueber die GitHub CLI ...
  gh release download aktuell -R "%REPO%" -p "%ASSET%" -D "%WORK%" --clobber
)
if exist "%WORK%\%ASSET%" goto :downloaded

if defined FLUXBOLT_GITHUB_TOKEN (
  echo        Privates Repository - lade mit FLUXBOLT_GITHUB_TOKEN ...
  powershell -NoProfile -ExecutionPolicy Bypass -Command "$ProgressPreference='SilentlyContinue'; $h=@{Authorization='Bearer '+$env:FLUXBOLT_GITHUB_TOKEN; 'User-Agent'='Fluxbolt-Update'}; try { $r=Invoke-RestMethod -Headers $h -Uri 'https://api.github.com/repos/%REPO%/releases/tags/aktuell'; $a=$r.assets | Where-Object name -eq '%ASSET%'; $h.Accept='application/octet-stream'; Invoke-WebRequest -UseBasicParsing -Headers $h -Uri $a.url -OutFile '%WORK%\%ASSET%'; exit 0 } catch { Write-Host $_; exit 1 }"
)
if exist "%WORK%\%ASSET%" goto :downloaded
goto :downloadfailed

:downloaded
powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -Force -Path '%WORK%\%ASSET%' -DestinationPath '%WORK%\neu'"
if not exist "%WORK%\neu\Fluxbolt.exe" goto :downloadfailed

echo  [2/3] Laufende App schliessen ...
call :closeapp

echo  [3/3] Programmdateien austauschen ...
if not exist "%TARGET%" mkdir "%TARGET%"
if exist "%TARGET%\Fluxbolt.alt.exe" del /q "%TARGET%\Fluxbolt.alt.exe" >nul 2>nul
if exist "%TARGET%\Fluxbolt.exe" move /y "%TARGET%\Fluxbolt.exe" "%TARGET%\Fluxbolt.alt.exe" >nul
copy /y "%WORK%\neu\Fluxbolt.exe" "%TARGET%\Fluxbolt.exe" >nul
if errorlevel 1 (
  if exist "%TARGET%\Fluxbolt.alt.exe" move /y "%TARGET%\Fluxbolt.alt.exe" "%TARGET%\Fluxbolt.exe" >nul
  goto :failed
)
del /q "%TARGET%\Fluxbolt.alt.exe" >nul 2>nul
if exist "%TARGET%\E46Toolkit.exe" del /q "%TARGET%\E46Toolkit.exe" >nul 2>nul
rem Im ZIP-Ordner auch Updater und Kurzanleitung erneuern (nicht im Git-Ordner).
if not exist "START.bat" (
  for %%f in (UPDATE.bat Install-Desktop.bat LIESMICH.txt) do if exist "%WORK%\neu\%%f" copy /y "%WORK%\neu\%%f" "%CD%\%%f" >nul
)
call :updateinstalled "%WORK%\neu" "%WORK%\neu"
rd /s /q "%WORK%" >nul 2>nul
echo.
echo  Update fertig - Fluxbolt startet.
if not defined FLUXBOLT_UPDATE_NOSTART start "" "%TARGET%\Fluxbolt.exe"
timeout /t 4 >nul
exit /b 0

rem ---------------------------------------------------------------- Hilfen
rem Eingerichtete Kopie erneuern. %1 = Ordner der neuen EXE, %2 = Ordner der Skripte
:updateinstalled
set "INSTALLED=%LOCALAPPDATA%\Fluxbolt"
if not exist "%INSTALLED%\Fluxbolt.exe" goto :eof
if /i "%TARGET%"=="%INSTALLED%" goto :eof
copy /y "%~1\Fluxbolt.exe" "%INSTALLED%\Fluxbolt.exe" >nul
if errorlevel 1 (
  echo        Hinweis: Die Kopie in "%INSTALLED%" ist noch alt. Install-Desktop.bat holt das nach.
  goto :eof
)
for %%f in (UPDATE.bat Install-Desktop.bat) do if exist "%~2\%%f" copy /y "%~2\%%f" "%INSTALLED%\%%f" >nul
echo        Desktop-Version in "%INSTALLED%" ebenfalls aktualisiert.
goto :eof

:closeapp
for %%p in (Fluxbolt.exe E46Toolkit.exe) do (
  tasklist /fi "imagename eq %%p" 2>nul | find /i "%%p" >nul
  if not errorlevel 1 (
    echo        %%p laeuft noch und wird geschlossen ...
    taskkill /im %%p >nul 2>nul
    timeout /t 3 /nobreak >nul
    tasklist /fi "imagename eq %%p" 2>nul | find /i "%%p" >nul
    if not errorlevel 1 taskkill /im %%p /f >nul 2>nul
  )
)
timeout /t 1 /nobreak >nul
goto :eof

:fetchfailed
echo.
echo  GitHub ist nicht erreichbar (Internet? Anmeldung fuer das private Repository?).
echo  Es wurde nichts veraendert.
goto :end

:pullfailed
echo.
echo  "git pull" ging nicht: In diesem Ordner gibt es eigene Commits, die nicht auf
echo  GitHub sind. Es wurde nichts ueberschrieben. Bitte "git status" pruefen.
goto :end

:downloadfailed
echo.
echo  Die neue Version konnte nicht geladen werden.
echo  Bei privatem Repository: GitHub CLI installieren (https://cli.github.com)
echo  und einmal "gh auth login" ausfuehren - oder die Umgebungsvariable
echo  FLUXBOLT_GITHUB_TOKEN setzen. Es wurde nichts veraendert.
goto :end

:failed
echo.
echo  Das Update ist fehlgeschlagen (Meldungen siehe oben). Deine Daten in
echo  "%DOCS%\Fluxbolt" sind davon nicht betroffen.
goto :end

:end
echo.
pause
exit /b 1
