// Stands in for a localization patch. MARK makes every build a different file.
#include <windows.h>

extern "C" __declspec(dllexport) const char* PatchMark() { return MARK; }
BOOL WINAPI DllMain(HINSTANCE, DWORD, LPVOID) { return TRUE; }
