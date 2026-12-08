; Instalador de MC Server Launcher (Inno Setup 6)
; Genera un instalador que crea accesos directos en el Escritorio y el menú Inicio.
; Antes de compilar este script hay que publicar la app (ver publish.ps1).

#define MyAppName "MC Server Launcher"
; publish.ps1 pasa la versión real con /DMyAppVersion=... (leída del .csproj, fuente única de verdad).
; Este valor por defecto solo se usa si se compila el .iss a mano sin ese parámetro.
#ifndef MyAppVersion
  #define MyAppVersion "1.23.4"
#endif
#define MyAppPublisher "JuanP-G"
#define MyAppURL "https://github.com/JuanP-G/MC-ServerLauncher"
#define MyAppExeName "McServerLauncher.exe"
#define PublishDir "..\McServerLauncher\bin\Release\net10.0\win-x64\publish"

[Setup]
AppId={{B8E7A3C1-2F4D-4A9B-9C1E-7D5F6A8B0C23}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={autopf}\MC Server Launcher
DefaultGroupName=MC Server Launcher
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=MC-ServerLauncher-Setup-{#MyAppVersion}
SetupIconFile=..\McServerLauncher\Resources\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
; Para la actualización desde la app: cierra la app en uso y NO la relanza el propio Restart Manager
; (la relanzamos nosotros en [Run] como usuario normal).
CloseApplications=force
RestartApplications=no
; Inglés por defecto (no auto-detectar el idioma del sistema). El usuario puede cambiar a español
; en el diálogo de idioma que aparece al inicio del asistente.
LanguageDetectionMethod=none

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

; No [InstallDelete]: the user chooses {app}, so it can hold files that are not the app's (a folder of
; their own, a server kept inside), and a wildcard there erased them on every install and update.
; Instead each install records the files it wrote (RememberFile), and the next one removes those it no
; longer ships. See [Code].
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion; AfterInstall: RememberFile

[Icons]
Name: "{group}\MC Server Launcher"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,MC Server Launcher}"; Filename: "{uninstallexe}"
; Solo se crea si el usuario lo pide y aún no hay ninguno. Una actualización NO lo vuelve a crear:
; ver ShouldCreateDesktopIcon.
Name: "{autodesktop}\MC Server Launcher"; Filename: "{app}\{#MyAppExeName}"; Check: ShouldCreateDesktopIcon

; "Abrir con Windows" lo escribe la app en la clave Run del usuario; al desinstalar se borra, para que
; Windows no intente abrir en cada inicio de sesion un programa que ya no esta.
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MC Server Launcher"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "MC Server Launcher"; Flags: uninsdeletevalue dontcreatekey

[Run]
; Refresca la caché de iconos de Windows para que el acceso directo muestre el icono nuevo tras
; una actualización (como usuario normal: la caché de iconos es por usuario).
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden runasoriginaluser
; Sin skipifsilent y con runasoriginaluser: tras una actualización silenciosa desde la app, se
; relanza automáticamente como usuario normal (no elevado). En instalación normal es la casilla final.
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,MC Server Launcher}"; Flags: nowait postinstall runasoriginaluser

[Code]
// What the installer wrote, so that an update can remove what it no longer ships and nothing else.
// The record is in the registry (HKLM, as the install is elevated) and not in the app folder: only an
// administrator may change what an elevated installer will delete.
const
  RecordKey = 'Software\{#MyAppName}\Installer';

var
  PreviousFiles: TStringList;
  InstalledFiles: TStringList;

function AppFolder: String;
begin
  Result := AddBackslash(ExpandConstant('{app}'));
end;

// Called once for every file of [Files].
procedure RememberFile;
var
  Path: String;
begin
  Path := ExpandConstant(CurrentFileName);
  if CompareText(Copy(Path, 1, Length(AppFolder)), AppFolder) = 0 then
    InstalledFiles.Add(Copy(Path, Length(AppFolder) + 1, Length(Path)));
end;

