// Stand-in for a game that imports version.dll. Arguments: the expected startup mode.
#include <windows.h>
#include <stdio.h>
#include <string>
#include <vector>

#ifdef ALERTABLE
extern "C" __declspec(dllimport) void LockerAnchor();
#endif

static wchar_t gPatchThreadAtEntry[16];

// Counts the threads that ran code of this program. Before the entry point nothing is ready for that.
static volatile LONG gThreads;
static void NTAPI OnThread(PVOID, DWORD reason, PVOID) { if (reason == DLL_THREAD_ATTACH) InterlockedIncrement(&gThreads); }
#pragma section(".CRT$XLB", read)
extern "C" __declspec(allocate(".CRT$XLB")) const PIMAGE_TLS_CALLBACK gThreadCallback = OnThread;
#ifdef _WIN64
#pragma comment(linker, "/INCLUDE:_tls_used /INCLUDE:gThreadCallback")
#else
#pragma comment(linker, "/INCLUDE:__tls_used /INCLUDE:_gThreadCallback")
#endif

#ifdef THREAD_LOCAL
// Constructed on every new thread, on the heap of the C runtime.
static thread_local std::string gName("long enough to need the heap, on every thread of the program");
#endif

extern "C" int wmainCRTStartup();

// The process entry point: nothing of the program has run before this line.
extern "C" int RawEntry() {
    GetEnvironmentVariableW(L"PFB_TEST_PATCH", gPatchThreadAtEntry, 16);
    return wmainCRTStartup();
}

static bool Is(const wchar_t* variable, const wchar_t* expected) {
    wchar_t value[64];
    return GetEnvironmentVariableW(variable, value, 64) && !wcscmp(value, expected);
}

int wmain(int argc, wchar_t** argv) {
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
#ifdef ALERTABLE
    LockerAnchor();
    if (!Is(L"PFB_TEST_ALERTABLE", L"ok")) return 20;
#endif
    const wchar_t* mode = argc > 1 ? argv[1] : L"entry";
    if (!wcscmp(mode, L"entry") || !wcscmp(mode, L"early")) {
        if (!gPatchThreadAtEntry[0]) return 10;
        wchar_t main[16];
        swprintf_s(main, L"%lu", GetCurrentThreadId());
        if (wcscmp(main, gPatchThreadAtEntry)) return 11;
    }

    wchar_t file[MAX_PATH];
    GetSystemDirectoryW(file, MAX_PATH);
    wcscat_s(file, L"\\kernel32.dll");
    DWORD unused = 0, size = GetFileVersionInfoSizeW(file, &unused);
    if (!size) return 12;
    std::vector<BYTE> buffer(size);
    if (!GetFileVersionInfoExW(FILE_VER_GET_NEUTRAL, file, 0, size, &buffer[0])) return 13;
    VS_FIXEDFILEINFO* info = nullptr;
    UINT bytes = 0;
    if (!VerQueryValueW(&buffer[0], L"\\", reinterpret_cast<void**>(&info), &bytes) || info->dwSignature != 0xFEEF04BD) return 14;

    wchar_t value[16];
    for (int i = 0; i < 6000 && !GetEnvironmentVariableW(L"PFB_TEST_PATCH", value, 16); ++i) Sleep(10);
    if (!GetEnvironmentVariableW(L"PFB_TEST_PATCH", value, 16)) return 15;
    if (!Is(L"PFB_TEST_ORDER", L"ok")) return 16;
    // The log line is written right after the patch has loaded.
    if (argc > 2) {
        for (int i = 0; i < 6000 && GetFileAttributesW(argv[2]) == INVALID_FILE_ATTRIBUTES; ++i) Sleep(10);
        Sleep(50);
    }
    if (!wcscmp(mode, L"entry") && gThreads) return 17;
#ifdef THREAD_LOCAL
    if (gName.size() < 20) return 18;
#endif
    return 0;
}
