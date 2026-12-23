// Checks that load a generated proxy at run time. Usage: checks <check> <proxy> [arguments]
#include <windows.h>
#include <imagehlp.h>
#include <stdio.h>
#include <string.h>
#include <vector>
#include "registers.h"

#define CHECK(condition) \
    do { if (!(condition)) { printf("FAILED line %d: %s (error %lu)\n", __LINE__, #condition, GetLastError()); fflush(stdout); return 1; } } while (0)

typedef int(__stdcall* Int0)();
typedef int(__stdcall* Int1)(int);
typedef int(__stdcall* Int2)(int, int);
typedef int(__fastcall* FastCall)(int, int, int, int);
typedef double(__stdcall* MixedCall)(int, double, int, float, __int64, double, int, double, const int*);
typedef DWORD(WINAPI* VersionSize)(LPCWSTR, LPDWORD);

template <class T> static T Get(HMODULE module, const char* name) { return reinterpret_cast<T>(GetProcAddress(module, name)); }

static const IMAGE_NT_HEADERS* Headers(HMODULE module) {
    const BYTE* base = reinterpret_cast<const BYTE*>(module);
    return reinterpret_cast<const IMAGE_NT_HEADERS*>(base + reinterpret_cast<const IMAGE_DOS_HEADER*>(base)->e_lfanew);
}

static bool Inside(HMODULE module, const void* address) {
    const BYTE* base = reinterpret_cast<const BYTE*>(module);
    return address >= base && address < base + Headers(module)->OptionalHeader.SizeOfImage;
}

// The table slot a stub jumps through, or null when the stub is not a single indirect jump.
static void* volatile* SlotOf(FARPROC stub) {
    const BYTE* code = reinterpret_cast<const BYTE*>(stub);
    if (code[0] != 0xFF || code[1] != 0x25) return nullptr;
    LONG displacement = *reinterpret_cast<const LONG*>(code + 2);
#ifdef _WIN64
    return reinterpret_cast<void* volatile*>(const_cast<BYTE*>(code + 6 + displacement));
#else
    return reinterpret_cast<void* volatile*>(displacement);
#endif
}

static bool Unresolved(HMODULE proxy, const char* name) {
    void* volatile* slot = SlotOf(GetProcAddress(proxy, name));
    return slot && Inside(proxy, *slot);
}

static bool WaitForPatch() {
    wchar_t value[16];
    for (int i = 0; i < 6000; ++i) {
        if (GetEnvironmentVariableW(L"PFB_TEST_PATCH", value, 16)) return true;
        Sleep(10);
    }
    return false;
}

static int Dynamic(const wchar_t* path) {
    for (int i = 0; i < 3; ++i) {
        HMODULE module = LoadLibraryW(path);
        CHECK(module);
        CHECK(FreeLibrary(module));
    }
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    CHECK(WaitForPatch());
    wchar_t value[16];
    CHECK(GetEnvironmentVariableW(L"PFB_TEST_ORDER", value, 16));
    DWORD unused;
    CHECK(Get<VersionSize>(proxy, "GetFileVersionInfoSizeW")(L"kernel32.dll", &unused));
    Sleep(200);     // the log line follows the patch
    return 0;
}

static const wchar_t* gProxyPath;
static int gInsideResult = -1;

static int RegistersPreserved() {
    HMODULE proxy = LoadLibraryW(gProxyPath);
    CHECK(proxy);

    Registers pattern;
    BYTE* bytes = reinterpret_cast<BYTE*>(&pattern);
    for (size_t i = 0; i < sizeof(pattern); ++i) bytes[i] = static_cast<BYTE>(i * 37 + 11);
    // Every status flag plus the direction flag, which a caller should not set but may.
    const unsigned flags = 0x8D5 | 0x400 | 0x202;
    pattern.flags = flags;

    CHECK(Unresolved(proxy, "Capture"));
    void* stub = reinterpret_cast<void*>(GetProcAddress(proxy, "Capture"));
    const Registers first = *CallWithPattern(stub, &pattern);
    CHECK(!Unresolved(proxy, "Capture"));
    void* target = *SlotOf(GetProcAddress(proxy, "Capture"));
    const Registers direct = *CallWithPattern(target, &pattern);
    const Registers second = *CallWithPattern(stub, &pattern);
    CHECK(!memcmp(&first, &direct, sizeof(first)));
    CHECK(!memcmp(&second, &direct, sizeof(second)));
    CHECK((direct.flags & 0xCD5) == 0xCD5);
    CHECK(!memcmp(&first, &pattern, offsetof(Registers, flags)));
#ifdef _WIN64
    CHECK(first.rsp == 0 - sizeof(void*));
    CHECK(!memcmp(first.xmm, pattern.xmm, sizeof(pattern.xmm)));
#else
    CHECK(first.esp == 0 - sizeof(void*));
#endif

    const int last = 9;
    const double expected = 1 + 2.5 * 2 + 3 * 4 + 4.5 * 8 + 5000000000.0 * 16 + 6.25 * 32 + 7 * 64 + 8.125 * 128 + 9 * 256;
    CHECK(Unresolved(proxy, "Mixed") && Unresolved(proxy, "Fast") && Unresolved(proxy, "ReadLastError"));
    for (int pass = 0; pass < 2; ++pass) {
        CHECK(Get<MixedCall>(proxy, "Mixed")(1, 2.5, 3, 4.5f, 5000000000LL, 6.25, 7, 8.125, &last) == expected);
        CHECK(Get<FastCall>(proxy, "Fast")(1, 2, 3, 4) == 1234);
        SetLastError(0xCAFE);
        CHECK(Get<Int0>(proxy, "ReadLastError")() == 0xCAFE);
        CHECK(GetLastError() == 0xCAFE);
    }
    return 0;
}

// Called from the DllMain of callback.dll. The proxy's worker cannot start before that returns, so
// every slot still leads to its thunk.
extern "C" __declspec(dllexport) void __cdecl InsideDllMain() { gInsideResult = RegistersPreserved(); }

static int InDllMain(const wchar_t* path, const wchar_t* callbackDll) {
    gProxyPath = path;
    CHECK(LoadLibraryW(callbackDll));
    CHECK(gInsideResult == 0);
    CHECK(WaitForPatch());
    return 0;
}

// The export table of the fake DLL has gaps, a nameless ordinal, a second name for Add and a forwarder.
static int Table(const wchar_t* path) {
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    CHECK(Get<Int2>(proxy, "Add")(2, 3) == 5);
    CHECK(Get<Int2>(proxy, "Alias")(2, 3) == 5);
    CHECK(GetProcAddress(proxy, "Alias") == GetProcAddress(proxy, "Add"));
    CHECK(reinterpret_cast<Int1>(GetProcAddress(proxy, MAKEINTRESOURCEA(40)))(1) == 8);
    CHECK(!GetProcAddress(proxy, MAKEINTRESOURCEA(39)));
    CHECK(!GetProcAddress(proxy, "Hidden"));
    CHECK(WaitForPatch());
    CHECK(Unresolved(proxy, "Tick"));
    CHECK(Get<ULONGLONG(WINAPI*)()>(proxy, "Tick")() > 0);
    CHECK(!Unresolved(proxy, "Tick"));
    return 0;
}

static int CallMissing(const wchar_t* path) {
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    CHECK(Get<Int2>(proxy, "Add")(2, 3) == 5);
    CHECK(WaitForPatch());
    CHECK(Get<Int2>(proxy, "Add")(2, 3) == 5);
    CHECK(GetProcAddress(proxy, "Missing"));
    printf("calling the missing export\n");
    fflush(stdout);
    Get<Int0>(proxy, "Missing")();
    return 0;       // must not be reached
}

struct ThreadJob {
    HANDLE start;
    FARPROC functions[200];
    LONG errors;
};

static DWORD WINAPI CallAll(void* parameter) {
    ThreadJob* job = static_cast<ThreadJob*>(parameter);
    WaitForSingleObject(job->start, INFINITE);
    for (int i = 0; i < 200; ++i) {
        SetLastError(i + 1);
        if (reinterpret_cast<Int0>(job->functions[i])() != i || GetLastError() != static_cast<DWORD>(i + 1)) InterlockedIncrement(&job->errors);
    }
    return 0;
}

static int Threads(const wchar_t* path) {
    static ThreadJob job;
    job.start = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HANDLE threads[MAXIMUM_WAIT_OBJECTS];
    for (HANDLE& thread : threads) CHECK(thread = CreateThread(nullptr, 0, CallAll, &job, 0, nullptr));
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    for (int i = 0; i < 200; ++i) {
        char name[8];
        sprintf_s(name, "F%d", i);
        CHECK(job.functions[i] = GetProcAddress(proxy, name));
    }
    SetEvent(job.start);
    CHECK(WaitForMultipleObjects(MAXIMUM_WAIT_OBJECTS, threads, TRUE, 120000) == WAIT_OBJECT_0);
    CHECK(job.errors == 0);
    return 0;
}

struct StackJob {
    HANDLE ready, start;
    VersionSize function;
    SIZE_T keep, left;
    DWORD result;
};

static __declspec(noinline) void CallWithLittleStack(StackJob* job) {
    ULONG_PTR low, high;
    GetCurrentThreadStackLimits(&low, &high);
    char here;
    SIZE_T left = reinterpret_cast<ULONG_PTR>(&here) - low;
    if (job->keep && left > job->keep) {
        volatile char* burn = static_cast<volatile char*>(_alloca(left - job->keep));
        burn[0] = 1;
        left = reinterpret_cast<ULONG_PTR>(burn) - low;
    }
    job->left = left;
    SetEvent(job->ready);
    WaitForSingleObject(job->start, INFINITE);
    DWORD unused;
    job->result = job->function(L"kernel32.dll", &unused);
}

static DWORD WINAPI SmallStackThread(void* parameter) {
    CallWithLittleStack(static_cast<StackJob*>(parameter));
    return 0;
}

// Returns 3 when the proxy's worker resolved the export first; the script then tries again.
static int SmallStack(const wchar_t* path, int keepKilobytes) {
    StackJob job = {};
    job.ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    job.start = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    job.keep = keepKilobytes * 1024;
    HANDLE thread = CreateThread(nullptr, 16 * 1024, SmallStackThread, &job, STACK_SIZE_PARAM_IS_A_RESERVATION, nullptr);
    CHECK(thread);
    WaitForSingleObject(job.ready, INFINITE);
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    job.function = Get<VersionSize>(proxy, "GetFileVersionInfoSizeW");
    bool thunk = Unresolved(proxy, "GetFileVersionInfoSizeW");
    SetEvent(job.start);
    CHECK(WaitForSingleObject(thread, 120000) == WAIT_OBJECT_0);
    CHECK(job.result);
    printf("stack left before the call: %lu bytes%s\n", static_cast<unsigned long>(job.left), thunk ? "" : " (already resolved)");
    return thunk ? 0 : 3;
}

struct LockerJob {
    wchar_t path[1024];
};

static DWORD WINAPI LoadLockers(void* parameter) {
    LockerJob* job = static_cast<LockerJob*>(parameter);
    for (int i = 0; i < 5; ++i) {
        HMODULE module = LoadLibraryW(job->path);
        if (!module) return 1;
        FreeLibrary(module);
    }
    return 0;
}

// DLLs that call the proxied API from DllMain, loaded while the proxy's worker is busy. A proxy that
// waits for its worker inside a stub hangs here. TerminateProcess, because a hung loader lock also
// blocks a normal exit.
static int Deadlock(const wchar_t* path, const wchar_t* lockers) {
    LockerJob jobs[4];
    HANDLE threads[4];
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    for (int i = 0; i < 4; ++i) {
        swprintf_s(jobs[i].path, L"%s\\locker%d.dll", lockers, i);
        CHECK(threads[i] = CreateThread(nullptr, 0, LoadLockers, &jobs[i], 0, nullptr));
    }
    if (WaitForMultipleObjects(4, threads, TRUE, 20000) != WAIT_OBJECT_0) TerminateProcess(GetCurrentProcess(), 99);
    for (HANDLE thread : threads) {
        DWORD code;
        CHECK(GetExitCodeThread(thread, &code) && code == 0);
    }
    return 0;
}

static int CheckFile(const wchar_t* path) {
    DWORD stored = 0, computed = 1;
    CHECK(MapFileAndCheckSumW(path, &stored, &computed) == CHECKSUM_SUCCESS);
    CHECK(stored == computed);
    WIN32_FILE_ATTRIBUTE_DATA file;
    CHECK(GetFileAttributesExW(path, GetFileExInfoStandard, &file));
    HMODULE image = GetModuleHandleW(path);
    CHECK(image);
    const IMAGE_NT_HEADERS* nt = Headers(image);
    const DWORD alignment = nt->OptionalHeader.SectionAlignment, fileAlignment = nt->OptionalHeader.FileAlignment;
    const IMAGE_SECTION_HEADER* section = IMAGE_FIRST_SECTION(nt);
    DWORD address = alignment, raw = nt->OptionalHeader.SizeOfHeaders;
    CHECK(reinterpret_cast<const BYTE*>(section + nt->FileHeader.NumberOfSections) <= reinterpret_cast<const BYTE*>(image) + nt->OptionalHeader.SizeOfHeaders);
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; ++i, ++section) {
        const DWORD access = section->Characteristics;
        CHECK(!((access & IMAGE_SCN_MEM_WRITE) && (access & IMAGE_SCN_MEM_EXECUTE)));
        CHECK(section->VirtualAddress == address);
        CHECK(section->PointerToRawData == raw && section->SizeOfRawData % fileAlignment == 0);
        address = (section->VirtualAddress + section->Misc.VirtualSize + alignment - 1) / alignment * alignment;
        raw += section->SizeOfRawData;
    }
    CHECK(nt->OptionalHeader.SizeOfImage == address);
    CHECK(file.nFileSizeHigh == 0 && file.nFileSizeLow == raw);
    return 0;
}

// Compares every export of a proxy for a real system DLL. The list has one "ordinal name" per line,
// "-" for exports without a name. The proxy starts in Early mode, so its slots are already filled.
static int Exports(const wchar_t* path, const wchar_t* systemPath, const wchar_t* listPath) {
    HMODULE proxy = LoadLibraryW(path);
    CHECK(proxy);
    HMODULE system = LoadLibraryExW(systemPath, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    CHECK(system && system != proxy);
    FILE* list = nullptr;
    CHECK(!_wfopen_s(&list, listPath, L"r"));
    int total = 0, resolved = 0, lazy = 0, unavailable = 0;
    unsigned ordinal;
    static char name[4200];
    while (fscanf_s(list, "%u %4199s", &ordinal, name, static_cast<unsigned>(sizeof(name))) == 2) {
        ++total;
        const bool named = strcmp(name, "-") != 0;
        FARPROC stub = GetProcAddress(proxy, MAKEINTRESOURCEA(ordinal));
        if (!stub || (named && GetProcAddress(proxy, name) != stub)) {
            printf("proxy export %u %s does not resolve\n", ordinal, name);
            return 1;
        }
        void* volatile* slot = SlotOf(stub);
        CHECK(slot && Inside(proxy, reinterpret_cast<const void*>(stub)));
        void* expected = reinterpret_cast<void*>(named ? GetProcAddress(system, name) : GetProcAddress(system, MAKEINTRESOURCEA(ordinal)));
        void* actual = *slot;
        if (!Inside(proxy, actual)) {
            if (actual != expected) {
                printf("export %u %s leads to the wrong function\n", ordinal, name);
                return 1;
            }
            ++resolved;
        } else if (expected) {
            ++lazy;             // forwarded by the system DLL, resolved on its first call
        } else {
            ++unavailable;      // the system DLL cannot provide it either
        }
    }
    fclose(list);
    CHECK(total > 0);
    if (CheckFile(path)) return 1;
    printf("exports=%d resolved=%d forwarded=%d unavailable=%d\n", total, resolved, lazy, unavailable);
    return 0;
}

int wmain(int argc, wchar_t** argv) {
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    if (argc < 3) return 2;
    const wchar_t* check = argv[1];
    if (!wcscmp(check, L"dynamic")) return Dynamic(argv[2]);
    if (!wcscmp(check, L"registers") && argc > 3) return InDllMain(argv[2], argv[3]);
    if (!wcscmp(check, L"table")) return Table(argv[2]);
    if (!wcscmp(check, L"missing")) return CallMissing(argv[2]);
    if (!wcscmp(check, L"threads")) return Threads(argv[2]);
    if (!wcscmp(check, L"stack") && argc > 3) return SmallStack(argv[2], _wtoi(argv[3]));
    if (!wcscmp(check, L"deadlock") && argc > 3) return Deadlock(argv[2], argv[3]);
    if (!wcscmp(check, L"exports") && argc > 4) return Exports(argv[2], argv[3], argv[4]);
    return 2;
}
