default rel
%include "abi.inc"
CODE_SECTION_TAIL

; =============================================================================
;  Written by FullInt.Asm/gen_mont_small.py - edit that, not this file.
; Writes Sources/x64/MontMulSmall.asm: the Montgomery product for 3 .. 8 words as straight code
; (BMI2 + ADX), the running sum in registers. Run: python gen_mont_small.py (from FullInt.Asm).
;
; Fullint64MontMulWIN_adx (MontMul.asm) jumps here for those lengths; the arguments are MontMul's
; (R, X, Y, M, int n, uint64 inv), n not read again.
;
; Operand scanning (CIOS) as MontMul, for i = 0 .. n-1:
;   t += X·y_i            mulx hi, lo, x_j; adox t_j, lo; adcx t_(j+1), hi   (two carry chains)
;   q = t_0·inv
;   t = (t + q·M) / β     the same row on M; t_0 becomes 0 and its register is the next top word:
;                         the words move down by renaming the registers, not by moves
; t holds n + 2 words (t_n, t_(n+1) small: t < 2M + X·y_i < 2^(64n + 65)). At the end R = t, less M
; once when t >= M (t is stored first, then t - M over it unless that borrows).
; Registers: rdx y_i / q, rax lo, the t words and hi from the pool below, X in r14, M in r15;
; [rsp] R, [rsp + 8] Y, [rsp + 16] inv.
; =============================================================================

	align 64
ENTRY Fullint64MontMul3WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r9, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, r9
	mulx r9, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, r9
	mulx r9, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, r9
	mov r9, 0
	adox rdi, r9
	adcx r8, r9
	adox r8, r9
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r9, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, r9
	mulx r9, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, r9
	mulx r9, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, r9
	mov r9, 0
	adox rdi, r9
	adcx r8, r9
	adox r8, r9
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r9, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, r9
	mulx r9, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, r9
	mulx r9, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, r9
	mov r9, 0
	adox r8, r9
	adcx rbx, r9
	adox rbx, r9
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r9, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, r9
	mulx r9, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, r9
	mulx r9, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, r9
	mov r9, 0
	adox r8, r9
	adcx rbx, r9
	adox rbx, r9
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r9, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, r9
	mulx r9, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, r9
	mulx r9, rax, [r14 + 16]
	adox r8, rax
	adcx rbx, r9
	mov r9, 0
	adox rbx, r9
	adcx rbp, r9
	adox rbp, r9
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r9, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, r9
	mulx r9, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, r9
	mulx r9, rax, [r15 + 16]
	adox r8, rax
	adcx rbx, r9
	mov r9, 0
	adox rbx, r9
	adcx rbp, r9
	adox rbp, r9
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], rdi
	mov [rax + 8], r8
	mov [rax + 16], rbx
	sub rdi, [r15]
	sbb r8, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, 0
	jc .done3
	mov [rax + 0], rdi
	mov [rax + 8], r8
	mov [rax + 16], rbx
.done3:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul4WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	xor r9d, r9d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, r10
	mulx r10, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, r10
	mulx r10, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r14 + 24]
	adox rdi, rax
	adcx r8, r10
	mov r10, 0
	adox r8, r10
	adcx r9, r10
	adox r9, r10
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, r10
	mulx r10, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, r10
	mulx r10, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r15 + 24]
	adox rdi, rax
	adcx r8, r10
	mov r10, 0
	adox r8, r10
	adcx r9, r10
	adox r9, r10
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, r10
	mulx r10, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r14 + 24]
	adox r8, rax
	adcx r9, r10
	mov r10, 0
	adox r9, r10
	adcx rbx, r10
	adox rbx, r10
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, r10
	mulx r10, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r15 + 24]
	adox r8, rax
	adcx r9, r10
	mov r10, 0
	adox r9, r10
	adcx rbx, r10
	adox rbx, r10
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r14 + 16]
	adox r8, rax
	adcx r9, r10
	mulx r10, rax, [r14 + 24]
	adox r9, rax
	adcx rbx, r10
	mov r10, 0
	adox rbx, r10
	adcx rbp, r10
	adox rbp, r10
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, r10
	mulx r10, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r15 + 16]
	adox r8, rax
	adcx r9, r10
	mulx r10, rax, [r15 + 24]
	adox r9, rax
	adcx rbx, r10
	mov r10, 0
	adox rbx, r10
	adcx rbp, r10
	adox rbp, r10
	; ---- y_3 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 24]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r14 + 8]
	adox r8, rax
	adcx r9, r10
	mulx r10, rax, [r14 + 16]
	adox r9, rax
	adcx rbx, r10
	mulx r10, rax, [r14 + 24]
	adox rbx, rax
	adcx rbp, r10
	mov r10, 0
	adox rbp, r10
	adcx rsi, r10
	adox rsi, r10
	mov rdx, rdi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rdi, rax
	adcx r8, r10
	mulx r10, rax, [r15 + 8]
	adox r8, rax
	adcx r9, r10
	mulx r10, rax, [r15 + 16]
	adox r9, rax
	adcx rbx, r10
	mulx r10, rax, [r15 + 24]
	adox rbx, rax
	adcx rbp, r10
	mov r10, 0
	adox rbp, r10
	adcx rsi, r10
	adox rsi, r10
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], r8
	mov [rax + 8], r9
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	sub r8, [r15]
	sbb r9, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, [r15 + 24]
	sbb rsi, 0
	jc .done4
	mov [rax + 0], r8
	mov [rax + 8], r9
	mov [rax + 16], rbx
	mov [rax + 24], rbp
