; CallWithPattern (checks.exe) and Capture plus F0..F199 (fake.dll). See registers.h.

IFDEF CALLER
.code
CallWithPattern PROC FRAME
    push    rbx
    .pushreg rbx
    push    rsi
    .pushreg rsi
    push    rdi
    .pushreg rdi
    push    r12
    .pushreg r12
    sub     rsp, 28h
    .allocstack 28h
    .endprolog
    mov     r12, rcx
    mov     rax, rdx
    push    QWORD PTR [rax + 50h]
    popfq
    movups  xmm0, [rax + 60h]
    movups  xmm1, [rax + 70h]
    movups  xmm2, [rax + 80h]
    movups  xmm3, [rax + 90h]
    movups  xmm4, [rax + 0A0h]
    movups  xmm5, [rax + 0B0h]
    mov     rcx, [rax + 08h]
    mov     rdx, [rax + 10h]
    mov     r8,  [rax + 18h]
    mov     r9,  [rax + 20h]
    mov     r10, [rax + 28h]
    mov     r11, [rax + 30h]
    mov     rbx, [rax + 38h]
    mov     rsi, [rax + 40h]
    mov     rdi, [rax + 48h]
    mov     rax, [rax]
    call    r12
    cld
    sub     [rax + 58h], rsp        ; relative to the caller, so that calls can be compared
    add     rsp, 28h
    pop     r12
    pop     rdi
    pop     rsi
    pop     rbx
    ret
CallWithPattern ENDP
ELSE
.data
ALIGN 16
captured DQ 24 DUP (0)
.code
Capture PROC
    mov     [captured], rax
    mov     [captured + 08h], rcx
    mov     [captured + 10h], rdx
    mov     [captured + 18h], r8
    mov     [captured + 20h], r9
    mov     [captured + 28h], r10
    mov     [captured + 30h], r11
    mov     [captured + 38h], rbx
    mov     [captured + 40h], rsi
    mov     [captured + 48h], rdi
    mov     [captured + 58h], rsp
    movups  XMMWORD PTR [captured + 60h], xmm0
    movups  XMMWORD PTR [captured + 70h], xmm1
    movups  XMMWORD PTR [captured + 80h], xmm2
    movups  XMMWORD PTR [captured + 90h], xmm3
    movups  XMMWORD PTR [captured + 0A0h], xmm4
    movups  XMMWORD PTR [captured + 0B0h], xmm5
    pushfq
    pop     [captured + 50h]
    lea     rax, captured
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
