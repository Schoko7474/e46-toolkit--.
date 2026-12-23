; Baut TrackCore-Setup.exe mit Inno Setup 6. Aufruf (siehe .github/workflows/windows-build.yml):
;   ISCC /DAppVersion=0.11.0 tools\installer\TrackCore.iss
; Installiert je Benutzer, ohne Administratorrechte, ohne Rückfragen und ohne Konsolenfenster.

[Setup]
; Gleiche AppId = gleiche Installation: Ein neueres Setup ersetzt die alte Version. Steht auch in AppUpdater.cs.
AppId={{5E98510A-0FF8-4A6D-ADF5-08218460C50E}
AppName=TrackCore
AppVersion={#AppVersion}
AppPublisher=TrackCore
VersionInfoVersion={#AppVersion}
UninstallDisplayName=TrackCore
UninstallDisplayIcon={app}\TrackCore.exe
PrivilegesRequired=lowest
DefaultDirName={localappdata}\TrackCore
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=force
RestartApplications=no
WizardStyle=modern
SetupIconFile=..\..\src\TrackCore.App\Assets\app.ico
OutputDir=..\..
OutputBaseFilename=TrackCore-Setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[InstallDelete]
; Reste der Einrichtung mit .bat-Dateien (bis 0.10) und des Programms unter seinem früheren Namen (bis 0.6).
; Daten bleiben: {app}\Daten, {app}\Abgesichert und {localappdata}\Fluxbolt\Daten stehen hier nicht.
Type: files; Name: "{app}\UPDATE.bat"
Type: files; Name: "{app}\Install-Desktop.bat"
Type: files; Name: "{app}\LIESMICH.txt"
Type: files; Name: "{app}\TrackCore.alt.exe"
Type: files; Name: "{app}\TrackCore.neu.exe"
Type: files; Name: "{autodesktop}\Fluxbolt.lnk"; Check: FileExists(ExpandConstant('{localappdata}\Fluxbolt\Fluxbolt.exe'))
Type: files; Name: "{autoprograms}\Fluxbolt.lnk"; Check: FileExists(ExpandConstant('{localappdata}\Fluxbolt\Fluxbolt.exe'))
Type: files; Name: "{localappdata}\Fluxbolt\Fluxbolt.exe"
Type: files; Name: "{localappdata}\Fluxbolt\Fluxbolt.alt.exe"
Type: files; Name: "{localappdata}\Fluxbolt\UPDATE.bat"
Type: files; Name: "{localappdata}\Fluxbolt\Install-Desktop.bat"
Type: files; Name: "{localappdata}\Fluxbolt\LIESMICH.txt"
Type: files; Name: "{localappdata}\Fluxbolt\start.txt"
Type: dirifempty; Name: "{localappdata}\Fluxbolt"

[Files]
Source: "..\..\app\TrackCore.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\TrackCore"; Filename: "{app}\TrackCore.exe"; WorkingDir: "{app}"; Comment: "Diagnose, Codierung, Prüfstand und Kennfeld-Werkstatt"
Name: "{autoprograms}\TrackCore"; Filename: "{app}\TrackCore.exe"; WorkingDir: "{app}"; Comment: "Diagnose, Codierung, Prüfstand und Kennfeld-Werkstatt"

[Run]
Filename: "{app}\TrackCore.exe"; WorkingDir: "{app}"; Description: "TrackCore starten"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Was TrackCore selbst neben die EXE legt. Eigene Daten in Dokumente\TrackCore und {app}\Daten bleiben.
Type: filesandordirs; Name: "{app}\Update"
Type: files; Name: "{app}\TrackCore.exe.alt"
Type: files; Name: "{app}\TrackCore.exe.neu"
Type: files; Name: "{app}\start.txt"
