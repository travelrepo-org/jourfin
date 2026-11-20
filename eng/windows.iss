; The Jourfin installer for Windows. Kept in step with Jourfold's eng/windows.iss.
; Build after `python eng/package.py --rid win-<arch>`:
;   ISCC /DAppVersion=<python eng/version.py> [/DArch=arm64] eng/windows.iss
#ifndef AppVersion
  #error Pass the version from Directory.Build.props: ISCC /DAppVersion=x.y.z (python eng/version.py prints it)
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#if Arch == "x64"
  #define Allowed "x64compatible"
#elif Arch == "arm64"
  #define Allowed "arm64"
#else
  #error Arch must be x64 or arm64
#endif
[Setup]
AppId={{6B2E1C3D-58A4-4F7B-9D0E-2C7A1F4E8B90}
AppName=Jourfin
AppVersion={#AppVersion}
AppPublisher=Jourfin contributors
AppPublisherURL=https://github.com/travelrepo-org/jourfin
AppSupportURL=https://github.com/travelrepo-org/jourfin
UninstallDisplayName=Jourfin
UninstallDisplayIcon={app}\Jourfin.Desktop.exe
SetupIconFile=..\assets\branding\jourfin.ico
CloseApplications=yes
WizardStyle=modern
DefaultDirName={localappdata}\Programs\Jourfin
DefaultGroupName=Jourfin
PrivilegesRequired=lowest
ArchitecturesAllowed={#Allowed}
ArchitecturesInstallIn64BitMode={#Allowed}
ChangesAssociations=yes
ChangesEnvironment=yes
OutputDir=..\artifacts
OutputBaseFilename=jourfin-setup-win-{#Arch}
Compression=lzma2
SolidCompression=yes
LicenseFile=..\LICENSE
[Files]
Source: "..\artifacts\jourfin-win-{#Arch}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
[Icons]
Name: "{group}\Jourfin"; Filename: "{app}\Jourfin.Desktop.exe"
Name: "{autodesktop}\Jourfin"; Filename: "{app}\Jourfin.Desktop.exe"; Tasks: desktopicon
[Run]
; The launcher file Jourfold looks for (docs/jourfold-integration.md §1); the app writes it again at every start.
Filename: "{app}\Jourfin.Desktop.exe"; Parameters: "--write-launcher"; Flags: runhidden waituntilterminated
Filename: "{app}\Jourfin.Desktop.exe"; Description: "Launch Jourfin"; Flags: nowait postinstall skipifsilent

[Registry]
; jourfin:// links
Root: HKCU; Subkey: "Software\Classes\jourfin"; ValueType: string; ValueData: "URL:Jourfin"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\jourfin"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\jourfin\shell\open\command"; ValueType: string; ValueData: """{app}\Jourfin.Desktop.exe"" ""%1"""
; .jourfin projects
Root: HKCU; Subkey: "Software\Classes\.jourfin"; ValueType: string; ValueData: "Jourfin.Project"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.jourfin"; ValueType: string; ValueName: "Content Type"; ValueData: "application/vnd.jourfin.project"
Root: HKCU; Subkey: "Software\Classes\Jourfin.Project"; ValueType: string; ValueData: "Jourfin project"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Jourfin.Project\DefaultIcon"; ValueType: string; ValueData: "{app}\Jourfin.Desktop.exe,0"
Root: HKCU; Subkey: "Software\Classes\Jourfin.Project\shell\open\command"; ValueType: string; ValueData: """{app}\Jourfin.Desktop.exe"" --open ""%1"""
; the jourfin command on the user's PATH
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}"; Check: NeedsAddPath(ExpandConstant('{app}'))

[UninstallDelete]
; The launcher file points into the removed copy; projects and settings stay.
Type: files; Name: "{localappdata}\Jourfin\launcher.json"

[Code]
function NeedsAddPath(Dir: string): Boolean;
var
  Path: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', Path) then
  begin
    Result := True;
    exit;
  end;
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Path) + ';') = 0;
end;

// Takes the app folder off the user's PATH again when Jourfin is removed.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Path, Dir: string;
  P: Integer;
begin
  if CurUninstallStep <> usPostUninstall then exit;
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', Path) then exit;
  Dir := ExpandConstant('{app}');
  P := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Path) + ';');
  if P = 0 then exit;
  // P is where ";DIR" starts in Path, or 1 when DIR comes first (then without the separator before it).
  if P = 1 then Delete(Path, 1, Length(Dir)) else Delete(Path, P - 1, Length(Dir) + 1);
  if (Length(Path) > 0) and (Path[1] = ';') then Delete(Path, 1, 1);
  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', Path);
end;
