; =============================================================================
;  abi86.inc - the 32-bit kernels on Windows and Linux from one source (included by every file)
;
;  Both use cdecl: the arguments on the stack, the result in eax (edx:eax), ebx / esi / edi / ebp
;  callee-saved - the bodies are the same. What differs is in the symbols:
;
;    win32 (COFF)   C names carry a leading underscore (_Fullint64AddWIN); calls between the
;                   kernels go straight to them.
;    elf32 (Linux)  no underscore. In a shared library a call to a global (preemptible) symbol
;                   goes through the PLT, and the i386 PLT needs ebx = the GOT - which these
;                   kernels never set. So every entry has a hidden alias (name_int, the same
;                   address, not exported) and the kernels call each other through it: a plain
;                   relative call, no PLT, no text relocation.
;
;  ENTRY name      an exported entry (global, the label; on ELF also name_int)
;  EXTERNK name    a kernel of another file that this one calls or jumps to
;  KREF(name)      the symbol to call / jump to for a kernel (in this file or another)
;
;  (No NASM --prefix _ in the builds any more: the underscore is put here.)
; =============================================================================

%ifndef FULLINT_ABI86_INC
%define FULLINT_ABI86_INC

%ifidn __OUTPUT_FORMAT__, win32
    %define FULLINT_WIN32 1
%endif
; The code section of every kernel file: 64-byte aligned, and every file ends on a 64-byte boundary
; (align 64 at its end), so each kernel's place in the 64-byte lines depends only on its own file.
; On Windows the name .text$zz: the linker merges .text$xx into .text sorted by the suffix, so the
; kernels go after the compiler's code (.text$mn) - a change in a kernel does not move the C++
; code (it did: the kernels were first in the image, so a change in their size moved all of
; C++ and slowed or sped up paths that never call them).
%macro CODE_SECTION 0
    %ifdef FULLINT_WIN32
        section .text$zz code align=64
    %else
        section .text align=64
    %endif
%endmacro

; The anchor of the kernels' block (Cpu.asm, always linked): on Windows a section .text$zy on a
; 4 KiB boundary, sorted just before the kernels' .text$zz, holding %1 bytes of int3 - so the
; block starts at the same offset in a 4 KiB page wherever the C++ code before it ends, and a
; kernel's place in the page (the bits the branch predictor and the op cache index by) depends
; only on the kernel files. Without it a change in the C++ code moved every kernel by a multiple
; of 64 bytes: a shorter multiply moved them 256 bytes, and an untouched add of 8-32 words went
; 30-40% slower on Zen 3 (the same machine code). %1: the offset the block had when the tables
; of docs/ were measured. Elsewhere, and in the .NET DLL (FULLINT_NO_ANCHOR: the kernels alone,
; on a page already), nothing.
%macro KERNELS_ANCHOR 1
    %ifdef FULLINT_WIN32
    %ifndef FULLINT_NO_ANCHOR
        section .text$zy code align=4096
        times %1 db 0xCC
    %endif
    %endif
%endmacro


%macro ENTRY 1
    %ifdef FULLINT_WIN32
        global _%1
_%1:
    %else
        global %1:function
        global %1 %+ _int:function hidden
%1:
%1 %+ _int:
    %endif
%endmacro

%macro EXTERNK 1
    %ifdef FULLINT_WIN32
        extern _%1
    %else
        extern %1 %+ _int
    %endif
%endmacro

%ifdef FULLINT_WIN32
    %define KREF(n) _ %+ n
%else
    %define KREF(n) n %+ _int
%endif

; "align n" in code: long NOPs (as abi.inc on x64)
%use smartalign
alignmode p6

%endif
