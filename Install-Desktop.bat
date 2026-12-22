@echo off
rem ======================================================================
rem  Fluxbolt auf dem Desktop einrichten (Doppelklick)
rem
rem  - Kopiert das Programm nach %LOCALAPPDATA%\Fluxbolt
rem  - Legt die Verknuepfung "Fluxbolt" auf den Desktop und ins Startmenue
rem  - Braucht keine Administratorrechte
rem  - Deine Daten in "Dokumente\Fluxbolt" bleiben unveraendert
rem
rem  Entfernen: beide Verknuepfungen und den Ordner %LOCALAPPDATA%\Fluxbolt
rem  loeschen.
rem ======================================================================
setlocal EnableExtensions
title Fluxbolt einrichten
cd /d "%~dp0"

set "FB_TARGET=%LOCALAPPDATA%\Fluxbolt"
set "EXE=%~dp0Fluxbolt.exe"
set "INFO=%~dp0LIESMICH.txt"

rem Git-Ordner: Die EXE liegt in "app" und wird bei Bedarf zuerst gebaut.
if not exist "%~dp0START.bat" goto :check
set "EXE=%~dp0app\Fluxbolt.exe"
set "INFO=%~dp0tools\release\LIESMICH.txt"
if not exist "%EXE%" call "%~dp0START.bat" /nurbauen

:check
if not exist "%EXE%" goto :noexe

echo.
echo  Fluxbolt wird eingerichtet in:
echo    %FB_TARGET%
echo.
if /i "%~dp0"=="%FB_TARGET%\" goto :shortcuts

echo  [1/3] Laufende App schliessen ...
tasklist /fi "imagename eq Fluxbolt.exe" 2>nul | find /i "Fluxbolt.exe" >nul
if errorlevel 1 goto :copy
taskkill /im Fluxbolt.exe >nul 2>nul
ping -n 4 127.0.0.1 >nul
taskkill /im Fluxbolt.exe /f >nul 2>nul
ping -n 2 127.0.0.1 >nul

:copy
echo  [2/3] Programm kopieren ...
if not exist "%FB_TARGET%" mkdir "%FB_TARGET%"
rem Erst vollstaendig kopieren, dann tauschen: So bleibt nie eine halbe EXE zurueck.
copy /y "%EXE%" "%FB_TARGET%\Fluxbolt.neu.exe" >nul
if errorlevel 1 goto :failed
move /y "%FB_TARGET%\Fluxbolt.neu.exe" "%FB_TARGET%\Fluxbolt.exe" >nul
if errorlevel 1 goto :failed
for %%f in ("%~dp0UPDATE.bat" "%~f0" "%INFO%") do if exist "%%~f" copy /y "%%~f" "%FB_TARGET%\" >nul

:shortcuts
echo  [3/3] Verknuepfungen anlegen ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; try { $shell=New-Object -ComObject WScript.Shell; $exe=Join-Path $env:FB_TARGET 'Fluxbolt.exe'; foreach ($name in 'Desktop','Programs') { $file=Join-Path ([Environment]::GetFolderPath($name)) 'Fluxbolt.lnk'; $link=$shell.CreateShortcut($file); $link.TargetPath=$exe; $link.WorkingDirectory=$env:FB_TARGET; $link.IconLocation=$exe+',0'; $link.Description='Diagnose, Codierung, Tuning'; $link.Save(); if ($shell.CreateShortcut($file).TargetPath -ne $exe) { throw 'Verknuepfung zeigt auf ein falsches Ziel: '+$file }; Write-Host ('       '+$file) }; exit 0 } catch { Write-Host $_; exit 1 }"
if errorlevel 1 goto :failed

echo.
echo  Fertig. Fluxbolt liegt jetzt auf dem Desktop und im Startmenue.
echo  Aktualisieren: UPDATE.bat in diesem oder im neuen Ordner doppelklicken.
if not defined FLUXBOLT_INSTALL_NOSTART start "" /d "%FB_TARGET%" "%FB_TARGET%\Fluxbolt.exe"
ping -n 6 127.0.0.1 >nul
exit /b 0

:noexe
echo.
echo  Fluxbolt.exe wurde nicht gefunden.
echo  Bitte zuerst die ganze ZIP-Datei entpacken (Rechtsklick, "Alle
echo  extrahieren") und Install-Desktop.bat im entpackten Ordner starten.
goto :end

:failed
echo.
echo  Das Einrichten ist fehlgeschlagen (Meldungen siehe oben).
echo  Laeuft Fluxbolt noch? Dann schliessen und noch einmal versuchen.
if exist "%FB_TARGET%\Fluxbolt.neu.exe" del /q "%FB_TARGET%\Fluxbolt.neu.exe" >nul 2>nul
goto :end

:end
echo.
pause
exit /b 1