.done4:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul5WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	xor r9d, r9d
	xor r10d, r10d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, r11
	mulx r11, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, r11
	mulx r11, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r14 + 24]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r14 + 32]
	adox r8, rax
	adcx r9, r11
	mov r11, 0
	adox r9, r11
	adcx r10, r11
	adox r10, r11
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r11, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, r11
	mulx r11, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, r11
	mulx r11, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r15 + 24]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r15 + 32]
	adox r8, rax
	adcx r9, r11
	mov r11, 0
	adox r9, r11
	adcx r10, r11
	adox r10, r11
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, r11
	mulx r11, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r14 + 24]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r14 + 32]
	adox r9, rax
	adcx r10, r11
	mov r11, 0
	adox r10, r11
	adcx rbx, r11
	adox rbx, r11
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r11, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, r11
	mulx r11, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r15 + 24]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r15 + 32]
	adox r9, rax
	adcx r10, r11
	mov r11, 0
	adox r10, r11
	adcx rbx, r11
	adox rbx, r11
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r14 + 16]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r14 + 24]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r14 + 32]
	adox r10, rax
	adcx rbx, r11
	mov r11, 0
	adox rbx, r11
	adcx rbp, r11
	adox rbp, r11
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r11, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, r11
	mulx r11, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r15 + 16]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r15 + 24]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r15 + 32]
	adox r10, rax
	adcx rbx, r11
	mov r11, 0
	adox rbx, r11
	adcx rbp, r11
	adox rbp, r11
	; ---- y_3 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 24]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r14 + 0]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r14 + 8]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r14 + 16]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r14 + 24]
	adox r10, rax
	adcx rbx, r11
	mulx r11, rax, [r14 + 32]
	adox rbx, rax
	adcx rbp, r11
	mov r11, 0
	adox rbp, r11
	adcx rsi, r11
	adox rsi, r11
	mov rdx, rdi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r11, rax, [r15 + 0]
	adox rdi, rax
	adcx r8, r11
	mulx r11, rax, [r15 + 8]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r15 + 16]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r15 + 24]
	adox r10, rax
	adcx rbx, r11
	mulx r11, rax, [r15 + 32]
	adox rbx, rax
	adcx rbp, r11
	mov r11, 0
	adox rbp, r11
	adcx rsi, r11
	adox rsi, r11
	; ---- y_4 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 32]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r14 + 0]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r14 + 8]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r14 + 16]
	adox r10, rax
	adcx rbx, r11
	mulx r11, rax, [r14 + 24]
	adox rbx, rax
	adcx rbp, r11
	mulx r11, rax, [r14 + 32]
	adox rbp, rax
	adcx rsi, r11
	mov r11, 0
	adox rsi, r11
	adcx rdi, r11
	adox rdi, r11
	mov rdx, r8
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r11, rax, [r15 + 0]
	adox r8, rax
	adcx r9, r11
	mulx r11, rax, [r15 + 8]
	adox r9, rax
	adcx r10, r11
	mulx r11, rax, [r15 + 16]
	adox r10, rax
	adcx rbx, r11
	mulx r11, rax, [r15 + 24]
	adox rbx, rax
	adcx rbp, r11
	mulx r11, rax, [r15 + 32]
	adox rbp, rax
	adcx rsi, r11
	mov r11, 0
	adox rsi, r11
	adcx rdi, r11
	adox rdi, r11
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], r9
	mov [rax + 8], r10
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	sub r9, [r15]
	sbb r10, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, [r15 + 24]
	sbb rsi, [r15 + 32]
	sbb rdi, 0
	jc .done5
	mov [rax + 0], r9
	mov [rax + 8], r10
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
.done5:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul6WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	xor r9d, r9d
	xor r10d, r10d
	xor r11d, r11d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r14 + 24]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r14 + 32]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r14 + 40]
	adox r9, rax
	adcx r10, r12
	mov r12, 0
	adox r10, r12
	adcx r11, r12
	adox r11, r12
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r15 + 24]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r15 + 32]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r15 + 40]
	adox r9, rax
	adcx r10, r12
	mov r12, 0
	adox r10, r12
	adcx r11, r12
	adox r11, r12
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r14 + 24]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r14 + 32]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r14 + 40]
	adox r10, rax
	adcx r11, r12
	mov r12, 0
	adox r11, r12
	adcx rbx, r12
	adox rbx, r12
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r15 + 24]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r15 + 32]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r15 + 40]
	adox r10, rax
	adcx r11, r12
	mov r12, 0
	adox r11, r12
	adcx rbx, r12
	adox rbx, r12
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r14 + 16]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r14 + 24]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r14 + 32]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r14 + 40]
	adox r11, rax
	adcx rbx, r12
	mov r12, 0
	adox rbx, r12
	adcx rbp, r12
	adox rbp, r12
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, r12
	mulx r12, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r15 + 16]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r15 + 24]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r15 + 32]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r15 + 40]
	adox r11, rax
	adcx rbx, r12
	mov r12, 0
	adox rbx, r12
	adcx rbp, r12
	adox rbp, r12
	; ---- y_3 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 24]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r14 + 8]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r14 + 16]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r14 + 24]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r14 + 32]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r14 + 40]
	adox rbx, rax
	adcx rbp, r12
	mov r12, 0
	adox rbp, r12
	adcx rsi, r12
	adox rsi, r12
	mov rdx, rdi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox rdi, rax
	adcx r8, r12
	mulx r12, rax, [r15 + 8]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r15 + 16]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r15 + 24]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r15 + 32]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r15 + 40]
	adox rbx, rax
	adcx rbp, r12
	mov r12, 0
	adox rbp, r12
	adcx rsi, r12
	adox rsi, r12
	; ---- y_4 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 32]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r14 + 8]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r14 + 16]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r14 + 24]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r14 + 32]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r14 + 40]
	adox rbp, rax
	adcx rsi, r12
	mov r12, 0
	adox rsi, r12
	adcx rdi, r12
	adox rdi, r12
	mov rdx, r8
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox r8, rax
	adcx r9, r12
	mulx r12, rax, [r15 + 8]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r15 + 16]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r15 + 24]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r15 + 32]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r15 + 40]
	adox rbp, rax
	adcx rsi, r12
	mov r12, 0
	adox rsi, r12
	adcx rdi, r12
	adox rdi, r12
	; ---- y_5 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 40]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r12, rax, [r14 + 0]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r14 + 8]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r14 + 16]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r14 + 24]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r14 + 32]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r14 + 40]
	adox rsi, rax
	adcx rdi, r12
	mov r12, 0
	adox rdi, r12
	adcx r8, r12
	adox r8, r12
	mov rdx, r9
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r12, rax, [r15 + 0]
	adox r9, rax
	adcx r10, r12
	mulx r12, rax, [r15 + 8]
	adox r10, rax
	adcx r11, r12
	mulx r12, rax, [r15 + 16]
	adox r11, rax
	adcx rbx, r12
	mulx r12, rax, [r15 + 24]
	adox rbx, rax
	adcx rbp, r12
	mulx r12, rax, [r15 + 32]
	adox rbp, rax
	adcx rsi, r12
	mulx r12, rax, [r15 + 40]
	adox rsi, rax
	adcx rdi, r12
	mov r12, 0
	adox rdi, r12
	adcx r8, r12
	adox r8, r12
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], r10
	mov [rax + 8], r11
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
	sub r10, [r15]
	sbb r11, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, [r15 + 24]
	sbb rsi, [r15 + 32]
	sbb rdi, [r15 + 40]
	sbb r8, 0
	jc .done6
	mov [rax + 0], r10
	mov [rax + 8], r11
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
.done6:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul7WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	xor r9d, r9d
	xor r10d, r10d
	xor r11d, r11d
	xor r12d, r12d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r14 + 24]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r14 + 32]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r14 + 40]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 48]
	adox r10, rax
	adcx r11, r13
	mov r13, 0
	adox r11, r13
	adcx r12, r13
	adox r12, r13
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r15 + 24]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r15 + 32]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r15 + 40]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 48]
	adox r10, rax
	adcx r11, r13
	mov r13, 0
	adox r11, r13
	adcx r12, r13
	adox r12, r13
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r14 + 24]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r14 + 32]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 40]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 48]
	adox r11, rax
	adcx r12, r13
	mov r13, 0
	adox r12, r13
	adcx rbx, r13
	adox rbx, r13
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r15 + 24]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r15 + 32]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 40]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 48]
	adox r11, rax
	adcx r12, r13
	mov r13, 0
	adox r12, r13
	adcx rbx, r13
	adox rbx, r13
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r14 + 16]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r14 + 24]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 32]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 40]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r14 + 48]
	adox r12, rax
	adcx rbx, r13
	mov r13, 0
	adox rbx, r13
	adcx rbp, r13
	adox rbp, r13
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r15 + 16]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r15 + 24]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 32]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 40]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r15 + 48]
	adox r12, rax
	adcx rbx, r13
	mov r13, 0
	adox rbx, r13
	adcx rbp, r13
	adox rbp, r13
	; ---- y_3 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 24]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r14 + 8]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r14 + 16]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 24]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 32]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r14 + 40]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r14 + 48]
	adox rbx, rax
	adcx rbp, r13
	mov r13, 0
	adox rbp, r13
	adcx rsi, r13
	adox rsi, r13
	mov rdx, rdi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox rdi, rax
	adcx r8, r13
	mulx r13, rax, [r15 + 8]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r15 + 16]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 24]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 32]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r15 + 40]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r15 + 48]
	adox rbx, rax
	adcx rbp, r13
	mov r13, 0
	adox rbp, r13
	adcx rsi, r13
	adox rsi, r13
	; ---- y_4 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 32]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r14 + 8]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 16]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 24]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r14 + 32]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r14 + 40]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r14 + 48]
	adox rbp, rax
	adcx rsi, r13
	mov r13, 0
	adox rsi, r13
	adcx rdi, r13
	adox rdi, r13
	mov rdx, r8
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox r8, rax
	adcx r9, r13
	mulx r13, rax, [r15 + 8]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 16]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 24]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r15 + 32]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r15 + 40]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r15 + 48]
	adox rbp, rax
	adcx rsi, r13
	mov r13, 0
	adox rsi, r13
	adcx rdi, r13
	adox rdi, r13
	; ---- y_5 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 40]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r14 + 8]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 16]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r14 + 24]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r14 + 32]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r14 + 40]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r14 + 48]
	adox rsi, rax
	adcx rdi, r13
	mov r13, 0
	adox rdi, r13
	adcx r8, r13
	adox r8, r13
	mov rdx, r9
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox r9, rax
	adcx r10, r13
	mulx r13, rax, [r15 + 8]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 16]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r15 + 24]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r15 + 32]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r15 + 40]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r15 + 48]
	adox rsi, rax
	adcx rdi, r13
	mov r13, 0
	adox rdi, r13
	adcx r8, r13
	adox r8, r13
	; ---- y_6 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 48]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r13, rax, [r14 + 0]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r14 + 8]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r14 + 16]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r14 + 24]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r14 + 32]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r14 + 40]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r14 + 48]
	adox rdi, rax
	adcx r8, r13
	mov r13, 0
	adox r8, r13
	adcx r9, r13
	adox r9, r13
	mov rdx, r10
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx r13, rax, [r15 + 0]
	adox r10, rax
	adcx r11, r13
	mulx r13, rax, [r15 + 8]
	adox r11, rax
	adcx r12, r13
	mulx r13, rax, [r15 + 16]
	adox r12, rax
	adcx rbx, r13
	mulx r13, rax, [r15 + 24]
	adox rbx, rax
	adcx rbp, r13
	mulx r13, rax, [r15 + 32]
	adox rbp, rax
	adcx rsi, r13
	mulx r13, rax, [r15 + 40]
	adox rsi, rax
	adcx rdi, r13
	mulx r13, rax, [r15 + 48]
	adox rdi, rax
	adcx r8, r13
	mov r13, 0
	adox r8, r13
	adcx r9, r13
	adox r9, r13
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], r11
	mov [rax + 8], r12
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
	mov [rax + 48], r8
	sub r11, [r15]
	sbb r12, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, [r15 + 24]
	sbb rsi, [r15 + 32]
	sbb rdi, [r15 + 40]
	sbb r8, [r15 + 48]
	sbb r9, 0
	jc .done7
	mov [rax + 0], r11
	mov [rax + 8], r12
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
	mov [rax + 48], r8
