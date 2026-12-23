; Shared by both architectures. The builder reads these values from the PfbTemplate descriptor,
; so changing them only needs a rebuild of the templates.

PROXY_SLOTS         EQU 1024        ; functions one proxy can forward
DESCRIPTOR_MAGIC    EQU 54424650h   ; "PFBT"
DESCRIPTOR_VERSION  EQU 1
