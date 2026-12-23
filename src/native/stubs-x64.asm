; Forwarding stubs (x64).
;
; An export enters its stub, which jumps through one table slot. A slot starts out pointing at the
; thunk with the same number; the thunk resolves the export, the resolver stores the real address
; in the slot, and the thunk continues through it. From then on the thunk is never used again.

INCLUDE stubs.inc

EXTERN  ResolveSlot:PROC
PUBLIC  gSlots
PUBLIC  PfbTemplate

STUB_SIZE   EQU 8
THUNK_SIZE  EQU 24

.code

ALIGN 16
Stubs LABEL BYTE
slot = 0
REPT PROXY_SLOTS
    jmp     QWORD PTR [gSlots + slot * 8]
    DB      2 DUP (0CCh)
    slot = slot + 1
ENDM
StubsEnd LABEL BYTE
.ERRNZ (StubsEnd - Stubs) - (PROXY_SLOTS * STUB_SIZE)

; The return address left by CALL is followed by LEA, not by the jump: the unwinder takes a jump
; at the return address for an epilogue and would then read the slot number as a return address.
THUNK MACRO number
    DB      68h                     ; push imm32
    DD      number
    call    ResolveThunk
    lea     rsp, [rsp + 8]          ; keeps the flags
    jmp     QWORD PTR [gSlots + number * 8]
    DB      3 DUP (0CCh)
ENDM

; One unwind record covers every thunk: they all have the slot number on the stack during the call.
ALIGN 16
Thunks PROC FRAME
    DB      68h
    DD      0
    .allocstack 8
    .endprolog
    call    ResolveThunk
    lea     rsp, [rsp + 8]
    jmp     QWORD PTR [gSlots]
    DB      3 DUP (0CCh)
slot = 1
REPT PROXY_SLOTS - 1
    THUNK   %slot
    slot = slot + 1
ENDM
ThunksEnd LABEL BYTE
Thunks ENDP
.ERRNZ (ThunksEnd - Thunks) - (PROXY_SLOTS * THUNK_SIZE)

; Calls ResolveSlot(slot number) with everything the real function may take as input preserved.
; Entry: [rsp] return address into the thunk, [rsp+8] slot number.
ALIGN 16
ResolveThunk PROC FRAME
    push    rbp
    .pushreg rbp
    mov     rbp, rsp
    .setframe rbp, 0
    .endprolog
    pushfq
    sub     rsp, 0C0h
    and     rsp, -16
    cld
    mov     [rsp + 20h], rax
    mov     [rsp + 28h], rcx
    mov     [rsp + 30h], rdx
    mov     [rsp + 38h], r8
    mov     [rsp + 40h], r9
    mov     [rsp + 48h], r10
    mov     [rsp + 50h], r11
    movaps  [rsp + 60h], xmm0
    movaps  [rsp + 70h], xmm1
    movaps  [rsp + 80h], xmm2
    movaps  [rsp + 90h], xmm3
    movaps  [rsp + 0A0h], xmm4
    movaps  [rsp + 0B0h], xmm5
    mov     ecx, DWORD PTR [rbp + 16]
    call    ResolveSlot
    movaps  xmm0, [rsp + 60h]
    movaps  xmm1, [rsp + 70h]
    movaps  xmm2, [rsp + 80h]
    movaps  xmm3, [rsp + 90h]
    movaps  xmm4, [rsp + 0A0h]
    movaps  xmm5, [rsp + 0B0h]
    mov     rax, [rsp + 20h]
    mov     rcx, [rsp + 28h]
    mov     rdx, [rsp + 30h]
    mov     r8,  [rsp + 38h]
    mov     r9,  [rsp + 40h]
    mov     r10, [rsp + 48h]
    mov     r11, [rsp + 50h]
    lea     rsp, [rbp - 8]
    popfq
    pop     rbp
    ret
ResolveThunk ENDP

.data

ALIGN 16
gSlots LABEL QWORD
slot = 0
REPT PROXY_SLOTS
    DQ      OFFSET Thunks + slot * THUNK_SIZE
    slot = slot + 1
ENDM

.const

ALIGN 4
PfbTemplate LABEL DWORD
    DD      DESCRIPTOR_MAGIC
    DD      DESCRIPTOR_VERSION
    DD      PROXY_SLOTS
    DD      IMAGEREL Stubs
    DD      STUB_SIZE

END
