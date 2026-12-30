; iPhone Mirror Pro - instalador por usuario. Los componentes de sistema que falten se instalan
; en un solo paso con permiso de administrador (IMPDriver preparar).
; El componente de Apple no se puede redistribuir: se descarga de su servidor y se comprueba antes de usarlo.
#define AppleUrl "https://swcdn.apple.com/content/downloads/20/49/047-76422/qcw2a7028lr8yp4rdkrfyzkvlhi9q1gg2g/AppleMobileDeviceSupport64.msi"
#define AppleSha "b60533fb54e7bd81ffc52d99678a9cce04e58cb54a76281bd7b1309f20d360e9"
#ifndef App
  #error Usa compilar.ps1 -Iscc
#endif
[Setup]
AppId={{7D5A0B1C-3E64-4F0B-9B57-6C1E2A90D4F1}
AppName=iPhone Mirror Pro
AppVersion=1.3.1
AppPublisher=iPhone Mirror Pro
DefaultDirName={autopf}\iPhone Mirror Pro
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
OutputBaseFilename=iPhoneMirrorPro-1.3.1-x64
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
Name: "apple"; Description: "Servicio USB de Apple: se descarga de apple.com (38 MB). Al marcarlo aceptas la licencia de Apple"; GroupDescription: "Componentes necesarios que faltan en este PC (Windows pedirá permiso una sola vez):"; Check: FaltaApple
Name: "usbdk"; Description: "UsbDk 1.0.22 de Red Hat: activa la pantalla del iPhone por USB"; GroupDescription: "Componentes necesarios que faltan en este PC (Windows pedirá permiso una sola vez):"; Check: FaltaUsbDk
Name: "media"; Description: "Funciones multimedia de Windows (edición N): se descargan de Microsoft"; GroupDescription: "Componentes necesarios que faltan en este PC (Windows pedirá permiso una sola vez):"; Check: FaltaMedia
Name: "controlador"; Description: "Preparar el controlador de video del iPhone (incluido en Windows)"; GroupDescription: "Componentes necesarios que faltan en este PC (Windows pedirá permiso una sola vez):"; Check: FaltaTarea
[Files]
Source: "{#App}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
#if UsbDk != ""
Source: "{#UsbDk}"; DestDir: "{tmp}"; DestName: "UsbDk.msi"; Flags: deleteafterinstall; Tasks: usbdk
#endif
[Icons]
Name: "{autoprograms}\iPhone Mirror Pro"; Filename: "{app}\iPhoneMirrorPro.exe"
Name: "{autodesktop}\iPhone Mirror Pro"; Filename: "{app}\iPhoneMirrorPro.exe"; Tasks: escritorio
[Run]
Filename: "{app}\iPhoneMirrorPro.exe"; Description: "Abrir iPhone Mirror Pro"; Flags: nowait postinstall skipifsilent; Check: not Reiniciar
[Code]
const Agente = 'iPhone Mirror Pro Controlador\IMPDriver.exe';
var Descarga: TDownloadWizardPage; HayApple, HayReinicio, Hecho: Boolean;
function Reiniciar: Boolean;
begin
  Result := HayReinicio;
end;
procedure Preparar; forward;
{ Se pregunta antes de ssPostInstall: los componentes se instalan aquí para saber ya si hay que reiniciar. }
function NeedRestart: Boolean;
begin
  Preparar;
  Result := HayReinicio;
end;
function FaltaApple: Boolean;
var n: TArrayOfString; i: Integer;
begin
  Result := not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\Apple Mobile Device Service');
  if Result and RegGetSubkeyNames(HKCU, 'Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages', n) then
    for i := 0 to GetArrayLength(n) - 1 do
      if (Pos('AppleInc.AppleDevices_', n[i]) = 1) or (Pos('AppleInc.iTunes_', n[i]) = 1) then Result := False;
end;
function FaltaMedia: Boolean;
begin
  Result := not FileExists(ExpandConstant('{sys}\mfplat.dll'));
end;
{ En una actualización se respeta a quien quitó la tarea en Ajustes; si existe, se renueva al cambiar el programa. }
function FaltaTarea: Boolean;
var clave: String;
begin
  clave := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D5A0B1C-3E64-4F0B-9B57-6C1E2A90D4F1}_is1';
  Result := FileExists(ExpandConstant('{commonpf}\') + Agente) or not RegKeyExists(HKCU, clave);
end;
function FaltaUsbDk: Boolean;
begin
  { Al quitar UsbDk puede quedar su servicio sin los archivos. }
  Result := not (RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\UsbDk') and FileExists(ExpandConstant('{sys}\UsbDkHelper.dll')));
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
procedure InitializeWizard;
begin
  Descarga := CreateDownloadPage('Descargando el servicio USB de Apple', 'Se descarga del servidor de Apple y se comprueba antes de instalarlo.', nil);
end;
{ Sin Internet la app se instala igual; al terminar se explica qué falta. }
procedure BajarApple;
var seguir: Boolean;
begin
  repeat
    seguir := False;
    Descarga.Clear;
    Descarga.Add('{#AppleUrl}', 'Apple.msi', '{#AppleSha}');
    Descarga.Show;
    try
      try
        Descarga.Download;
        HayApple := True;
      except
        Log('Descarga de Apple: ' + GetExceptionMessage);
        if not Descarga.AbortedByUser then
          seguir := SuppressibleMsgBox('No se pudo descargar el servicio USB de Apple. Comprueba la conexión a Internet.' + #13#10#13#10 + '¿Reintentar? Si pulsas No, la instalación sigue y podrás añadirlo después.', mbError, MB_YESNO, IDNO) = IDYES;
      end;
    finally
      Descarga.Hide;
    end;
  until not seguir;
end;
{ Conectado durante la instalación, el iPhone pediría «Confiar» a medias y el servicio nuevo de Apple no lo vería. }
function TamanoLista(var n: Cardinal; filtro: String; opciones: Cardinal): Cardinal; external 'CM_Get_Device_ID_List_SizeW@cfgmgr32.dll stdcall';
function LeerLista(filtro: String; lista: String; n, opciones: Cardinal): Cardinal; external 'CM_Get_Device_ID_ListW@cfgmgr32.dll stdcall';
function HayIphone: Boolean;
var n: Cardinal; s: String;
begin
  Result := False; n := 0;
  { $101 = solo dispositivos USB presentes }
  if (TamanoLista(n, 'USB', $101) <> 0) or (n = 0) then exit;
  s := StringOfChar(' ', n + 1024);
  if LeerLista('USB', s, n + 1024, $101) = 0 then Result := Pos('USB\VID_05AC&PID_12', Uppercase(s)) > 0;
end;
function PedirDesconectar(hace: Boolean): Boolean;
begin
  Result := True;
  if WizardSilent or not hace then exit;
  while Result and HayIphone do
  begin
    Log('iPhone enchufado: se pide desconectarlo');
    Result := MsgBox('Hay un iPhone o iPad conectado por USB.' + #13#10#13#10 + 'Desenchufa el cable y pulsa Aceptar para continuar.' + #13#10#13#10 + 'Al terminar te avisaremos para que lo conectes y toques «Confiar».', mbInformation, MB_OKCANCEL) = IDOK;
    if Result then Sleep(1000);
  end;
  Log('iPhone enchufado al continuar: ' + IntToStr(Ord(HayIphone)));
end;
{ Se pide nada más abrir: con el cable puesto, Windows ya puede hacer que el iPhone pregunte «Confiar». }
function InitializeSetup: Boolean;
begin
  Result := PedirDesconectar(FaltaApple or FaltaUsbDk);
end;
function ConComponentes: Boolean;
begin
  Result := WizardIsTaskSelected('apple') or WizardIsTaskSelected('usbdk');
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CerrarApp;
  if not PedirDesconectar(ConComponentes) then
  begin
    Result := 'Desenchufa el iPhone y ejecuta otra vez el instalador.';
    exit;
  end;
  if WizardIsTaskSelected('apple') and not HayApple then BajarApple;
  CerrarApp;
  Result := '';
end;
function Sid: String;
var rc: Integer; o: TExecOutput; s: String; p: Integer;
begin
  Result := '-';
  if ExecAndCaptureOutput(ExpandConstant('{sys}\whoami.exe'), '/user /fo csv /nh', '', SW_HIDE, ewWaitUntilTerminated, rc, o) and (rc = 0) and (GetArrayLength(o.StdOut) > 0) then
  begin
    s := o.StdOut[0]; p := Pos('"S-1-', s);
    if p > 0 then begin Delete(s, 1, p); Result := Copy(s, 1, Pos('"', s) - 1); end;
  end;
end;
function Mismo(a, b: String): Boolean;
begin
  Result := False;
  try
    Result := FileExists(a) and FileExists(b) and (GetSHA256OfFile(a) = GetSHA256OfFile(b));
  except
  end;
end;
procedure Preparar;
var quien, dk, ap, me, falta, consejo: String; rc: Integer;
begin
  if Hecho then exit;
  Hecho := True;
  PedirDesconectar(ConComponentes);
  consejo := 'Ejecuta otra vez este instalador, con Internet, y acepta el permiso de administrador.';
  quien := '-'; dk := '-'; ap := '-'; me := '-'; falta := '';
  if WizardIsTaskSelected('controlador') and not Mismo(ExpandConstant('{app}\IMPDriver.exe'), ExpandConstant('{commonpf}\') + Agente) then quien := Sid;
  if WizardIsTaskSelected('usbdk') then dk := ExpandConstant('{tmp}\UsbDk.msi');
  if HayApple then ap := ExpandConstant('{tmp}\Apple.msi');
  if WizardIsTaskSelected('media') then me := 'si';
  if (quien <> '-') or (dk <> '-') or (ap <> '-') or (me <> '-') then
  begin
    WizardForm.StatusLabel.Caption := 'Instalando los componentes necesarios. Puede tardar unos minutos...';
    ForceDirectories(ExpandConstant('{localappdata}\iPhoneMirrorPro'));
    if not ShellExec('runas', ExpandConstant('{app}\IMPDriver.exe'), Format('preparar "%s" %s "%s" "%s" %s', [ExpandConstant('{localappdata}\iPhoneMirrorPro\preparar.log'), quien, dk, ap, me]), '', SW_HIDE, ewWaitUntilTerminated, rc) or (rc < 0) or (rc > 511) then
    begin
      rc := 0;
      if ap <> '-' then rc := rc or 2;
      if dk <> '-' then rc := rc or 1;
      if me <> '-' then rc := rc or 4;
      if quien <> '-' then rc := rc or 8;
    end;
    Log('preparar rc=' + IntToStr(rc));
    HayReinicio := (rc and 256) <> 0;
    if HayReinicio then consejo := 'Reinicia el PC y después ejecuta otra vez este instalador.';
    if (rc and 1) <> 0 then falta := falta + #13#10 + '- UsbDk';
    if (rc and 2) <> 0 then falta := falta + #13#10 + '- Servicio USB de Apple';
    if (rc and 4) <> 0 then falta := falta + #13#10 + '- Funciones multimedia de Windows';
    if (rc and 8) <> 0 then falta := falta + #13#10 + '- Controlador de video (la app también lo ofrece con un botón)';
  end;
  if WizardIsTaskSelected('apple') and not HayApple then falta := falta + #13#10 + '- Servicio USB de Apple (no se descargó)';
  if falta <> '' then
    SuppressibleMsgBox('iPhone Mirror Pro está instalado, pero faltó:' + #13#10 + falta + #13#10#13#10 + consejo, mbError, MB_OK, IDOK);
end;
{ El servicio de Apple recién instalado no ve un iPhone que ya estaba enchufado. }
procedure CurPageChanged(Pagina: Integer);
begin
  if (Pagina = wpFinished) and HayApple and not HayReinicio then
    WizardForm.FinishedLabel.Caption := 'iPhone Mirror Pro está instalado.' + #13#10#13#10 + 'AHORA CONECTA EL IPHONE con el cable y desbloquéalo.' + #13#10#13#10 + 'La primera vez, toca «Confiar» en el iPhone y escribe tu código.';
end;
procedure CurStepChanged(Paso: TSetupStep);
begin
  if Paso = ssPostInstall then Preparar;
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
