// A windowless program that imports version.dll like many games do.
// NO_HOST builds one that imports nothing the tool could use.
#include <windows.h>

int WINAPI wWinMain(HINSTANCE, HINSTANCE, LPWSTR, int) {
#ifndef NO_HOST
    wchar_t file[MAX_PATH + 16];
    if (!GetSystemDirectoryW(file, MAX_PATH)) return 1;
    lstrcatW(file, L"\\kernel32.dll");
    DWORD unused = 0;
    if (!GetFileVersionInfoSizeW(file, &unused)) return 2;
    Sleep(1500);
#endif
    return 0;
}
