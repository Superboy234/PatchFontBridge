// Test program for the bundled SimpleFontHook winmm.dll.
// Prints one "name=value" line per result. Exit code 0 means the mode completed.
// Built twice: fixture.exe loads winmm.dll as a normal import, like a game;
// dynamic.exe (NO_IMPORT) does not, so that it can load and unload it.
#define NOMINMAX
#include <windows.h>
#include <mmsystem.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <string>
#include <vector>
#include <map>

#pragma warning(disable : 4505) // Each of the two programs uses only some of the tests.

static std::wstring ExeFolder() {
    wchar_t path[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, path, MAX_PATH);
    std::wstring text(path);
    return text.substr(0, text.find_last_of(L'\\') + 1);
}

static int Fail(const char* what) {
    printf("error=%s gle=%lu\n", what, GetLastError());
    return 1;
}

// --- Exports ---------------------------------------------------------------

struct Exports {
    std::map<std::string, WORD> names;
    std::vector<WORD> unnamed;
};

static Exports ReadExports(HMODULE module) {
    Exports result;
    BYTE* base = reinterpret_cast<BYTE*>(module);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + reinterpret_cast<IMAGE_DOS_HEADER*>(base)->e_lfanew);
    auto& entry = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_EXPORT];
    auto directory = reinterpret_cast<IMAGE_EXPORT_DIRECTORY*>(base + entry.VirtualAddress);
    auto functions = reinterpret_cast<DWORD*>(base + directory->AddressOfFunctions);
    auto names = reinterpret_cast<DWORD*>(base + directory->AddressOfNames);
    auto ordinals = reinterpret_cast<WORD*>(base + directory->AddressOfNameOrdinals);
    std::vector<bool> named(directory->NumberOfFunctions);
    for (DWORD i = 0; i < directory->NumberOfNames; ++i) {
        result.names[reinterpret_cast<char*>(base + names[i])] = static_cast<WORD>(directory->Base + ordinals[i]);
        named[ordinals[i]] = true;
    }
    for (DWORD i = 0; i < directory->NumberOfFunctions; ++i)
        if (functions[i] && !named[i]) result.unnamed.push_back(static_cast<WORD>(directory->Base + i));
    return result;
}

