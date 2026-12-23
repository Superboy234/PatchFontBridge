#pragma once
// Filled by registers-*.asm; keep the layouts in step.
#ifdef _WIN64
struct Registers {
    // rsp is captured relative to the caller's.
    unsigned __int64 rax, rcx, rdx, r8, r9, r10, r11, rbx, rsi, rdi, flags, rsp;
    unsigned __int64 xmm[12];
};
#else
struct Registers {
    // esp is captured relative to the caller's.
    unsigned eax, ecx, edx, ebx, esi, edi, flags, esp;
};
#endif

// Loads the registers from the pattern, calls the function and returns its result.
extern "C" const Registers* __cdecl CallWithPattern(void* function, const Registers* pattern);
