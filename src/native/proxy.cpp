// Runtime of the forwarding proxy. tools/build-templates.ps1 compiles it once per architecture;
// src/ProxyImage.cs then appends the ".pfb" section with the export directory, the slot names and
// the configuration for one system DLL. No CRT: everything here may run inside DllMain or on a
// game thread with a small stack.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <intrin.h>

extern "C" IMAGE_DOS_HEADER __ImageBase;
extern "C" void* volatile gSlots[];     // stubs-*.asm

// The optimizer turns plain loops into calls to these two.
#pragma function(memset, memcpy)
extern "C" void* __cdecl memset(void* target, int value, size_t size) {
    __stosb(static_cast<BYTE*>(target), static_cast<BYTE>(value), size);
    return target;
}
extern "C" void* __cdecl memcpy(void* target, const void* source, size_t size) {
    __movsb(static_cast<BYTE*>(target), static_cast<const BYTE*>(source), size);
    return target;
}

namespace {

const DWORD kConfigMagic = 0x43424650;  // "PFBC"
const DWORD kConfigVersion = 1;

const DWORD kModeEntry = 0;
const DWORD kModeDeferred = 1;
const DWORD kModeEarly = 2;

// Slot table entries: an ordinal, or the RVA of the export's name.
const DWORD kSlotByOrdinal = 0x80000000;
const DWORD kSlotForwarded = 0x40000000;    // the system DLL forwards it to another DLL
const DWORD kSlotValue = 0x3FFFFFFF;

const DWORD kMaxPathChars = 32768;
const LONGLONG kMaxLogBytes = 64 * 1024;

struct Config {
    DWORD magic;
    DWORD version;
    DWORD mode;
    DWORD slotCount;
    DWORD slots;        // RVA of DWORD[slotCount]
    DWORD host;         // RVA of the system DLL's file name (UTF-16)
    DWORD payload;      // RVA of the patch's path relative to this DLL (UTF-16)
    DWORD reserved;
};

const Config* gConfig;
HMODULE volatile gSystem;
volatile LONG gPatchClaimed;

HMODULE Self() { return reinterpret_cast<HMODULE>(&__ImageBase); }

template <class T> const T* AtRva(DWORD rva) {
    return reinterpret_cast<const T*>(reinterpret_cast<const BYTE*>(&__ImageBase) + rva);
}

const Config* FindConfig() {
    const IMAGE_NT_HEADERS* nt = AtRva<IMAGE_NT_HEADERS>(__ImageBase.e_lfanew);
    const IMAGE_SECTION_HEADER* section = IMAGE_FIRST_SECTION(nt);
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; ++i, ++section) {
        const Config* config = AtRva<Config>(section->VirtualAddress);
        if (section->Misc.VirtualSize >= sizeof(Config) && *reinterpret_cast<const DWORD*>(section->Name) == 0x6266702E /* ".pfb" */)
            return config->magic == kConfigMagic && config->version == kConfigVersion ? config : nullptr;
    }
    return nullptr;
}

void Free(void* memory) {
    if (memory) HeapFree(GetProcessHeap(), 0, memory);
}

enum PathBase { SystemFolder, ProxyFolder, ProxyFile };

// Returns base + tail on the heap (null on failure, with the last error set).
wchar_t* MakePath(PathBase base, const wchar_t* tail) {
    const DWORD tailChars = lstrlenW(tail);
    const DWORD prefixChars = 6;    // what "\\?\" or "\\?\UNC\" adds
    wchar_t* buffer = static_cast<wchar_t*>(
        HeapAlloc(GetProcessHeap(), 0, (prefixChars + kMaxPathChars + 1 + tailChars + 1) * sizeof(wchar_t)));
    if (!buffer) {
        SetLastError(ERROR_NOT_ENOUGH_MEMORY);
        return nullptr;
    }
    wchar_t* path = buffer + prefixChars;
    DWORD length = base == SystemFolder ? GetSystemDirectoryW(path, kMaxPathChars)
                                        : GetModuleFileNameW(Self(), path, kMaxPathChars);
    if (!length || length >= kMaxPathChars) {
        Free(buffer);
        SetLastError(ERROR_FILENAME_EXCED_RANGE);
        return nullptr;
    }
    if (base == SystemFolder) {
        if (path[length - 1] != L'\\') path[length++] = L'\\';
    } else if (base == ProxyFolder) {
        while (length && path[length - 1] != L'\\') --length;
    }
    for (DWORD i = 0; i <= tailChars; ++i) path[length + i] = tail[i];

    // Without the prefix, Win32 rejects long paths in processes that are not long-path aware.
    wchar_t* start = path;
    if (length + tailChars >= MAX_PATH) {
        const wchar_t* prefix = nullptr;
        if (path[1] == L':') {
            prefix = L"\\\\?\\";
            start = path - 4;
        } else if (path[0] == L'\\' && path[1] == L'\\' && path[2] != L'?' && path[2] != L'.') {
            prefix = L"\\\\?\\UNC\\";     // replaces the two backslashes before the server name
            start = path - 6;
        }
        for (DWORD i = 0; prefix && prefix[i]; ++i) start[i] = prefix[i];
    }
    DWORD count = 0;
    do buffer[count] = start[count]; while (start[count++]);
    return buffer;
}