static int TestExports(const std::wstring& ourPath) {
    wchar_t systemPath[MAX_PATH] = {};
    GetSystemDirectoryW(systemPath, MAX_PATH);
    HMODULE system = LoadLibraryW((std::wstring(systemPath) + L"\\winmm.dll").c_str());
    HMODULE ours = LoadLibraryW(ourPath.c_str());
    if (!system || !ours || system == ours) return Fail("load");

    Exports expected = ReadExports(system), actual = ReadExports(ours);
    int missing = 0, ordinal = 0, unresolved = 0;
    for (auto& item : expected.names) {
        auto found = actual.names.find(item.first);
        if (found == actual.names.end()) { printf("missing_name=%s\n", item.first.c_str()); ++missing; continue; }
        if (found->second != item.second) { printf("ordinal_name=%s\n", item.first.c_str()); ++ordinal; }
        FARPROC byName = GetProcAddress(ours, item.first.c_str());
        FARPROC byOrdinal = GetProcAddress(ours, MAKEINTRESOURCEA(item.second));
        bool good = byName && byName == byOrdinal;
#ifdef _WIN64
        good = good && byName == GetProcAddress(system, item.first.c_str());
#endif
        if (!good) { printf("unresolved_name=%s\n", item.first.c_str()); ++unresolved; }
    }
    for (WORD number : expected.unnamed)
        if (!GetProcAddress(ours, MAKEINTRESOURCEA(number))) { printf("missing_ordinal=%u\n", number); ++missing; }
    printf("system=%u\nours=%u\n", (unsigned)(expected.names.size() + expected.unnamed.size()),
        (unsigned)(actual.names.size() + actual.unnamed.size()));
    printf("missing=%d\nordinal_mismatch=%d\nunresolved=%d\n", missing, ordinal, unresolved);

    // Calls with zero to six stack arguments, by name and by ordinal.
    int bad = 0;
    auto check = [&](const char* name, bool ok) { if (!ok) { printf("call_failed=%s\n", name); ++bad; } };
    auto timeOurs = reinterpret_cast<DWORD(WINAPI*)()>(GetProcAddress(ours, "timeGetTime"));
    auto timeOrdinal = reinterpret_cast<DWORD(WINAPI*)()>(GetProcAddress(ours, MAKEINTRESOURCEA(expected.names["timeGetTime"])));
    auto timeSystem = reinterpret_cast<DWORD(WINAPI*)()>(GetProcAddress(system, "timeGetTime"));
    DWORD now = timeSystem();
    check("timeGetTime", timeOurs() - now < 5000);
    check("timeGetTime by ordinal", timeOrdinal() - now < 5000);
    auto period = reinterpret_cast<MMRESULT(WINAPI*)(UINT)>(GetProcAddress(ours, "timeBeginPeriod"));
    auto endPeriod = reinterpret_cast<MMRESULT(WINAPI*)(UINT)>(GetProcAddress(ours, "timeEndPeriod"));
    check("timeBeginPeriod", period(0) == TIMERR_NOCANDO && period(5) == TIMERR_NOERROR && endPeriod(5) == TIMERR_NOERROR);
    TIMECAPS capsOurs = {}, capsSystem = {};
    auto caps = [](HMODULE module) { return reinterpret_cast<MMRESULT(WINAPI*)(LPTIMECAPS, UINT)>(GetProcAddress(module, "timeGetDevCaps")); };
    check("timeGetDevCaps", caps(ours)(&capsOurs, sizeof(capsOurs)) == caps(system)(&capsSystem, sizeof(capsSystem)) &&
        memcmp(&capsOurs, &capsSystem, sizeof(capsOurs)) == 0);
    wchar_t textOurs[128] = {}, textSystem[128] = {};
    auto errorText = [](HMODULE module) { return reinterpret_cast<BOOL(WINAPI*)(MCIERROR, LPWSTR, UINT)>(GetProcAddress(module, "mciGetErrorStringW")); };
    check("mciGetErrorStringW", errorText(ours)(MCIERR_INVALID_DEVICE_NAME, textOurs, 128) &&
        errorText(system)(MCIERR_INVALID_DEVICE_NAME, textSystem, 128) && wcscmp(textOurs, textSystem) == 0);
    auto fourcc = reinterpret_cast<FOURCC(WINAPI*)(LPCWSTR, UINT)>(GetProcAddress(ours, "mmioStringToFOURCCW"));
    check("mmioStringToFOURCCW", fourcc(L"data", MMIO_TOUPPER) == mmioFOURCC('D', 'A', 'T', 'A'));
    auto waveOpen = reinterpret_cast<MMRESULT(WINAPI*)(HWAVEOUT*, UINT, LPCWAVEFORMATEX, DWORD_PTR, DWORD_PTR, DWORD)>(GetProcAddress(ours, "waveOutOpen"));
    check("waveOutOpen", waveOpen(nullptr, 0x7000, nullptr, 0, 0, 0) != MMSYSERR_NOERROR);
    printf("failed_calls=%d\n", bad);
    return missing || ordinal || unresolved || bad ? 1 : 0;
}

// --- Fonts -----------------------------------------------------------------

