// A "system DLL" with functions that reveal what a proxy does to their arguments.
#include <windows.h>

extern "C" double __stdcall Mixed(int a, double b, int c, float d, __int64 e, double f, int g, double h, const int* i) {
    return a + b * 2 + c * 4 + d * 8 + e * 16.0 + f * 32 + g * 64 + h * 128 + *i * 256;
}
extern "C" int __fastcall Fast(int a, int b, int c, int d) { return a * 1000 + b * 100 + c * 10 + d; }
extern "C" DWORD __stdcall ReadLastError() { return GetLastError(); }
extern "C" int __stdcall Add(int a, int b) { return a + b; }
extern "C" int __stdcall Hidden(int a) { return a + 7; }
extern "C" int __stdcall Alias(int a, int b) { return a - b; }
extern "C" int __stdcall Missing() { return 1; }
#ifdef WITH_DATA
extern "C" int Variable = 5;
#endif

BOOL WINAPI DllMain(HINSTANCE, DWORD, LPVOID) { return TRUE; }