class LogLine {
public:
    LogLine() : length_(0) {
        SYSTEMTIME now;
        GetSystemTime(&now);
        Text("utc=");
        Number(now.wYear, 4);
        Text("-"); Number(now.wMonth, 2);
        Text("-"); Number(now.wDay, 2);
        Text("T"); Number(now.wHour, 2);
        Text(":"); Number(now.wMinute, 2);
        Text(":"); Number(now.wSecond, 2);
        Text("Z pid="); Number(GetCurrentProcessId());
        Text(" host="); Wide(AtRva<wchar_t>(gConfig->host));
    }

    void Text(const char* text) {
        while (*text && length_ < kCapacity) text_[length_++] = *text++;
    }

    void Number(DWORD value, int minimumDigits = 1) {
        char digits[10];
        int count = 0;
        do {
            digits[count++] = static_cast<char>('0' + value % 10);
            value /= 10;
        } while (value);
        while (count < minimumDigits) digits[count++] = '0';
        while (count && length_ < kCapacity) text_[length_++] = digits[--count];
    }

    void Wide(const wchar_t* text) {
        int room = static_cast<int>(kCapacity - length_);
        if (room > 0) length_ += WideCharToMultiByte(CP_UTF8, 0, text, lstrlenW(text), text_ + length_, room, nullptr, nullptr);
    }

    void Write() {
        text_[length_++] = '\r';
        text_[length_++] = '\n';
        wchar_t* path = MakePath(ProxyFile, L".proxy.log");
        if (!path) return;
        HANDLE file = Open(path, OPEN_ALWAYS, FILE_APPEND_DATA);
        LARGE_INTEGER size;
        if (file != INVALID_HANDLE_VALUE && GetFileSizeEx(file, &size) && size.QuadPart > kMaxLogBytes) {
            CloseHandle(file);
            file = Open(path, TRUNCATE_EXISTING, GENERIC_WRITE);
        }
        if (file != INVALID_HANDLE_VALUE) {
            DWORD written;
            WriteFile(file, text_, length_, &written, nullptr);
            CloseHandle(file);
        }
        Free(path);
    }

private:
    static HANDLE Open(const wchar_t* path, DWORD disposition, DWORD access) {
        return CreateFileW(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, disposition, FILE_ATTRIBUTE_NORMAL, nullptr);
    }

    static const DWORD kCapacity = 1022;
    char text_[kCapacity + 2];
    DWORD length_;
};

// Safe to run on several threads at once: they all get the same module, and the extra
// references are harmless because the system DLL is never unloaded.
HMODULE SystemModule() {
    HMODULE module = gSystem;
    if (module) return module;
    wchar_t* path = MakePath(SystemFolder, AtRva<wchar_t>(gConfig->host));
    if (!path) return nullptr;
    module = LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!module && GetLastError() == ERROR_INVALID_PARAMETER)   // Windows 7 without KB2533623
        module = LoadLibraryExW(path, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    DWORD error = GetLastError();
    Free(path);
    SetLastError(error);
    if (module) InterlockedExchangePointer(reinterpret_cast<void* volatile*>(&gSystem), module);
    return module;
}

FARPROC FindExport(HMODULE module, DWORD entry) {
    const DWORD value = entry & kSlotValue;
    return GetProcAddress(module, entry & kSlotByOrdinal ? MAKEINTRESOURCEA(value) : AtRva<char>(value));
}

void Publish(DWORD slot, FARPROC target) {
    InterlockedExchangePointer(&gSlots[slot], reinterpret_cast<void*>(target));
}

// Resolves everything up front so that game threads never have to. Exports that cannot be resolved
// keep their thunk and fail only if they are called. Forwarded ones are left alone as well,
// because resolving them would load DLLs the game may never need.
void ResolveAll() {
    HMODULE module = SystemModule();
    if (!module) return;
    const DWORD* slots = AtRva<DWORD>(gConfig->slots);
    for (DWORD i = 0; i < gConfig->slotCount; ++i) {
        if (slots[i] & kSlotForwarded) continue;
        FARPROC target = FindExport(module, slots[i]);
        if (target) Publish(i, target);
    }
}

