@echo off
rem ======================================================================
rem  TrackCore auf dem Desktop einrichten (Doppelklick)
rem
rem  - Kopiert das Programm nach %LOCALAPPDATA%\TrackCore
rem  - Legt die Verknuepfung "TrackCore" auf den Desktop und ins Startmenue
rem  - Braucht keine Administratorrechte
rem  - Deine Daten in "Dokumente\TrackCore" bleiben unveraendert
rem  - Loest eine vorhandene Installation unter dem alten Namen "Fluxbolt"
rem    ab. Daten aus "Dokumente\Fluxbolt" uebernimmt der erste Start.
rem
rem  Entfernen: beide Verknuepfungen und den Ordner %LOCALAPPDATA%\TrackCore
rem  loeschen.
rem ======================================================================
setlocal EnableExtensions
title TrackCore einrichten
cd /d "%~dp0"

set "TC_TARGET=%LOCALAPPDATA%\TrackCore"
set "TC_OLD=%LOCALAPPDATA%\Fluxbolt"
set "EXE=%~dp0TrackCore.exe"
set "INFO=%~dp0LIESMICH.txt"

rem Git-Ordner: Die EXE liegt in "app" und wird bei Bedarf zuerst gebaut.
if not exist "%~dp0START.bat" goto :check
set "EXE=%~dp0app\TrackCore.exe"
set "INFO=%~dp0tools\release\LIESMICH.txt"
if not exist "%EXE%" call "%~dp0START.bat" /nurbauen

:check
if not exist "%EXE%" goto :noexe

echo.
echo  TrackCore wird eingerichtet in:
echo    %TC_TARGET%
echo.
if /i "%~dp0"=="%TC_TARGET%\" goto :shortcuts

rem UPDATE.bat hat die App schon geschlossen und im Git-Ordner die neue bereits gestartet.
if defined TRACKCORE_INSTALL_NOCLOSE goto :copy
echo  [1/3] Laufende App schliessen ...
for %%p in (TrackCore.exe Fluxbolt.exe) do (
  tasklist /fi "imagename eq %%p" 2>nul | find /i "%%p" >nul
  if not errorlevel 1 (
    taskkill /im %%p >nul 2>nul
    ping -n 4 127.0.0.1 >nul
    taskkill /im %%p /f >nul 2>nul
    ping -n 2 127.0.0.1 >nul
  )
)

:copy
echo  [2/3] Programm kopieren ...
if not exist "%TC_TARGET%" mkdir "%TC_TARGET%"
rem Erst vollstaendig kopieren, dann tauschen: So bleibt nie eine halbe EXE zurueck.
copy /y "%EXE%" "%TC_TARGET%\TrackCore.neu.exe" >nul
if errorlevel 1 goto :failed
move /y "%TC_TARGET%\TrackCore.neu.exe" "%TC_TARGET%\TrackCore.exe" >nul
if errorlevel 1 goto :failed
for %%f in ("%~dp0UPDATE.bat" "%~f0" "%INFO%") do if exist "%%~f" copy /y "%%~f" "%TC_TARGET%\" >nul

:shortcuts
echo  [3/3] Verknuepfungen anlegen ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; try { $shell=New-Object -ComObject WScript.Shell; $exe=Join-Path $env:TC_TARGET 'TrackCore.exe'; foreach ($name in 'Desktop','Programs') { $file=Join-Path ([Environment]::GetFolderPath($name)) 'TrackCore.lnk'; $link=$shell.CreateShortcut($file); $link.TargetPath=$exe; $link.WorkingDirectory=$env:TC_TARGET; $link.IconLocation=$exe+',0'; $link.Description='Diagnose, Codierung, Pruefstand und Kennfeld-Werkstatt'; $link.Save(); if ($shell.CreateShortcut($file).TargetPath -ne $exe) { throw 'Verknuepfung zeigt auf ein falsches Ziel: '+$file }; Write-Host ('       '+$file); $old=Join-Path ([Environment]::GetFolderPath($name)) 'Fluxbolt.lnk'; if ((Test-Path $old) -and $shell.CreateShortcut($old).TargetPath -eq (Join-Path $env:TC_OLD 'Fluxbolt.exe')) { Remove-Item $old } }; exit 0 } catch { Write-Host $_; exit 1 }"
if errorlevel 1 goto :failed

rem Programmdateien der alten Installation entfernen. Liegen dort noch Daten, bleibt der Ordner stehen.
if not exist "%TC_OLD%\Fluxbolt.exe" goto :done
del /q "%TC_OLD%\Fluxbolt.exe" >nul 2>nul
if exist "%TC_OLD%\Fluxbolt.exe" (
  echo        Hinweis: Das alte Programm in "%TC_OLD%" liess sich nicht loeschen.
  goto :done
)
for %%f in (Fluxbolt.alt.exe Fluxbolt.neu.exe UPDATE.bat Install-Desktop.bat LIESMICH.txt start.txt) do if exist "%TC_OLD%\%%f" del /q "%TC_OLD%\%%f" >nul 2>nul
rd "%TC_OLD%" >nul 2>nul
echo        Die alte Installation "Fluxbolt" ist abgeloest.

:done
echo.
echo  Fertig. TrackCore liegt jetzt auf dem Desktop und im Startmenue.
echo  Aktualisieren: UPDATE.bat in diesem oder im neuen Ordner doppelklicken.
if not defined TRACKCORE_INSTALL_NOSTART start "" /d "%TC_TARGET%" "%TC_TARGET%\TrackCore.exe"
ping -n 6 127.0.0.1 >nul
exit /b 0

:noexe
echo.
echo  TrackCore.exe wurde nicht gefunden.
echo  Bitte zuerst die ganze ZIP-Datei entpacken (Rechtsklick, "Alle
echo  extrahieren") und Install-Desktop.bat im entpackten Ordner starten.
if exist "%~dp0Fluxbolt.exe" echo  Umstieg von Fluxbolt: UPDATE.bat in diesem Ordner doppelklicken.
goto :end

:failed
echo.
echo  Das Einrichten ist fehlgeschlagen (Meldungen siehe oben).
echo  Laeuft TrackCore noch? Dann schliessen und noch einmal versuchen.
if exist "%TC_TARGET%\TrackCore.neu.exe" del /q "%TC_TARGET%\TrackCore.neu.exe" >nul 2>nul
goto :end

:end
echo.
pause
exit /b 1