static unsigned long long RenderHash(HFONT font) {
    const int width = 640, height = 96;
    BITMAPINFO info = {};
    info.bmiHeader.biSize = sizeof(info.bmiHeader);
    info.bmiHeader.biWidth = width;
    info.bmiHeader.biHeight = -height;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    void* bits = nullptr;
    HDC dc = CreateCompatibleDC(nullptr);
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    HGDIOBJ oldBitmap = SelectObject(dc, bitmap), oldFont = SelectObject(dc, font);
    PatBlt(dc, 0, 0, width, height, WHITENESS);
    static const wchar_t text[] = L"SimpleFontHook 0123 Quick gjpqy @&%";
    ExtTextOutW(dc, 4, 8, 0, nullptr, text, (UINT)wcslen(text), nullptr);
    GdiFlush();
    unsigned long long hash = 1469598103934665603ull;
    for (int i = 0; i < width * height * 4; ++i) hash = (hash ^ static_cast<BYTE*>(bits)[i]) * 1099511628211ull;
    SelectObject(dc, oldFont);
    SelectObject(dc, oldBitmap);
    DeleteObject(bitmap);
    DeleteDC(dc);
    return hash;
}

static int TestFonts(const wchar_t* face) {
    LOGFONTW wide = {};
    wide.lfHeight = -32;
    wide.lfWeight = FW_NORMAL;
    wide.lfCharSet = DEFAULT_CHARSET;
    wide.lfQuality = ANTIALIASED_QUALITY;
    wcsncpy_s(wide.lfFaceName, face, _TRUNCATE);
    LOGFONTA ansi = {};
    memcpy(&ansi, &wide, offsetof(LOGFONTW, lfFaceName));
    WideCharToMultiByte(CP_ACP, 0, wide.lfFaceName, -1, ansi.lfFaceName, LF_FACESIZE, nullptr, nullptr);
    const struct { const char* name; HFONT font; } fonts[] = {
        { "CreateFontIndirectW", CreateFontIndirectW(&wide) },
        { "CreateFontIndirectA", CreateFontIndirectA(&ansi) },
        { "CreateFontW", CreateFontW(-32, 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, ANTIALIASED_QUALITY, 0, wide.lfFaceName) },
        { "CreateFontA", CreateFontA(-32, 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, ANTIALIASED_QUALITY, 0, ansi.lfFaceName) },
    };
    for (auto& item : fonts) {
        if (!item.font) return Fail(item.name);
        printf("%s=%016llx\n", item.name, RenderHash(item.font));
        DeleteObject(item.font);
    }
    return 0;
}

// --- Picker ----------------------------------------------------------------

struct PickerState { int windows; int visible; HWND window; };

static BOOL CALLBACK FindPicker(HWND window, LPARAM parameter) {
    DWORD pid = 0;
    wchar_t name[64] = {};
    GetWindowThreadProcessId(window, &pid);
    GetClassNameW(window, name, 64);
    if (pid != GetCurrentProcessId() || wcscmp(name, L"FontPickerOverlay") != 0) return TRUE;
    PickerState* state = reinterpret_cast<PickerState*>(parameter);
    ++state->windows;
    state->window = window;
    if (IsWindowVisible(window)) ++state->visible;
    return TRUE;
}

static PickerState Picker() {
    PickerState state = {};
    EnumWindows(FindPicker, reinterpret_cast<LPARAM>(&state));
    return state;
}

// Visible for Windows, but outside every monitor and never activated.
static HWND CreateGameWindow() {
    WNDCLASSW windowClass = {};
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = L"SfhTestGame";
    RegisterClassW(&windowClass);
    HWND window = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, windowClass.lpszClassName, L"SFH test",
        WS_POPUP, -20000, -20000, 640, 480, nullptr, nullptr, windowClass.hInstance, nullptr);
    if (window) ShowWindow(window, SW_SHOWNOACTIVATE);
    return window;
}

static void Pump(DWORD milliseconds) {
    for (DWORD start = GetTickCount(); GetTickCount() - start < milliseconds;) {
        MSG message;
        while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&message);
        MsgWaitForMultipleObjects(0, nullptr, FALSE, 50, QS_ALLINPUT);
    }
}

