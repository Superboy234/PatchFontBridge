// hold <milliseconds> <ready-file> [locked-file]: stays running; the locked file can be read but not replaced.
#include <windows.h>
#include <stdlib.h>
int wmain(int argc, wchar_t** argv) {
    if (argc < 3) return 2;
    if (argc > 3 && CreateFileW(argv[3], GENERIC_READ, FILE_SHARE_READ, 0, OPEN_EXISTING, 0, 0) == INVALID_HANDLE_VALUE) return 1;
    CloseHandle(CreateFileW(argv[2], GENERIC_WRITE, 0, 0, CREATE_ALWAYS, 0, 0));
    Sleep(_wtoi(argv[1]));
    return 0;
}
