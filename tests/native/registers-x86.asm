; CallWithPattern (checks.exe) and Capture plus F0..F199 (fake.dll). See registers.h.
.686
.model flat, C

IFDEF CALLER
.code
CallWithPattern PROC
    push    ebp
    mov     ebp, esp
    push    ebx
    push    esi
    push    edi
    mov     eax, [ebp + 12]
    push    DWORD PTR [eax + 24]
    popfd
    mov     ecx, [eax + 4]
    mov     edx, [eax + 8]
    mov     ebx, [eax + 12]
    mov     esi, [eax + 16]
    mov     edi, [eax + 20]
    mov     eax, [eax]
    call    DWORD PTR [ebp + 8]
    cld
    sub     [eax + 28], esp         ; relative to the caller, so that calls can be compared
    pop     edi
    pop     esi
    pop     ebx
    pop     ebp
    ret
CallWithPattern ENDP
ELSE
.data
captured DD 8 DUP (0)
.code
Capture PROC
    mov     [captured], eax
    mov     [captured + 4], ecx
    mov     [captured + 8], edx
    mov     [captured + 12], ebx
    mov     [captured + 16], esi
    mov     [captured + 20], edi
    mov     [captured + 28], esp
    pushfd
    pop     [captured + 24]
    lea     eax, captured
    ret
Capture ENDP
NUMBERED MACRO number
    PUBLIC F&number
F&number PROC
    mov     eax, number
    ret
F&number ENDP
ENDM
number = 0
REPT 200
    NUMBERED %number
    number = number + 1
ENDM
ENDIF
END