static bool HotkeyTaken(UINT modifiers, UINT key) {
    if (!RegisterHotKey(nullptr, 0x3000, modifiers | MOD_NOREPEAT, key))
        return GetLastError() == ERROR_HOTKEY_ALREADY_REGISTERED;
    UnregisterHotKey(nullptr, 0x3000);
    return false;
}

static bool WaitHotkey(bool taken, UINT modifiers, UINT key, DWORD milliseconds) {
    for (DWORD start = GetTickCount(); GetTickCount() - start < milliseconds; Pump(200))
        if (HotkeyTaken(modifiers, key) == taken) return true;
    return false;
}

// The picker follows the game window: hidden start, hotkey only while a game window exists.
static int TestPicker(UINT key, UINT modifiers, const wchar_t* secondCopy) {
    if (HotkeyTaken(modifiers, key)) return Fail("hotkey in use by another program");
    if (secondCopy) {
        HMODULE second = LoadLibraryW(secondCopy);
        if (!second || second == GetModuleHandleW((ExeFolder() + L"winmm.dll").c_str())) return Fail("second copy");
        auto time = reinterpret_cast<DWORD(WINAPI*)()>(GetProcAddress(second, "timeGetTime"));
        printf("second_forwards=%d\n", time && timeGetTime() - time() < 5000 ? 1 : 0);
    }
    Pump(1500);
    printf("before_window=%d\n", HotkeyTaken(modifiers, key) ? 1 : 0);
    HWND game = CreateGameWindow();
    if (!game) return Fail("window");
    printf("registered=%d\n", WaitHotkey(true, modifiers, key, 90000) ? 1 : 0);
    Pump(1000);
    PickerState state = Picker();
    printf("picker_windows=%d\npicker_visible=%d\n", state.windows, state.visible);
    if (!state.window) return Fail("picker window");
    PostMessageW(state.window, WM_SYSCOMMAND, SC_CLOSE, 0);
    Pump(1500);
    printf("survives_close=%d\n", IsWindow(state.window) && HotkeyTaken(modifiers, key) ? 1 : 0);
    ShowWindow(game, SW_HIDE);
    printf("released=%d\n", WaitHotkey(false, modifiers, key, 30000) ? 1 : 0);
    ShowWindow(game, SW_SHOWNOACTIVATE);
    printf("registered_again=%d\n", WaitHotkey(true, modifiers, key, 30000) ? 1 : 0);
    printf("picker_visible_at_end=%d\n", Picker().visible);
    DestroyWindow(game);
    return 0;
}

// --- Life cycle ------------------------------------------------------------

static int TestUnload(const std::wstring& path) {
    HMODULE module = LoadLibraryW(path.c_str());
    if (!module) return Fail("load");
    FreeLibrary(module);
    FreeLibrary(module);
    printf("still_loaded=%d\n", GetModuleHandleW(path.c_str()) ? 1 : 0);
    HFONT font = CreateFontW(-20, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, 0, 0, L"Arial");
    printf("font_after_unload=%d\n", font ? 1 : 0);
    DeleteObject(font);
    Pump(1500);
    return 0;
}

int wmain(int argc, wchar_t** argv) {
    setvbuf(stdout, nullptr, _IONBF, 0);
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    std::wstring mode = argc > 1 ? argv[1] : L"";
    std::wstring local = ExeFolder() + L"winmm.dll";
#ifdef NO_IMPORT
    if (mode == L"exports") return TestExports(local);
    if (mode == L"unload") return TestUnload(local);
#else
    volatile DWORD now = timeGetTime(); // Keeps the import.
    (void)now;
    if (mode == L"fonts" && argc > 2) return TestFonts(argv[2]);
    if (mode == L"picker" && argc > 3)
        return TestPicker(_wtoi(argv[2]), _wtoi(argv[3]), argc > 4 ? argv[4] : nullptr);
    if (mode == L"exit") return 0;
    if (mode == L"wait" && argc > 2) { Pump(_wtoi(argv[2])); return 0; }
#endif
    return Fail("arguments");
}