DWORD LoadBeside(const wchar_t* name) {
    wchar_t* path = MakePath(ProxyFolder, name);
    if (!path) return GetLastError();
    // DLLs the patch needs are searched in its own folder instead of the game's.
    HMODULE module = LoadLibraryExW(path, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    DWORD error = module ? 0 : GetLastError();
    // A patch in a subfolder may need one from the game folder: search both.
    if (error == ERROR_MOD_NOT_FOUND &&
        LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)) error = 0;
    Free(path);
    return error;
}

void LoadPatchOnce(const char* mode) {
    if (InterlockedExchange(&gPatchClaimed, 1)) return;
    ResolveAll();
    const wchar_t* payload = AtRva<wchar_t>(gConfig->payload);
    const DWORD fontError = LoadBeside(L"winmm.dll");
    const DWORD patchError = LoadBeside(payload);

    const wchar_t* name = payload;
    for (const wchar_t* p = payload; *p; ++p) {
        if (*p == L'\\') name = p + 1;
    }
    LogLine line;
    line.Text(" mode="); line.Text(mode);
    line.Text(" payload="); line.Wide(name);
    line.Text(" load_error="); line.Number(patchError);
    line.Text(" font_error="); line.Number(fontError);
    line.Write();
}

// PEB.LoaderLock has been at these offsets in every Windows version since XP.
bool InsideDllMain() {
#ifdef _WIN64
    const BYTE* peb = reinterpret_cast<const BYTE*>(__readgsqword(0x60));
    const CRITICAL_SECTION* loaderLock = *reinterpret_cast<CRITICAL_SECTION* const*>(peb + 0x110);
#else
    const BYTE* peb = reinterpret_cast<const BYTE*>(__readfsdword(0x30));
    const CRITICAL_SECTION* loaderLock = *reinterpret_cast<CRITICAL_SECTION* const*>(peb + 0xA0);
#endif
    return loaderLock && loaderLock->OwningThread == UlongToHandle(GetCurrentThreadId());
}

DWORD WINAPI Worker(void*) {
    LoadPatchOnce("deferred");
    return 0;
}

// Every new thread first runs the TLS callbacks of the EXE. Before the entry point its C runtime is
// not ready for that, and a program with thread_local objects can crash. So Entry mode must not
// start a thread unless it has no other way to load the patch.
void StartWorker() {
    HANDLE worker = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr);
    if (worker) CloseHandle(worker);
}

// Queued during process initialization to the thread that runs it: the main thread, unless whoever
// started the process made another thread run first. The loader's final NtContinue delivers it
// after every DllMain has returned and before that thread's own code runs.
void CALLBACK EntryApc(ULONG_PTR) {
    // A DllMain that waits alertably delivers it too early; loading the patch would then happen
    // under the loader lock.
    if (InsideDllMain()) StartWorker();
    else LoadPatchOnce("entry");
}

__declspec(noreturn) void FailMissingExport(DWORD entry, DWORD error) {
    LogLine line;
    line.Text(gSystem ? " fatal=export_not_found" : " fatal=system_dll_not_loaded");
    line.Text(" export=");
    if (entry & kSlotByOrdinal) {
        line.Text("#");
        line.Number(entry & kSlotValue);
    } else {
        line.Text(AtRva<char>(entry & kSlotValue));
    }
    line.Text(" error="); line.Number(error);
    line.Write();
    RaiseFailFastException(nullptr, nullptr, FAIL_FAST_GENERATE_EXCEPTION_ADDRESS);
    TerminateProcess(GetCurrentProcess(), STATUS_FATAL_APP_EXIT);
    __assume(0);
}

}  // namespace

// Called by the thunks on the first call of an export, possibly under the loader lock and on
// several threads at once. It must not wait for anything and must not load the patch.
extern "C" void __stdcall ResolveSlot(DWORD slot) {
    const DWORD lastError = GetLastError();
    // Another DLL that is initialized earlier can get here before DllMain has run.
    if (!gConfig) gConfig = FindConfig();
    const DWORD entry = AtRva<DWORD>(gConfig->slots)[slot];
    HMODULE module = SystemModule();
    FARPROC target = module ? FindExport(module, entry) : nullptr;
    if (!target) FailMissingExport(entry, GetLastError());
    Publish(slot, target);
    SetLastError(lastError);
}

extern "C" BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID isProcessStart) {
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
    gConfig = FindConfig();
    if (!gConfig) return FALSE;     // the bare template
    DisableThreadLibraryCalls(self);

    // The patch installs hooks and the game may hold resolved addresses, so never unload.
    HMODULE pinned;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
        reinterpret_cast<LPCWSTR>(self), &pinned);

    if (gConfig->mode == kModeEarly) {
        LoadPatchOnce("early");
        return TRUE;
    }
    const bool queued = gConfig->mode == kModeEntry && isProcessStart && QueueUserAPC(EntryApc, GetCurrentThread(), 0);
    if (!queued) StartWorker();
    return TRUE;
}
