; iPhone Mirror Pro - instalador por usuario (sin permisos de administrador)
#ifndef App
  #error Usa compilar.ps1 -Iscc
#endif
[Setup]
AppId={{7D5A0B1C-3E64-4F0B-9B57-6C1E2A90D4F1}
AppName=iPhone Mirror Pro
AppVersion=1.3.0
AppPublisher=iPhone Mirror Pro
DefaultDirName={autopf}\iPhone Mirror Pro
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputBaseFilename=iPhoneMirrorPro-1.3.0-x64
SetupIconFile=..\src\App\app.ico
UninstallDisplayIcon={app}\iPhoneMirrorPro.exe
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
[Tasks]
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"
Name: "usbdk"; Description: "Instalar UsbDk 1.0.22 de Red Hat (necesario para activar la pantalla por USB; pide permiso de administrador)"; Check: FaltaUsbDk
[Files]
Source: "{#App}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
#if UsbDk != ""
Source: "{#UsbDk}"; DestDir: "{tmp}"; DestName: "UsbDk.msi"; Flags: deleteafterinstall; Tasks: usbdk
#endif
[Icons]
Name: "{autoprograms}\iPhone Mirror Pro"; Filename: "{app}\iPhoneMirrorPro.exe"
Name: "{autodesktop}\iPhone Mirror Pro"; Filename: "{app}\iPhoneMirrorPro.exe"; Tasks: escritorio
[Run]
#if UsbDk != ""
Filename: "msiexec.exe"; Parameters: "/i ""{tmp}\UsbDk.msi"" /passive /norestart"; Verb: runas; Flags: shellexec waituntilterminated; Tasks: usbdk; StatusMsg: "Instalando UsbDk..."
#endif
Filename: "{app}\iPhoneMirrorPro.exe"; Description: "Abrir iPhone Mirror Pro"; Flags: nowait postinstall skipifsilent
[Code]
function FaltaUsbDk: Boolean;
begin
  Result := not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\UsbDk');
end;
{ La app necesita unos segundos para devolver el iPhone a su modo USB normal; cerrarla a la fuerza lo deja sin enviar imagen. }
procedure CerrarApp;
var i: Integer; h: HWND;
begin
  for i := 1 to 100 do
  begin
    if not CheckForMutexes('iPhoneMirrorPro.Instancia') then exit;
    h := FindWindowByWindowName('iPhone Mirror Pro');
    if (i = 1) and (h <> 0) then PostMessage(h, $0010, 0, 0);
    Sleep(200);
  end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CerrarApp;
  Result := '';
end;
function InitializeUninstall: Boolean;
begin
  CerrarApp;
  Result := True;
end;
procedure CurUninstallStepChanged(Paso: TUninstallStep);
var rc: Integer;
begin
  { La tarea del controlador vive en Archivos de programa: quitarla pide permiso de administrador. }
  if (Paso = usUninstall) and FileExists(ExpandConstant('{commonpf}\iPhone Mirror Pro Controlador\IMPDriver.exe')) then
    ShellExec('runas', ExpandConstant('{app}\IMPDriver.exe'), 'auto-off', '', SW_HIDE, ewWaitUntilTerminated, rc);
end;