.done7:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul8WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)
%else
	mov rax, r11
%endif
	sub rsp, 24
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov [rsp + 16], rax         ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor ebx, ebx
	xor ebp, ebp
	xor esi, esi
	xor edi, edi
	xor r8d, r8d
	xor r9d, r9d
	xor r10d, r10d
	xor r11d, r11d
	xor r12d, r12d
	xor r13d, r13d
	; ---- y_0 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 0]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r14 + 8]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r14 + 16]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r14 + 24]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r14 + 32]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r14 + 40]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 48]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 56]
	adox r11, rax
	adcx r12, rcx
	mov rcx, 0
	adox r12, rcx
	adcx r13, rcx
	adox r13, rcx
	mov rdx, rbx
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r15 + 8]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r15 + 16]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r15 + 24]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r15 + 32]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r15 + 40]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 48]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 56]
	adox r11, rax
	adcx r12, rcx
	mov rcx, 0
	adox r12, rcx
	adcx r13, rcx
	adox r13, rcx
	; ---- y_1 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 8]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r14 + 8]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r14 + 16]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r14 + 24]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r14 + 32]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 40]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 48]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 56]
	adox r12, rax
	adcx r13, rcx
	mov rcx, 0
	adox r13, rcx
	adcx rbx, rcx
	adox rbx, rcx
	mov rdx, rbp
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r15 + 8]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r15 + 16]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r15 + 24]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r15 + 32]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 40]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 48]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 56]
	adox r12, rax
	adcx r13, rcx
	mov rcx, 0
	adox r13, rcx
	adcx rbx, rcx
	adox rbx, rcx
	; ---- y_2 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 16]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r14 + 8]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r14 + 16]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r14 + 24]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 32]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 40]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 48]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 56]
	adox r13, rax
	adcx rbx, rcx
	mov rcx, 0
	adox rbx, rcx
	adcx rbp, rcx
	adox rbp, rcx
	mov rdx, rsi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r15 + 8]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r15 + 16]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r15 + 24]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 32]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 40]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 48]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 56]
	adox r13, rax
	adcx rbx, rcx
	mov rcx, 0
	adox rbx, rcx
	adcx rbp, rcx
	adox rbp, rcx
	; ---- y_3 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 24]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r14 + 8]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r14 + 16]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 24]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 32]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 40]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 48]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r14 + 56]
	adox rbx, rax
	adcx rbp, rcx
	mov rcx, 0
	adox rbp, rcx
	adcx rsi, rcx
	adox rsi, rcx
	mov rdx, rdi
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r15 + 8]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r15 + 16]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 24]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 32]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 40]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 48]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r15 + 56]
	adox rbx, rax
	adcx rbp, rcx
	mov rcx, 0
	adox rbp, rcx
	adcx rsi, rcx
	adox rsi, rcx
	; ---- y_4 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 32]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r14 + 8]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 16]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 24]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 32]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 40]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r14 + 48]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r14 + 56]
	adox rbp, rax
	adcx rsi, rcx
	mov rcx, 0
	adox rsi, rcx
	adcx rdi, rcx
	adox rdi, rcx
	mov rdx, r8
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox r8, rax
	adcx r9, rcx
	mulx rcx, rax, [r15 + 8]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 16]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 24]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 32]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 40]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r15 + 48]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r15 + 56]
	adox rbp, rax
	adcx rsi, rcx
	mov rcx, 0
	adox rsi, rcx
	adcx rdi, rcx
	adox rdi, rcx
	; ---- y_5 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 40]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r14 + 8]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 16]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 24]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 32]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r14 + 40]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r14 + 48]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r14 + 56]
	adox rsi, rax
	adcx rdi, rcx
	mov rcx, 0
	adox rdi, rcx
	adcx r8, rcx
	adox r8, rcx
	mov rdx, r9
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox r9, rax
	adcx r10, rcx
	mulx rcx, rax, [r15 + 8]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 16]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 24]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 32]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r15 + 40]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r15 + 48]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r15 + 56]
	adox rsi, rax
	adcx rdi, rcx
	mov rcx, 0
	adox rdi, rcx
	adcx r8, rcx
	adox r8, rcx
	; ---- y_6 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 48]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r14 + 8]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 16]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 24]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r14 + 32]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r14 + 40]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r14 + 48]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r14 + 56]
	adox rdi, rax
	adcx r8, rcx
	mov rcx, 0
	adox r8, rcx
	adcx r9, rcx
	adox r9, rcx
	mov rdx, r10
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox r10, rax
	adcx r11, rcx
	mulx rcx, rax, [r15 + 8]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 16]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 24]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r15 + 32]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r15 + 40]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r15 + 48]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r15 + 56]
	adox rdi, rax
	adcx r8, rcx
	mov rcx, 0
	adox r8, rcx
	adcx r9, rcx
	adox r9, rcx
	; ---- y_7 ----
	mov rdx, [rsp + 8]
	mov rdx, [rdx + 56]   ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx rcx, rax, [r14 + 0]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r14 + 8]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r14 + 16]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r14 + 24]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r14 + 32]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r14 + 40]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r14 + 48]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r14 + 56]
	adox r8, rax
	adcx r9, rcx
	mov rcx, 0
	adox r9, rcx
	adcx r10, rcx
	adox r10, rcx
	mov rdx, r11
	imul rdx, [rsp + 16]        ; q
	xor eax, eax
	mulx rcx, rax, [r15 + 0]
	adox r11, rax
	adcx r12, rcx
	mulx rcx, rax, [r15 + 8]
	adox r12, rax
	adcx r13, rcx
	mulx rcx, rax, [r15 + 16]
	adox r13, rax
	adcx rbx, rcx
	mulx rcx, rax, [r15 + 24]
	adox rbx, rax
	adcx rbp, rcx
	mulx rcx, rax, [r15 + 32]
	adox rbp, rax
	adcx rsi, rcx
	mulx rcx, rax, [r15 + 40]
	adox rsi, rax
	adcx rdi, rcx
	mulx rcx, rax, [r15 + 48]
	adox rdi, rax
	adcx r8, rcx
	mulx rcx, rax, [r15 + 56]
	adox r8, rax
	adcx r9, rcx
	mov rcx, 0
	adox r9, rcx
	adcx r10, rcx
	adox r10, rcx
	; ---- R = t, less M when t >= M ----
	mov rax, [rsp]
	mov [rax + 0], r12
	mov [rax + 8], r13
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
	mov [rax + 48], r8
	mov [rax + 56], r9
	sub r12, [r15]
	sbb r13, [r15 + 8]
	sbb rbx, [r15 + 16]
	sbb rbp, [r15 + 24]
	sbb rsi, [r15 + 32]
	sbb rdi, [r15 + 40]
	sbb r8, [r15 + 48]
	sbb r9, [r15 + 56]
	sbb r10, 0
	jc .done8
	mov [rax + 0], r12
	mov [rax + 8], r13
	mov [rax + 16], rbx
	mov [rax + 24], rbp
	mov [rax + 32], rsi
	mov [rax + 40], rdi
	mov [rax + 48], r8
	mov [rax + 56], r9
