// Three small DLLs that do something inside DllMain, that is while holding the loader lock:
//   (default)      calls the proxied version.dll
//   ALERTABLE      also delivers pending APCs there, which must not make the proxy load the patch
//   CALLBACK_HOST  runs the InsideDllMain function exported by checks.exe
#include <windows.h>

BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID) {
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
#ifdef CALLBACK_HOST
    FARPROC callback = GetProcAddress(GetModuleHandleW(nullptr), "InsideDllMain");
    if (callback) callback();
#else
    DWORD unused;
    if (!GetFileVersionInfoSizeW(L"kernel32.dll", &unused)) return FALSE;
#endif
#ifdef ALERTABLE
    SleepEx(0, TRUE);
    wchar_t value[16];
    SetEnvironmentVariableW(L"PFB_TEST_ALERTABLE",
        GetEnvironmentVariableW(L"PFB_TEST_PATCH", value, 16) ? L"patch loaded under the loader lock" : L"ok");
#endif
    return TRUE;
}

extern "C" __declspec(dllexport) void LockerAnchor() {}
