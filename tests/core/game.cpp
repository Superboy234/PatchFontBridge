// Imports several supported hosts, one of them on demand, and a DLL next to it.
#include <windows.h>
#include <winhttp.h>
#include <dsound.h>
extern "C" __declspec(dllimport) int Neighbour();
int wmain(int argc, wchar_t**) {
    DWORD unused;
    if (argc > 9) {
        IDirectSound* sound;
        DirectSoundCreate(0, &sound, 0);
        return WinHttpCheckPlatform() + Neighbour();
    }
    return GetFileVersionInfoSizeW(L"kernel32.dll", &unused) ? 0 : 1;
}