.done8:
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul9WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 120
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 96]
	mov [rsp + 96], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 104], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	adcx r10, rbx
	adox r10, [rsp + 96]
	mov [rsp + 88], r10
	mov r10, [rsp + 104]
	adox r10, rbx
	mov [rsp + 96], r10
	mov qword [rsp + 104], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, 0
	jc .done9
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
.done9:
	add rsp, 120
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul10WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 120
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 104]
	mov [rsp + 104], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 112], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	adcx r11, rbx
	adox r11, [rsp + 104]
	mov [rsp + 96], r11
	mov r11, [rsp + 112]
	adox r11, rbx
	mov [rsp + 104], r11
	mov qword [rsp + 112], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, 0
	jc .done10
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
.done10:
	add rsp, 120
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul11WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 136
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 112]
	mov [rsp + 112], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 120], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	adcx r10, rbx
	adox r10, [rsp + 112]
	mov [rsp + 104], r10
	mov r10, [rsp + 120]
	adox r10, rbx
	mov [rsp + 112], r10
	mov qword [rsp + 120], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, 0
	jc .done11
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
.done11:
	add rsp, 136
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul12WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 136
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov qword [rsp + 128], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- y_11 ----
	mov rdx, [rsi + 88]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 120]
	mov [rsp + 120], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 128], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	adcx r11, rbx
	adox r11, [rsp + 120]
	mov [rsp + 112], r11
	mov r11, [rsp + 128]
	adox r11, rbx
	mov [rsp + 120], r11
	mov qword [rsp + 128], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, [r15 + 88]
	mov [rsp + 112], rax
	mov rax, [rsp + 120]
	sbb rax, 0
	jc .done12
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
.done12:
	add rsp, 136
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul13WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 152
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov qword [rsp + 128], 0
	mov qword [rsp + 136], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_11 ----
	mov rdx, [rsi + 88]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- y_12 ----
	mov rdx, [rsi + 96]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 128]
	mov [rsp + 128], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 136], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	adcx r10, rbx
	adox r10, [rsp + 128]
	mov [rsp + 120], r10
	mov r10, [rsp + 136]
	adox r10, rbx
	mov [rsp + 128], r10
	mov qword [rsp + 136], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, [r15 + 88]
	mov [rsp + 112], rax
	mov rax, [rsp + 120]
	sbb rax, [r15 + 96]
	mov [rsp + 120], rax
	mov rax, [rsp + 128]
	sbb rax, 0
	jc .done13
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
.done13:
	add rsp, 152
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul14WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 152
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov qword [rsp + 128], 0
	mov qword [rsp + 136], 0
	mov qword [rsp + 144], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_11 ----
	mov rdx, [rsi + 88]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_12 ----
	mov rdx, [rsi + 96]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- y_13 ----
	mov rdx, [rsi + 104]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 136]
	mov [rsp + 136], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 144], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	adcx r11, rbx
	adox r11, [rsp + 136]
	mov [rsp + 128], r11
	mov r11, [rsp + 144]
	adox r11, rbx
	mov [rsp + 136], r11
	mov qword [rsp + 144], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, [r15 + 88]
	mov [rsp + 112], rax
	mov rax, [rsp + 120]
	sbb rax, [r15 + 96]
	mov [rsp + 120], rax
	mov rax, [rsp + 128]
	sbb rax, [r15 + 104]
	mov [rsp + 128], rax
	mov rax, [rsp + 136]
	sbb rax, 0
	jc .done14
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
.done14:
	add rsp, 152
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul15WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 168
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov qword [rsp + 128], 0
	mov qword [rsp + 136], 0
	mov qword [rsp + 144], 0
	mov qword [rsp + 152], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_11 ----
	mov rdx, [rsi + 88]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_12 ----
	mov rdx, [rsi + 96]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_13 ----
	mov rdx, [rsi + 104]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- y_14 ----
	mov rdx, [rsi + 112]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	adcx r10, rbx            ; + CF (a high word is at most β - 2)
	adox r10, [rsp + 144]
	mov [rsp + 144], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 152], r10
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	adcx r10, rbx
	adox r10, [rsp + 144]
	mov [rsp + 136], r10
	mov r10, [rsp + 152]
	adox r10, rbx
	mov [rsp + 144], r10
	mov qword [rsp + 152], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
	mov rax, [rsp + 136]
	mov [rdi + 112], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, [r15 + 88]
	mov [rsp + 112], rax
	mov rax, [rsp + 120]
	sbb rax, [r15 + 96]
	mov [rsp + 120], rax
	mov rax, [rsp + 128]
	sbb rax, [r15 + 104]
	mov [rsp + 128], rax
	mov rax, [rsp + 136]
	sbb rax, [r15 + 112]
	mov [rsp + 136], rax
	mov rax, [rsp + 144]
	sbb rax, 0
	jc .done15
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
	mov rax, [rsp + 136]
	mov [rdi + 112], rax
