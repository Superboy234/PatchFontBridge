; Forwarding stubs (x86). See stubs-x64.asm for how stubs, thunks and slots work together.

.686
.model flat

INCLUDE stubs.inc

EXTERN  _ResolveSlot@4:PROC
PUBLIC  _gSlots
PUBLIC  _PfbTemplate

STUB_SIZE   EQU 8
THUNK_SIZE  EQU 16

.code

ALIGN 16
Stubs LABEL BYTE
slot = 0
REPT PROXY_SLOTS
    jmp     DWORD PTR [_gSlots + slot * 4]
    DB      2 DUP (0CCh)
    slot = slot + 1
ENDM
StubsEnd LABEL BYTE
.ERRNZ (StubsEnd - Stubs) - (PROXY_SLOTS * STUB_SIZE)

ALIGN 16
Thunks LABEL BYTE
slot = 0
REPT PROXY_SLOTS
    DB      68h                     ; push imm32
    DD      slot
    call    ResolveThunk
    jmp     DWORD PTR [_gSlots + slot * 4]
    slot = slot + 1
ENDM
ThunksEnd LABEL BYTE
.ERRNZ (ThunksEnd - Thunks) - (PROXY_SLOTS * THUNK_SIZE)

; Calls ResolveSlot(slot number) with every register and flag preserved (fastcall and thiscall
; functions take arguments in ecx and edx). Removes the slot number from the stack.
ALIGN 16
ResolveThunk PROC
    push    ebp
    mov     ebp, esp
    pushfd
    pushad
    cld
    push    DWORD PTR [ebp + 8]
    call    _ResolveSlot@4
    popad
    popfd
    pop     ebp
    ret     4
ResolveThunk ENDP

.data

ALIGN 16
_gSlots LABEL DWORD
slot = 0
REPT PROXY_SLOTS
    DD      OFFSET Thunks + slot * THUNK_SIZE
    slot = slot + 1
ENDM

.const

ALIGN 4
_PfbTemplate LABEL DWORD
    DD      DESCRIPTOR_MAGIC
    DD      DESCRIPTOR_VERSION
    DD      PROXY_SLOTS
    DD      IMAGEREL Stubs
    DD      STUB_SIZE

END
