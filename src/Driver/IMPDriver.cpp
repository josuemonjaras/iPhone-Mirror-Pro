// SPDX-License-Identifier: GPL-3.0-only
// iPhone Mirror Pro - asigna WinUSB (incluido en Windows) SOLO a la interfaz de
// video del iPhone (clase FF, subclase 2A) y permite devolverla al controlador de Apple.
//   IMPDriver status | install [log] | restore [log]
#include <windows.h>
#include <setupapi.h>
#include <cfgmgr32.h>
#include <newdev.h>
#include <initguid.h>
#include <devpkey.h>
#include <cstdio>
#include <cwctype>
#include <string>
#include <vector>
#pragma comment(lib,"setupapi.lib")
#pragma comment(lib,"newdev.lib")
#pragma comment(lib,"cfgmgr32.lib")
#pragma comment(lib,"advapi32.lib")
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
int wmain(int c, wchar_t** a){
    if(c<2) return 1; const std::wstring cmd=a[1]; if(c>2) _wfopen_s(&out,a[2],L"w, ccs=UTF-8"); if(!out) return 2;
    HDEVINFO s=SetupDiGetClassDevsW(nullptr,L"USB",nullptr,DIGCF_ALLCLASSES|(cmd==L"restore"?0:DIGCF_PRESENT));
    SP_DEVINFO_DATA d{}; d.cbSize=sizeof d; int rc=2, n=0;
    for(DWORD i=0; SetupDiEnumDeviceInfo(s,i,&d); ++i){
        wchar_t id[512]{}; SetupDiGetDeviceInstanceIdW(s,&d,id,512,nullptr);
        if(upper(id).find(L"USB\\VID_05AC&PID_12A8&MI_02\\")!=0) continue;
        ++n; show(L"antes:",s,d);
        rc = cmd==L"install"?install(s,d): cmd==L"restore"?restore(s,d):0;
        if(cmd==L"install"){ Sleep(1500); show(L"despues:",s,d); }
    }
    if(!n) fwprintf(out,L"Interfaz MI_02 no presente\n"); fwprintf(out,L"rc=%d\n",rc); if(out!=stdout) fclose(out);
    SetupDiDestroyDeviceInfoList(s); return rc;
}