.done15:
	add rsp, 168
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
ENTRY Fullint64MontMul16WIN_adx
	SAVE56                      ; System V: inv (6th) in r11
	ARGS4
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
%ifdef FULLINT_WIN64
	mov rax, [rsp + 112]        ; inv (6th argument)
%else
	mov rax, r11
%endif
	sub rsp, 168
	mov [rsp], rcx              ; R
	mov [rsp + 8], r8           ; Y
	mov rbp, rax                ; inv
	mov r14, rdx                ; X
	mov r15, r9                 ; M
	xor eax, eax
	mov qword [rsp + 24], 0
	mov qword [rsp + 32], 0
	mov qword [rsp + 40], 0
	mov qword [rsp + 48], 0
	mov qword [rsp + 56], 0
	mov qword [rsp + 64], 0
	mov qword [rsp + 72], 0
	mov qword [rsp + 80], 0
	mov qword [rsp + 88], 0
	mov qword [rsp + 96], 0
	mov qword [rsp + 104], 0
	mov qword [rsp + 112], 0
	mov qword [rsp + 120], 0
	mov qword [rsp + 128], 0
	mov qword [rsp + 136], 0
	mov qword [rsp + 144], 0
	mov qword [rsp + 152], 0
	mov qword [rsp + 160], 0
	mov rsi, r8                 ; Y
	xor ebx, ebx                ; zero
	; ---- y_0 ----
	mov rdx, [rsi + 0]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_1 ----
	mov rdx, [rsi + 8]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_2 ----
	mov rdx, [rsi + 16]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_3 ----
	mov rdx, [rsi + 24]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_4 ----
	mov rdx, [rsi + 32]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_5 ----
	mov rdx, [rsi + 40]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_6 ----
	mov rdx, [rsi + 48]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_7 ----
	mov rdx, [rsi + 56]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_8 ----
	mov rdx, [rsi + 64]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_9 ----
	mov rdx, [rsi + 72]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_10 ----
	mov rdx, [rsi + 80]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_11 ----
	mov rdx, [rsi + 88]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_12 ----
	mov rdx, [rsi + 96]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_13 ----
	mov rdx, [rsi + 104]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_14 ----
	mov rdx, [rsi + 112]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- y_15 ----
	mov rdx, [rsi + 120]
	xor eax, eax                ; CF = OF = 0
	mulx r10, rax, [r14 + 0]
	adox rax, [rsp + 24]
	mov [rsp + 24], rax
	mulx r11, rax, [r14 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 32], rax
	mulx r10, rax, [r14 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 40], rax
	mulx r11, rax, [r14 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 48], rax
	mulx r10, rax, [r14 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 56], rax
	mulx r11, rax, [r14 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 64], rax
	mulx r10, rax, [r14 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 72], rax
	mulx r11, rax, [r14 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 80], rax
	mulx r10, rax, [r14 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 88], rax
	mulx r11, rax, [r14 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 96], rax
	mulx r10, rax, [r14 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 104], rax
	mulx r11, rax, [r14 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 112], rax
	mulx r10, rax, [r14 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 120], rax
	mulx r11, rax, [r14 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 128], rax
	mulx r10, rax, [r14 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 136], rax
	mulx r11, rax, [r14 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 144], rax
	adcx r11, rbx            ; + CF (a high word is at most β - 2)
	adox r11, [rsp + 152]
	mov [rsp + 152], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 160], r11
	mov rdx, [rsp + 24]
	imul rdx, rbp               ; q
	xor eax, eax
	mulx r10, rax, [r15 + 0]
	adox rax, [rsp + 24]
	mulx r11, rax, [r15 + 8]
	adcx rax, r10
	adox rax, [rsp + 32]
	mov [rsp + 24], rax
	mulx r10, rax, [r15 + 16]
	adcx rax, r11
	adox rax, [rsp + 40]
	mov [rsp + 32], rax
	mulx r11, rax, [r15 + 24]
	adcx rax, r10
	adox rax, [rsp + 48]
	mov [rsp + 40], rax
	mulx r10, rax, [r15 + 32]
	adcx rax, r11
	adox rax, [rsp + 56]
	mov [rsp + 48], rax
	mulx r11, rax, [r15 + 40]
	adcx rax, r10
	adox rax, [rsp + 64]
	mov [rsp + 56], rax
	mulx r10, rax, [r15 + 48]
	adcx rax, r11
	adox rax, [rsp + 72]
	mov [rsp + 64], rax
	mulx r11, rax, [r15 + 56]
	adcx rax, r10
	adox rax, [rsp + 80]
	mov [rsp + 72], rax
	mulx r10, rax, [r15 + 64]
	adcx rax, r11
	adox rax, [rsp + 88]
	mov [rsp + 80], rax
	mulx r11, rax, [r15 + 72]
	adcx rax, r10
	adox rax, [rsp + 96]
	mov [rsp + 88], rax
	mulx r10, rax, [r15 + 80]
	adcx rax, r11
	adox rax, [rsp + 104]
	mov [rsp + 96], rax
	mulx r11, rax, [r15 + 88]
	adcx rax, r10
	adox rax, [rsp + 112]
	mov [rsp + 104], rax
	mulx r10, rax, [r15 + 96]
	adcx rax, r11
	adox rax, [rsp + 120]
	mov [rsp + 112], rax
	mulx r11, rax, [r15 + 104]
	adcx rax, r10
	adox rax, [rsp + 128]
	mov [rsp + 120], rax
	mulx r10, rax, [r15 + 112]
	adcx rax, r11
	adox rax, [rsp + 136]
	mov [rsp + 128], rax
	mulx r11, rax, [r15 + 120]
	adcx rax, r10
	adox rax, [rsp + 144]
	mov [rsp + 136], rax
	adcx r11, rbx
	adox r11, [rsp + 152]
	mov [rsp + 144], r11
	mov r11, [rsp + 160]
	adox r11, rbx
	mov [rsp + 152], r11
	mov qword [rsp + 160], 0
	; ---- R = t, less M when t >= M ----
	mov rdi, [rsp]
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
	mov rax, [rsp + 136]
	mov [rdi + 112], rax
	mov rax, [rsp + 144]
	mov [rdi + 120], rax
	mov rax, [rsp + 24]
	sub rax, [r15]
	mov [rsp + 24], rax
	mov rax, [rsp + 32]
	sbb rax, [r15 + 8]
	mov [rsp + 32], rax
	mov rax, [rsp + 40]
	sbb rax, [r15 + 16]
	mov [rsp + 40], rax
	mov rax, [rsp + 48]
	sbb rax, [r15 + 24]
	mov [rsp + 48], rax
	mov rax, [rsp + 56]
	sbb rax, [r15 + 32]
	mov [rsp + 56], rax
	mov rax, [rsp + 64]
	sbb rax, [r15 + 40]
	mov [rsp + 64], rax
	mov rax, [rsp + 72]
	sbb rax, [r15 + 48]
	mov [rsp + 72], rax
	mov rax, [rsp + 80]
	sbb rax, [r15 + 56]
	mov [rsp + 80], rax
	mov rax, [rsp + 88]
	sbb rax, [r15 + 64]
	mov [rsp + 88], rax
	mov rax, [rsp + 96]
	sbb rax, [r15 + 72]
	mov [rsp + 96], rax
	mov rax, [rsp + 104]
	sbb rax, [r15 + 80]
	mov [rsp + 104], rax
	mov rax, [rsp + 112]
	sbb rax, [r15 + 88]
	mov [rsp + 112], rax
	mov rax, [rsp + 120]
	sbb rax, [r15 + 96]
	mov [rsp + 120], rax
	mov rax, [rsp + 128]
	sbb rax, [r15 + 104]
	mov [rsp + 128], rax
	mov rax, [rsp + 136]
	sbb rax, [r15 + 112]
	mov [rsp + 136], rax
	mov rax, [rsp + 144]
	sbb rax, [r15 + 120]
	mov [rsp + 144], rax
	mov rax, [rsp + 152]
	sbb rax, 0
	jc .done16
	mov rax, [rsp + 24]
	mov [rdi + 0], rax
	mov rax, [rsp + 32]
	mov [rdi + 8], rax
	mov rax, [rsp + 40]
	mov [rdi + 16], rax
	mov rax, [rsp + 48]
	mov [rdi + 24], rax
	mov rax, [rsp + 56]
	mov [rdi + 32], rax
	mov rax, [rsp + 64]
	mov [rdi + 40], rax
	mov rax, [rsp + 72]
	mov [rdi + 48], rax
	mov rax, [rsp + 80]
	mov [rdi + 56], rax
	mov rax, [rsp + 88]
	mov [rdi + 64], rax
	mov rax, [rsp + 96]
	mov [rdi + 72], rax
	mov rax, [rsp + 104]
	mov [rdi + 80], rax
	mov rax, [rsp + 112]
	mov [rdi + 88], rax
	mov rax, [rsp + 120]
	mov [rdi + 96], rax
	mov rax, [rsp + 128]
	mov [rdi + 104], rax
	mov rax, [rsp + 136]
	mov [rdi + 112], rax
	mov rax, [rsp + 144]
	mov [rdi + 120], rax
.done16:
	add rsp, 168
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	align 64
