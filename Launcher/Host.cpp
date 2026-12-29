// Small Windows front end for the SDK's framework-dependent single-file
// bundle. .NET itself resolves versions, loads assemblies and runs Main.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <array>
#include <hostfxr.h>
#include <string>
#include <filesystem>

namespace fs=std::filesystem;

// Standard .NET single-file header marker. The SDK's GenerateBundle task
// fills the offset when combining the native host and application.
static const volatile struct {
    int64_t offset;
    unsigned char marker[32];
} bundle={0,{
    0x8b,0x12,0x02,0xb9,0x6a,0x61,0x20,0x38,0x72,0x7b,0x93,0x02,0x14,0xd7,0xa0,0x32,
    0x13,0xf5,0xb9,0xe6,0xef,0xae,0x33,0x18,0xee,0x3b,0x2d,0xce,0x24,0xb3,0x6a,0xae
}};

constexpr auto title=L"ScreenFamiliars";
constexpr auto download=L"https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";

static int missing(bool test)
{
    if(test)return 10;
    int yes=MessageBoxW(nullptr,
        L"ScreenFamiliars needs the Microsoft .NET 10 Desktop Runtime (x64).\n\n"
        L"Open the official Microsoft download in your browser?\n\n"
        L"Run Microsoft's installer, then open ScreenFamiliars again. "
        L"Choose No to leave everything as it is.",
        title,MB_YESNO | MB_ICONINFORMATION);
    if(yes==IDYES && reinterpret_cast<INT_PTR>(ShellExecuteW(nullptr,L"open",download,nullptr,nullptr,SW_SHOWNORMAL))<=32)
        MessageBoxW(nullptr,download,title,MB_OK|MB_ICONINFORMATION);
    return 10;
}

// Follow the Windows x64 runtime search order. The chosen hostfxr still
// performs the actual application and Desktop Runtime version checks.
static fs::path runtimeRoot()
{
    wchar_t path[32768];
    for(auto key:{L"DOTNET_ROOT_X64",L"DOTNET_ROOT"}){
        auto n=GetEnvironmentVariableW(key,path,_countof(path));
        if(n && n<_countof(path) && fs::path(path).is_absolute())return path;
    }
    DWORD bytes=sizeof(path);
    if(RegGetValueW(HKEY_LOCAL_MACHINE,
        L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64",L"InstallLocation",
        RRF_RT_REG_SZ|RRF_SUBKEY_WOW6432KEY,nullptr,path,&bytes)==ERROR_SUCCESS
        && fs::path(path).is_absolute())return path;
    auto n=GetEnvironmentVariableW(L"ProgramFiles",path,_countof(path));
    if(n && n<_countof(path) && fs::path(path).is_absolute())return fs::path(path)/L"dotnet";
    return {};
}

static fs::path resolveHost(const fs::path& root)
{
    if(root.empty())return {};
    std::array<unsigned,3> best{};
    fs::path dll;
    std::error_code ec;
    for(fs::directory_iterator it(root/L"host"/L"fxr",ec),end;!ec && it!=end;it.increment(ec)){
        std::array<unsigned,3> ver{};
        wchar_t extra;
        auto dir=it->path();
        if(swscanf_s(dir.filename().c_str(),L"%u.%u.%u%c",&ver[0],&ver[1],&ver[2],&extra,1u)!=3)continue;
        if(ver[0]>=10 && ver>best && fs::is_regular_file(dir/L"hostfxr.dll",ec)){
            best=ver;
            dll=dir/L"hostfxr.dll";
        }
    }
    return dll;
}

int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR,int)
{
    int count=0;
    wchar_t** args=CommandLineToArgvW(GetCommandLineW(),&count);
    if(!args)return 11;
    bool test=count>1 && wcscmp(args[1],L"--check-runtime")==0;
    wchar_t host[32768];
    auto length=GetModuleFileNameW(nullptr,host,_countof(host));
    if(!length || length>=_countof(host))return 12;
    const auto root=runtimeRoot();
    const auto fxr=resolveHost(root);
    if(fxr.empty())return missing(test);
    auto module=LoadLibraryExW(fxr.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
    auto run=module?reinterpret_cast<hostfxr_main_bundle_startupinfo_fn>(
        GetProcAddress(module,"hostfxr_main_bundle_startupinfo")):nullptr;
    if(!run)return missing(test);
    auto assembly=fs::path(host).parent_path()/L"ScreenFamiliars.dll";
    args[0]=host;
    const auto result=run(count,const_cast<const wchar_t**>(args),host,root.c_str(),assembly.c_str(),bundle.offset);
    LocalFree(args);
    // FrameworkMissingFailure and FrameworkCompatFailure.
    if(result==int(0x80008096) || result==int(0x8000809c))return missing(test);
    if(result<0 && !test)
        MessageBoxW(nullptr,L"ScreenFamiliars could not start. Please check the .NET Desktop Runtime and your copy of the app.",title,MB_OK|MB_ICONERROR);
    return result;
}
