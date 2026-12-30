// SPDX-License-Identifier: GPL-3.0-only
// iPhone Mirror Pro - asigna WinUSB (incluido en Windows) SOLO a la interfaz de
// video del iPhone (clase FF, subclase 2A) y permite devolverla al controlador de Apple.
//   IMPDriver status | install [log] | restore [log] | auto <log> <SID> | auto-off [log]
//   IMPDriver preparar <log> <SID|-> <UsbDk.msi|-> <Apple.msi|-> <media|->   (lo usa el instalador)
// "auto" deja una tarea de Windows que repite SOLO "install" cuando la app la inicia.
#include <windows.h>
#include <setupapi.h>
#include <cfgmgr32.h>
#include <newdev.h>
#include <initguid.h>
#include <devpkey.h>
#include <sddl.h>
#include <wincrypt.h>
#include <cstdio>
#include <cwctype>
#include <string>
#include <vector>
#pragma comment(lib,"setupapi.lib")
#pragma comment(lib,"newdev.lib")
#pragma comment(lib,"cfgmgr32.lib")
#pragma comment(lib,"advapi32.lib")
#pragma comment(lib,"ole32.lib")
static FILE* out = stdout;
static const wchar_t kGuid[] = L"{6B3D1F0A-7C52-4E0B-9A41-2E5D8F1C7A90}";
static const GUID kUsbDevice = {0x88BAE032,0x5A81,0x49f0,{0xBC,0x3D,0xA4,0xFF,0x13,0x82,0x16,0xD6}};
static std::wstring upper(std::wstring s){ for(auto& c:s) c=(wchar_t)towupper(c); return s; }
static std::vector<std::wstring> multi(HDEVINFO s, SP_DEVINFO_DATA& d, DWORD prop){
    std::vector<BYTE> b(8192); DWORD t{},n{}; std::vector<std::wstring> r;
    if(!SetupDiGetDeviceRegistryPropertyW(s,&d,prop,&t,b.data(),(DWORD)b.size()-4,&n)) return r;
    for(auto p=(const wchar_t*)b.data(); *p; p+=wcslen(p)+1) r.push_back(p); return r;
}
static std::wstring text(HDEVINFO s, SP_DEVINFO_DATA& d, DWORD prop){ auto v=multi(s,d,prop); return v.empty()?L"":v[0]; }
static std::wstring inf(HDEVINFO s, SP_DEVINFO_DATA& d){
    wchar_t b[260]{}; DEVPROPTYPE t{}; SetupDiGetDevicePropertyW(s,&d,&DEVPKEY_Device_DriverInfPath,&t,(PBYTE)b,sizeof b-2,nullptr,0); return b;
}
static ULONG problem(SP_DEVINFO_DATA& d){ ULONG st{},p{}; CM_Get_DevNode_Status(&st,&p,d.DevInst,0); return (st&DN_HAS_PROBLEM)?p:0; }
static bool isVideo(HDEVINFO s, SP_DEVINFO_DATA& d){
    for(auto& c: multi(s,d,SPDRP_COMPATIBLEIDS)) if(upper(c).find(L"USB\\CLASS_FF&SUBCLASS_2A")==0) return true; return false;
}
static void show(const wchar_t* tag, HDEVINFO s, SP_DEVINFO_DATA& d){
    fwprintf(out,L"%ls servicio=%ls inf=%ls problema=%lu video=%d\n",tag,text(s,d,SPDRP_SERVICE).c_str(),inf(s,d).c_str(),problem(d),isVideo(s,d)); fflush(out);
}
static void setGuid(HDEVINFO s, SP_DEVINFO_DATA& d, bool on){
    HKEY k=SetupDiCreateDevRegKeyW(s,&d,DICS_FLAG_GLOBAL,0,DIREG_DEV,nullptr,nullptr);
    if(k==INVALID_HANDLE_VALUE){ fwprintf(out,L"regkey error=%lu\n",GetLastError()); return; }
    if(on){ std::wstring v(kGuid); v.push_back(0); v.push_back(0); RegSetValueExW(k,L"DeviceInterfaceGUIDs",0,REG_MULTI_SZ,(const BYTE*)v.data(),(DWORD)((v.size())*2)); }
    else RegDeleteValueW(k,L"DeviceInterfaceGUIDs");
    RegCloseKey(k);
}
static int install(HDEVINFO s, SP_DEVINFO_DATA& d){
    if(!isVideo(s,d)){ fwprintf(out,L"La interfaz presente no es la de video (FF/2A). Sin cambios.\n"); return 3; }
    if(upper(text(s,d,SPDRP_SERVICE))==L"WINUSB" && !problem(d)){ setGuid(s,d,true); fwprintf(out,L"Ya usa WinUSB.\n"); return 0; }
    const auto oldClass=text(s,d,SPDRP_CLASSGUID);
    wchar_t cls[40]{}; StringFromGUID2(kUsbDevice,cls,40);
    SetupDiSetDeviceRegistryPropertyW(s,&d,SPDRP_CLASSGUID,(const BYTE*)cls,(DWORD)(wcslen(cls)+1)*2);
    d.ClassGuid=kUsbDevice;
    auto undo=[&]{ if(!oldClass.empty()) SetupDiSetDeviceRegistryPropertyW(s,&d,SPDRP_CLASSGUID,(const BYTE*)oldClass.c_str(),(DWORD)(oldClass.size()+1)*2); setGuid(s,d,false); };
    SP_DEVINSTALL_PARAMS_W p{}; p.cbSize=sizeof p; SetupDiGetDeviceInstallParamsW(s,&d,&p);
    p.Flags|=DI_ENUMSINGLEINF; p.FlagsEx|=DI_FLAGSEX_ALLOWEXCLUDEDDRVS;
    GetWindowsDirectoryW(p.DriverPath,MAX_PATH); wcscat_s(p.DriverPath,L"\\INF\\winusb.inf");
    if(!SetupDiSetDeviceInstallParamsW(s,&d,&p)||!SetupDiBuildDriverInfoList(s,&d,SPDIT_CLASSDRIVER)){ fwprintf(out,L"lista error=%lu\n",GetLastError()); undo(); return 4; }
    SP_DRVINFO_DATA_W v{}; v.cbSize=sizeof v; bool found=false;
    for(DWORD i=0; SetupDiEnumDriverInfoW(s,&d,SPDIT_CLASSDRIVER,i,&v); ++i){
        std::vector<BYTE> b(4096); auto det=(PSP_DRVINFO_DETAIL_DATA_W)b.data(); det->cbSize=sizeof(SP_DRVINFO_DETAIL_DATA_W);
        SetupDiGetDriverInfoDetailW(s,&d,&v,det,(DWORD)b.size(),nullptr);
        const auto ids = upper(det->HardwareID);
        if(ids.find(L"USB\\MS_COMP_WINUSB")!=std::wstring::npos){ found=true; break; }
        v.cbSize=sizeof v;
    }
    if(!found){ fwprintf(out,L"No se encontro WinUSB en winusb.inf\n"); undo(); return 5; }
    setGuid(s,d,true); BOOL reboot=FALSE;
    if(!DiInstallDevice(nullptr,s,&d,&v,0,&reboot)){ fwprintf(out,L"DiInstallDevice error=0x%08lX\n",GetLastError()); undo(); return 6; }
    setGuid(s,d,true); fwprintf(out,L"WinUSB asignado, reinicio=%d\n",reboot); return 0;
}
static int restore(HDEVINFO s, SP_DEVINFO_DATA& d){
    setGuid(s,d,false);
    ULONG st{},pr{};
    if(CM_Get_DevNode_Status(&st,&pr,d.DevInst,0)==CR_NO_SUCH_DEVNODE){
        // El iPhone no esta en modo video: se quita solo la asignacion guardada (no el
        // paquete de controlador) y Windows volvera a elegir el de Apple la proxima vez.
        BOOL rb=FALSE; if(!DiUninstallDevice(nullptr,s,&d,0,&rb)){ fwprintf(out,L"quitar asignacion error=0x%08lX\n",GetLastError()); return 9; }
        fwprintf(out,L"Asignacion WinUSB eliminada; Windows usara el controlador de Apple.\n"); return 0;
    }
    if(!SetupDiBuildDriverInfoList(s,&d,SPDIT_COMPATDRIVER)||!SetupDiCallClassInstaller(DIF_SELECTBESTCOMPATDRV,s,&d)){ fwprintf(out,L"mejor controlador error=0x%08lX\n",GetLastError()); return 7; }
    SP_DRVINFO_DATA_W v{}; v.cbSize=sizeof v; BOOL reboot=FALSE;
    if(!SetupDiGetSelectedDriverW(s,&d,&v)||!DiInstallDevice(nullptr,s,&d,&v,0,&reboot)){ fwprintf(out,L"restaurar error=0x%08lX\n",GetLastError()); return 8; }
    fwprintf(out,L"Restaurado: %ls, reinicio=%d\n",v.Description,reboot); return 0;
}
// ---- Tarea que mantiene la asignacion ----
// Corre como SYSTEM, asi que el ejecutable vive en Archivos de programa (solo lo cambia un
// administrador), la orden es fija y el usuario solo puede leer e iniciar la tarea.
static const wchar_t kTask[] = L"iPhone Mirror Pro - Controlador";
static std::wstring taskDir(){ // del registro de la maquina: una variable de entorno la podria cambiar el usuario
    wchar_t p[MAX_PATH]{}; DWORD n=sizeof p-2; if(RegGetValueW(HKEY_LOCAL_MACHINE,L"SOFTWARE\\Microsoft\\Windows\\CurrentVersion",L"ProgramFilesDir",RRF_RT_REG_SZ,nullptr,p,&n)) return {};
    return std::wstring(p)+L"\\iPhone Mirror Pro Controlador";
}
static int system32(const wchar_t* program, const std::wstring& args, DWORD wait){
    wchar_t sys[MAX_PATH]{}; GetSystemDirectoryW(sys,MAX_PATH); const auto exe=std::wstring(sys)+L"\\"+program; auto line=L"\""+exe+L"\" "+args;
    STARTUPINFOW si{}; si.cb=sizeof si; PROCESS_INFORMATION pi{}; if(!CreateProcessW(exe.c_str(),line.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,sys,&si,&pi)) return -1;
    DWORD rc=(DWORD)-1; WaitForSingleObject(pi.hProcess,wait); GetExitCodeProcess(pi.hProcess,&rc); CloseHandle(pi.hThread); CloseHandle(pi.hProcess); return (int)rc;
}
static int schtasks(const std::wstring& args){ return system32(L"schtasks.exe",args,30000); }
static int autoOff(){
    const auto name=L"/tn \""+std::wstring(kTask)+L"\""; const bool had=schtasks(L"/query "+name)==0; const int r=had?schtasks(L"/delete /f "+name):0;
    const auto dir=taskDir(); if(!dir.empty()&&!r){ for(auto x:{L"\\IMPDriver.exe",L"\\controlador.log",L"\\tarea.xml"}) DeleteFileW((dir+x).c_str()); RemoveDirectoryW(dir.c_str()); }
    fwprintf(out,L"tarea eliminada=%d rc=%d\n",had,r); return r?11:0;
}
static int autoOn(const wchar_t* sid){
    PSID check{}; if(!ConvertStringSidToSidW(sid,&check)){ fwprintf(out,L"SID no valido\n"); return 12; }
    LPWSTR clean{}; ConvertSidToStringSidW(check,&clean); const std::wstring who=clean; LocalFree(clean); LocalFree(check);
    const auto dir=taskDir(), exe=dir+L"\\IMPDriver.exe", file=dir+L"\\tarea.xml"; std::wstring self(32768,0); self.resize(GetModuleFileNameW(nullptr,self.data(),32767));
    if(dir.empty()||(!CreateDirectoryW(dir.c_str(),nullptr)&&GetLastError()!=ERROR_ALREADY_EXISTS)||!CopyFileW(self.c_str(),exe.c_str(),FALSE)){ fwprintf(out,L"copiar error=%lu\n",GetLastError()); return 13; }
    const std::wstring xml=L"\xFEFF<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo>"
        L"<SecurityDescriptor>D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;"+who+L")</SecurityDescriptor>"
        L"<Description>Asigna WinUSB a la interfaz de video del iPhone cuando iPhone Mirror Pro lo pide. Se quita en los Ajustes de la app o al desinstalarla.</Description></RegistrationInfo>"
        L"<Principals><Principal id=\"A\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
        L"<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT1M</ExecutionTimeLimit><Priority>4</Priority></Settings>"
        L"<Actions Context=\"A\"><Exec><Command>\""+exe+L"\"</Command><Arguments>install \""+dir+L"\\controlador.log\"</Arguments></Exec></Actions></Task>";
    HANDLE h=CreateFileW(file.c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,0,nullptr); DWORD n{}; if(h==INVALID_HANDLE_VALUE) return 13;
    WriteFile(h,xml.data(),(DWORD)(xml.size()*2),&n,nullptr); CloseHandle(h);
    const int r=schtasks(L"/create /f /tn \""+std::wstring(kTask)+L"\" /xml \""+file+L"\""); DeleteFileW(file.c_str());
    fwprintf(out,L"tarea creada rc=%d\n",r); if(r){ DeleteFileW(exe.c_str()); RemoveDirectoryW(dir.c_str()); return 14; } return 0;
}
// ---- Preparar el PC desde el instalador, con un solo permiso de administrador ----
// Solo se instalan estos dos paquetes exactos, reconocidos por su SHA-256.
static const wchar_t kUsbDk[] = L"91f6f695e1e13c656024e6d3b55620bf08d8835ef05ee0496935ba6bb62466a5"; // UsbDk 1.0.22 x64, Red Hat
static const wchar_t kApple[] = L"b60533fb54e7bd81ffc52d99678a9cce04e58cb54a76281bd7b1309f20d360e9"; // Apple Mobile Device Support 19.4.0.10 x64, Apple
static std::wstring sha256(HANDLE h){
    HCRYPTPROV p{}; HCRYPTHASH k{}; std::wstring r; if(!CryptAcquireContextW(&p,nullptr,nullptr,PROV_RSA_AES,CRYPT_VERIFYCONTEXT)) return r;
    if(CryptCreateHash(p,CALG_SHA_256,0,0,&k)){
        std::vector<BYTE> b(1<<16); DWORD n{}; bool ok; while((ok=ReadFile(h,b.data(),(DWORD)b.size(),&n,nullptr))&&n) if(!CryptHashData(k,b.data(),n,0)){ ok=false; break; }
        BYTE d[32]; DWORD s=sizeof d; if(ok&&CryptGetHashParam(k,HP_HASHVAL,d,&s,0)) for(BYTE x:d){ wchar_t c[3]; swprintf_s(c,L"%02x",x); r+=c; }
        CryptDestroyHash(k);
    }
    CryptReleaseContext(p,0); return r;
}
static bool reboot3010=false;
static bool msi(const wchar_t* file, const wchar_t* expected){
    // Abierto sin permitir escribir ni borrar: lo comprobado es lo que se instala.
    HANDLE h=CreateFileW(file,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,0,nullptr); if(h==INVALID_HANDLE_VALUE){ fwprintf(out,L"abrir error=%lu\n",GetLastError()); return false; }
    int r=-1; if(sha256(h)!=expected) fwprintf(out,L"el archivo no es el esperado\n"); else for(int i=0;i<10;++i){ r=system32(L"msiexec.exe",L"/i \""+std::wstring(file)+L"\" /qn /norestart",600000); if(r!=1618) break; Sleep(6000); } // 1618: hay otra instalacion en marcha
    CloseHandle(h); fwprintf(out,L"msi rc=%d\n",r); fflush(out); if(r==3010||r==1641) reboot3010=true; return r==0||r==3010||r==1641||r==1638;
}
static bool usbdkFiles(){ wchar_t p[MAX_PATH]{}; GetSystemDirectoryW(p,MAX_PATH); return GetFileAttributesW((std::wstring(p)+L"\\UsbDkHelper.dll").c_str())!=INVALID_FILE_ATTRIBUTES; }
/// Al desinstalar UsbDk puede quedar su servicio sin los archivos, y entonces no se deja instalar de nuevo.
/// Devuelve true si habia restos.
static bool usbdkOrphan(){
    if(usbdkFiles()) return false;
    SC_HANDLE m=OpenSCManagerW(nullptr,nullptr,SC_MANAGER_CONNECT), s=m?OpenServiceW(m,L"UsbDk",SERVICE_STOP|SERVICE_QUERY_STATUS|DELETE):nullptr; const bool r=s!=nullptr; SERVICE_STATUS st{};
    if(s){
        ControlService(s,SERVICE_CONTROL_STOP,&st); for(int i=0;i<20&&QueryServiceStatus(s,&st)&&st.dwCurrentState!=SERVICE_STOPPED;++i) Sleep(250);
        const BOOL del=DeleteService(s); fwprintf(out,L"restos de UsbDk: estado=%lu borrado=%d error=%lu\n",st.dwCurrentState,del,del?0:GetLastError()); CloseServiceHandle(s);
    }
    if(m) CloseServiceHandle(m); if(r) Sleep(1000); return r;
}
/// Para o inicia el servicio clasico de Apple. Al pararlo devuelve si estaba en marcha.
static bool appleService(bool start){
    SC_HANDLE m=OpenSCManagerW(nullptr,nullptr,SC_MANAGER_CONNECT), s=m?OpenServiceW(m,L"Apple Mobile Device Service",SERVICE_START|SERVICE_STOP|SERVICE_QUERY_STATUS):nullptr; bool r=false; SERVICE_STATUS st{};
    if(s){
        if(start) r=StartServiceW(s,0,nullptr);
        else if(QueryServiceStatus(s,&st)&&st.dwCurrentState!=SERVICE_STOPPED){ r=true; ControlService(s,SERVICE_CONTROL_STOP,&st); for(int i=0;i<60&&QueryServiceStatus(s,&st)&&st.dwCurrentState!=SERVICE_STOPPED;++i) Sleep(250); }
        CloseServiceHandle(s);
    }
    if(m) CloseServiceHandle(m); return r;
}
/// UsbDk solo contesta si Windows lo ha enganchado al concentrador USB.
static bool usbdkWorks(){
    wchar_t p[MAX_PATH]{}; GetSystemDirectoryW(p,MAX_PATH); HMODULE m=LoadLibraryExW((std::wstring(p)+L"\\UsbDkHelper.dll").c_str(),nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32); if(!m) return false;
    auto list=(BOOL(WINAPI*)(void**,ULONG*))GetProcAddress(m,"UsbDk_GetDevicesList"); auto release=(void(WINAPI*)(void*))GetProcAddress(m,"UsbDk_ReleaseDevicesList"); bool ok=false;
    for(int i=0;list&&!ok&&i<20;++i){ void* d{}; ULONG n{}; ok=list(&d,&n); if(ok){ if(d&&release) release(d); } else Sleep(500); }
    FreeLibrary(m); fwprintf(out,L"usbdk responde=%d\n",ok); return ok;
}
/// Devuelve la suma de lo que fallo (1 UsbDk, 2 Apple, 4 multimedia, 8 tarea) y 256 si hace falta reiniciar.
static int prepare(const wchar_t* sid, const wchar_t* usbdk, const wchar_t* apple, const wchar_t* media){
    auto on=[](const wchar_t* s){ return wcscmp(s,L"-")!=0; }; int bad=0;
    // UsbDk va primero y con el servicio de Apple parado: si este tiene abierto el USB, Windows no deja
    // reiniciar el concentrador y UsbDk queda instalado pero sin funcionar.
    if(on(usbdk)){
        const bool was=appleService(false), orphan=usbdkOrphan();
        if(!msi(usbdk,kUsbDk)){ bad|=1; if(orphan) reboot3010=true; } else if(!usbdkWorks()){ fwprintf(out,L"UsbDk no responde: hace falta reiniciar\n"); reboot3010=true; }
        if(was) appleService(true);
    }
    if(on(apple)){
        if(!msi(apple,kApple)) bad|=2;
        else if(appleService(false)) appleService(true);
    }
    if(on(media)){ const int r=system32(L"dism.exe",L"/online /quiet /norestart /add-capability /capabilityname:Media.MediaFeaturePack~~~~0.0.1.0",1200000); fwprintf(out,L"multimedia rc=%d\n",r); if(r==3010) reboot3010=true; else if(r) bad|=4; }
    if(on(sid)&&autoOn(sid)) bad|=8;
    return bad|(reboot3010?256:0);
}
int wmain(int c, wchar_t** a){
    if(c<2) return 1; const std::wstring cmd=a[1]; if(c>2) _wfopen_s(&out,a[2],L"w, ccs=UTF-8"); if(!out) return 2;
    if(cmd==L"preparar"){ const int r=c>6?prepare(a[3],a[4],a[5],a[6]):16; fwprintf(out,L"rc=%d\n",r); if(out!=stdout) fclose(out); return r; }
    if(cmd==L"auto"||cmd==L"auto-off"||cmd==L"restore"){
        const int r=cmd==L"auto"?(c>3?autoOn(a[3]):1):autoOff();
        if(cmd!=L"restore"&&(r||cmd==L"auto-off")){ fwprintf(out,L"rc=%d\n",r); return r; }
    }
    const bool assign=cmd==L"install"||cmd==L"auto";
    HDEVINFO s=SetupDiGetClassDevsW(nullptr,L"USB",nullptr,DIGCF_ALLCLASSES|(cmd==L"restore"?0:DIGCF_PRESENT));
    SP_DEVINFO_DATA d{}; d.cbSize=sizeof d; int rc=2, n=0;
    for(DWORD i=0; SetupDiEnumDeviceInfo(s,i,&d); ++i){
        wchar_t id[512]{}; SetupDiGetDeviceInstanceIdW(s,&d,id,512,nullptr);
        // La interfaz de video se reconoce por su clase; el numero puede cambiar entre modelos de iPhone.
        const auto u=upper(id); if(u.find(L"USB\\VID_05AC&PID_12")!=0||u.find(L"&MI_")==std::wstring::npos||(!isVideo(s,d)&&u.find(L"PID_12A8&MI_02\\")==std::wstring::npos)) continue;
        ++n; show(L"antes:",s,d);
        rc = assign?install(s,d): cmd==L"restore"?restore(s,d):0;
        if(assign){ Sleep(1500); show(L"despues:",s,d); }
    }
    if(!n) fwprintf(out,L"Interfaz de video no presente\n"); fwprintf(out,L"rc=%d\n",rc); if(out!=stdout) fclose(out);
    SetupDiDestroyDeviceInfoList(s); return rc;
}
