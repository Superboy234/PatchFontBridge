// A DLL that only carries strings: FONT_HOOK has the ones SimpleFontHook contains, otherwise just its name.
#ifdef FONT_HOOK
extern "C" __declspec(dllexport) extern const wchar_t Ini[] = L"FontHook.ini";
extern "C" __declspec(dllexport) extern const char Key[] = "PickerShowOnStartup";
#else
extern "C" __declspec(dllexport) extern const char Name[] = "SimpleFontHook";
#endif
extern "C" __declspec(dllexport) int Neighbour() { return 0; }