// Only a plain path below the app folder: no drive, no root, no "..". Windows ignores dots and spaces
// at the end of a name, so a segment ending in either is refused too.
function StaysInside(const Name: String): Boolean;
begin
  Result := (Name <> '') and (Pos(':', Name) = 0) and (Pos('/', Name) = 0) and (Name[1] <> '\') and
            (Pos('.\', Name + '\') = 0) and (Pos(' \', Name + '\') = 0);
end;

// A folder below the app's that is a junction or a symbolic link would take the delete somewhere else.
// Windows can block this by itself (Setup's RedirectionGuard), but older versions of it do not.
function ReachedThroughALink(const Path: String): Boolean;
var
  Folder: String;
  Found: TFindRec;
begin
  Result := False;
  Folder := ExtractFileDir(Path);
  while not Result and (Length(Folder) > Length(AppFolder)) do
  begin
    if FindFirst(Folder, Found) then
    begin
      Result := (Found.Attributes and $400) <> 0;  // FILE_ATTRIBUTE_REPARSE_POINT
      FindClose(Found);
    end;
    Folder := ExtractFileDir(Folder);
  end;
end;

// Reads the record before it is replaced. One made for another folder says nothing about this one.
procedure ReadRecord;
var
  Folder, Files: String;
begin
  PreviousFiles := TStringList.Create;
  InstalledFiles := TStringList.Create;
  if RegQueryStringValue(HKA, RecordKey, 'Folder', Folder) and (CompareText(Folder, AppFolder) = 0) and
     RegQueryStringValue(HKA, RecordKey, 'Files', Files) then
    PreviousFiles.Text := Files;
end;

// After the new files are in place: an install that fails or is cancelled removes nothing.
procedure RemoveObsoleteFiles;
var
  I: Integer;
  Path, Folder: String;
begin
  for I := 0 to PreviousFiles.Count - 1 do
  begin
    if (InstalledFiles.IndexOf(PreviousFiles[I]) >= 0) or not StaysInside(PreviousFiles[I]) then
      continue;
    Path := AppFolder + PreviousFiles[I];
    if not FileExists(Path) then
      continue;
    if ReachedThroughALink(Path) then
    begin
      Log('Left alone, it is behind a link: ' + Path);
      continue;
    end;
    if DeleteFile(Path) then
    begin
      Log('Removed a file this version no longer ships: ' + Path);
      // Its folders too, as far as they are left empty: RemoveDir refuses any other.
      Folder := ExtractFileDir(Path);
      while (Length(Folder) > Length(AppFolder)) and RemoveDir(Folder) do
        Folder := ExtractFileDir(Folder);
    end
    else
      InstalledFiles.Add(PreviousFiles[I]);  // in use: try again on the next update
  end;
  RegWriteStringValue(HKA, RecordKey, 'Folder', AppFolder);
  RegWriteStringValue(HKA, RecordKey, 'Files', InstalledFiles.Text);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    ReadRecord
  else if CurStep = ssPostInstall then
    RemoveObsoleteFiles;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKA, RecordKey);
    RegDeleteKeyIfEmpty(HKA, 'Software\{#MyAppName}');
  end;
end;

// El instalador escribe en autodesktop (con privilegios de admin, el escritorio comun), pero el
// boton "Anadir al escritorio" de la propia app escribe en el escritorio del usuario. Cualquiera
// de los dos cuenta como "ya tiene un acceso directo".
function DesktopIconExists: Boolean;
begin
  Result := FileExists(ExpandConstant('{autodesktop}\MC Server Launcher.lnk')) or
            FileExists(ExpandConstant('{userdesktop}\MC Server Launcher.lnk'));
end;

// Si ya hay un acceso directo, no se toca.
//
// Recrearlo no es "sobrescribirlo": Inno borra el .lnk y lo vuelve a crear, y Windows guarda la
// posicion de cada icono del escritorio indexada por el nombre del fichero. Al desaparecer el
// fichero se pierde su posicion, y el nuevo aparece en el primer hueco libre: por eso el
// escritorio se reordenaba entero en cada actualizacion.
//
// No hace falta recrearlo para refrescar el icono. La ruta de instalacion es fija, de modo que el
// acceso directo que ya existe sigue apuntando al sitio correcto y saca el icono del .exe nuevo;
// de refrescar la cache se encarga el ie4uinit de la seccion Run.
//
// WizardSilent cubre el caso que queda: si el usuario habia borrado el icono a proposito,
// una actualizacion desde la propia app (que lanza el instalador con /SILENT) tampoco se lo
// devuelve. Dicho de otro modo: una instalacion silenciosa nunca toca el escritorio.
function ShouldCreateDesktopIcon: Boolean;
begin
  Result := WizardIsTaskSelected('desktopicon') and not WizardSilent and
            not DesktopIconExists;
end;
