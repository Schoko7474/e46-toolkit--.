@echo off
rem ======================================================================
rem  E46 Toolkit starten (Doppelklick)
rem
rem  - Beim ersten Start (oder nach "git pull") wird die App automatisch
rem    als eigenstaendige EXE nach "app\" gebaut. Dafuer wird das
rem    .NET 10 SDK benoetigt.
rem  - Danach startet sie sofort aus "app\E46Toolkit.exe".
rem
rem  START.bat /neu       erzwingt einen neuen Build
rem  START.bat /nurbauen  baut nur (ohne Start) - wird auch vom CI benutzt
rem ======================================================================
setlocal EnableExtensions
title E46 Toolkit
cd /d "%~dp0"

set "APPDIR=%~dp0app"
set "EXE=%APPDIR%\E46Toolkit.exe"
set "STAMP=%APPDIR%\stand.txt"
set "MODE=%~1"

rem Aktuellen Quellstand (Git-Commit) ermitteln, falls Git installiert ist.
set "CURRENT="
for /f "delims=" %%i in ('git rev-parse HEAD 2^>nul') do set "CURRENT=%%i"

set "BUILT="
if exist "%STAMP%" set /p BUILT=<"%STAMP%"

set "NEEDBUILD="
if not exist "%EXE%" set "NEEDBUILD=1"
if defined CURRENT if not "%CURRENT%"=="%BUILT%" set "NEEDBUILD=1"
if /i "%MODE%"=="/neu" set "NEEDBUILD=1"
if /i "%MODE%"=="/nurbauen" set "NEEDBUILD=1"

if not defined NEEDBUILD goto :start

where dotnet >nul 2>nul
if errorlevel 1 goto :nodotnet

echo.
echo  E46 Toolkit wird gebaut, das dauert beim ersten Mal 1-3 Minuten ...
echo.
dotnet publish "src\E46.App\E46.App.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%APPDIR%" --nologo -v minimal
if errorlevel 1 goto :buildfailed
if defined CURRENT (>"%STAMP%" echo %CURRENT%)

:start
if /i "%MODE%"=="/nurbauen" goto :buildonly
if not exist "%EXE%" goto :noexe
start "" "%EXE%"
exit /b 0

:buildonly
if not exist "%EXE%" goto :noexe
echo Build OK: %EXE%
exit /b 0

:nodotnet
if exist "%EXE%" if /i not "%MODE%"=="/nurbauen" (
  echo Hinweis: .NET SDK nicht gefunden - starte die vorhandene, evtl. aeltere Version.
  start "" "%EXE%"
  exit /b 0
)
echo.
echo  Das .NET 10 SDK wurde nicht gefunden.
echo.
echo  Entweder: .NET 10 SDK (x64) installieren:
echo     https://dotnet.microsoft.com/download/dotnet/10.0
echo  Oder:     fertige EXE von GitHub laden (Releases, "aktuell")
echo            und als app\E46Toolkit.exe ablegen.
echo.
if /i not "%MODE%"=="/nurbauen" pause
exit /b 1

:buildfailed
echo.
echo  Der Build ist fehlgeschlagen (Meldungen siehe oben).
echo  Laeuft die App noch? Dann zuerst schliessen und START.bat erneut starten.
echo.
if /i not "%MODE%"=="/nurbauen" pause
exit /b 1

:noexe
echo.
echo  app\E46Toolkit.exe fehlt.
echo.
if /i not "%MODE%"=="/nurbauen" pause
exit /b 1
