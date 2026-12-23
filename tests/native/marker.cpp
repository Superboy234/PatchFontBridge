// Built as the stand-in for SimpleFontHook (winmm.dll) and as the localization patch.
// Records in the environment which thread loaded it and whether SimpleFontHook came first.
//   HELPER        a DLL that the patch built with NEEDS_HELPER imports
#include <windows.h>

#ifdef HELPER
extern "C" __declspec(dllexport) void HelperAnchor() {}
#endif
#ifdef NEEDS_HELPER
extern "C" __declspec(dllimport) void HelperAnchor();
extern "C" __declspec(dllexport) void UseHelper() { HelperAnchor(); }
#endif

BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID) {
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
#if defined(HELPER)
#elif defined(FONT_HOOK)
    SetEnvironmentVariableW(L"PFB_TEST_FONT", L"loaded");
#else
    wchar_t value[16];
    if (GetEnvironmentVariableW(L"PFB_TEST_FONT", value, 16)) SetEnvironmentVariableW(L"PFB_TEST_ORDER", L"ok");
    wsprintfW(value, L"%lu", GetCurrentThreadId());
    SetEnvironmentVariableW(L"PFB_TEST_PATCH", value);
#endif
    return TRUE;
}
