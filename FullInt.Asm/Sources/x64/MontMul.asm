default rel
%include "abi.inc"
CODE_SECTION_TAIL
EXTERNK Fullint64MontMul3WIN_adx   ; MontMulSmall.asm
EXTERNK Fullint64MontMul4WIN_adx
EXTERNK Fullint64MontMul5WIN_adx
EXTERNK Fullint64MontMul6WIN_adx
EXTERNK Fullint64MontMul7WIN_adx
EXTERNK Fullint64MontMul8WIN_adx
EXTERNK Fullint64MontMul9WIN_adx
EXTERNK Fullint64MontMul10WIN_adx
EXTERNK Fullint64MontMul11WIN_adx
EXTERNK Fullint64MontMul12WIN_adx
EXTERNK Fullint64MontMul13WIN_adx
EXTERNK Fullint64MontMul14WIN_adx
EXTERNK Fullint64MontMul15WIN_adx
EXTERNK Fullint64MontMul16WIN_adx

; =============================================================================
;  The Montgomery product: R = X·Y·β^-n mod M (β = 2^64), for ModPow and the Lucas test on short
;  odd moduli. Operand by operand (CIOS): each word of Y is multiplied in, then one multiple of M
;  clears the lowest word and the sum moves down a word; at the end R < 2M, and M is subtracted
;  once when R >= M.
;
;  void Fullint64MontMulWIN(R, X, Y, M, int n, uint64 inv)         any x86-64 (mul / adc)
;  void Fullint64MontMulWIN_adx(R, X, Y, M, int n, uint64 inv)     BMI2 + ADX (mulx / adcx / adox)
;    n >= 1 words each; X, Y < M, M odd; inv = -M^-1 mod 2^64. R must not alias X or Y (it holds
;    the running sum). Limb order here: index 0 = LEAST significant word, unlike the other kernels
;    (the Montgomery callers keep their words low word first).
;
;  Two words (either entry): straight code with the words and the sum in registers; when X and Y
;  are the same array, the square takes three products instead of four.
;
;  Baseline: one pass a word of Y. q is known before the pass (from t_0 + x_0·y_i), so each
;  step j does both products and moves the sum down a word:
;    t_(j-1) = t_j + x_j·y_i + q·m_j + c1 + c2   (c1, c2: the carries of the two products)
;  Registers: rbx y_i, rbp q, rsi c1, rdi c2, r10 the x-sum, r11 j - n (1 - n .. -1), r12 X's end,
;  r13 M's end, r14 R's end (R holds t_0 .. t_(n-1)), r15 t_n, rcx Y (the current word), r8 Y's
;  end, r9 inv; [rsp] 1 - n.
;
;  BMI2 + ADX, 3 .. 16 words: straight code for each length (MontMulSmall.asm, written by
;  FullInt.Asm/gen_mont_small.py; the sum in registers up to 8 words): no loop, no row set-up -
;  Zen 3, a product's time against this loop: 4 words 0.58, 8 0.61, 12 0.68, 16 0.72.
;
;  BMI2 + ADX: two passes a word of Y, each a row with two carry chains (CF the previous high
;  word, OF the sum's word), loop control by lea / jrcxz only:
;    t += X·y_i            mulx hi, lo, x_j; adcx lo, prev_hi; adox lo, t_j; t_j = lo
;    t = (t + q·M) / β     q = t_0·inv; the same row on M, stored one word down
;  Registers: rdx y_i / q (mulx), rcx j - n (-n .. -1), rax lo, r10 hi, r11 prev_hi, r12 X's end,
;  r13 M's end, r14 R's end, r15 t_n, rbx t_(n+1) between the passes, rsi Y, rdi Y's end, r9 inv,
;  r8 -n, rbp 0.
;
;  The words of the sum stay below 2M + X·y_i < 2^(64n + 65): t_n and t_(n+1) take 0 or 1 only
;  where noted, and no high word overflows (a product's high word is at most β - 2).
; =============================================================================

; the end, both versions: R -= M when t_n != 0 or R >= M (r11: 1 - n; r13 M's end, r14 R's end)
%macro MONT_FINAL 0
	test r15, r15
	jnz %%sub
	lea r10, [r11 - 1]          ; -n
	mov rdx, -1
%%cmp:
	mov rax, [r14 + rdx*8]
	cmp rax, [r13 + rdx*8]
	jne %%decided
	dec rdx
	cmp rdx, r10
	jge %%cmp
	jmp %%sub                   ; R = M: R becomes 0
%%decided:
	jb %%done
%%sub:
	lea r11, [r11 - 1]          ; -n
	clc
%%sbb:
	mov rax, [r14 + r11*8]
	sbb rax, [r13 + r11*8]
	mov [r14 + r11*8], rax
	inc r11                     ; inc keeps CF
	jnz %%sbb
%%done:
%endmacro

; the entry, both versions: the pushes, the arguments to r12 .. r14, rcx / r8 (Y, its end), r9 inv,
; r11 1 - n, pushed as [rsp]
%macro MONT_ENTER 0
	SAVE56                      ; System V: n, inv in r10 / r11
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
	movsxd rax, dword [rsp + 104]   ; n (5th argument: rsp + 40 at entry, 8 pushes)
	mov r10, [rsp + 112]            ; inv (6th)
%else
	movsxd rax, r10d
	mov r10, r11
%endif
	lea r12, [rdx + rax*8]      ; X's end
	lea r13, [r9 + rax*8]       ; M's end
	lea r14, [rcx + rax*8]      ; R's end
	mov rcx, r8                 ; Y
	lea r8, [r8 + rax*8]        ; Y's end
	mov r9, r10                 ; inv
	mov r11, 1
	sub r11, rax                ; 1 - n
	push r11
%endmacro

%macro MONT_LEAVE 0
	add rsp, 8
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret
%endmacro

	align 64
ENTRY Fullint64MontMulWIN
%ifdef FULLINT_WIN64
	cmp dword [rsp + 40], 2     ; n (5th argument)
%else
	cmp r8d, 2
%endif
	je .two
	MONT_ENTER
	; R = 0, t_n = 0
	lea r10, [r11 - 1]          ; -n
	xor eax, eax
.clear:
	mov [r14 + r10*8], rax
	inc r10
	jnz .clear
	xor r15d, r15d

.outer:
	mov rbx, [rcx]              ; y_i
	mov r11, [rsp]              ; 1 - n
	mov rax, [r12 + r11*8 - 8]  ; x_0
	mul rbx
	add rax, [r14 + r11*8 - 8]  ; + t_0
	adc rdx, 0
	mov rsi, rdx                ; c1
	mov r10, rax
	mov rbp, rax
	imul rbp, r9                ; q: t_0 + q·m_0 ≡ 0
	mov rax, [r13 + r11*8 - 8]  ; m_0
	mul rbp
	add rax, r10                ; 0, the carry out
	adc rdx, 0
	mov rdi, rdx                ; c2
	test r11, r11
	jz .top                     ; n = 1
	align 32
.inner:
	mov rax, [r12 + r11*8]      ; x_j
	mul rbx
	add rax, rsi
	adc rdx, 0
	add rax, [r14 + r11*8]      ; + t_j
	adc rdx, 0
	mov rsi, rdx
	mov r10, rax
	mov rax, [r13 + r11*8]      ; m_j
	mul rbp
	add rax, rdi
	adc rdx, 0
	add rax, r10
	adc rdx, 0
	mov rdi, rdx
	mov [r14 + r11*8 - 8], rax  ; t_(j-1)
	inc r11
	jnz .inner
.top:
	add rsi, r15                ; t_(n-1) = t_n + c1 + c2, t_n = the carries (0 or 1)
	mov r15d, 0
	adc r15, 0
	add rsi, rdi
	adc r15, 0
	mov [r14 - 8], rsi
	add rcx, 8
	cmp rcx, r8
	jne .outer

	mov r11, [rsp]
	MONT_FINAL
	MONT_LEAVE

	; ---- two words: straight code, everything in registers ----
	; rsi x_0, rdi x_1, r12 m_0, r13 m_1, r14 inv, r15 R, r8 Y; the sum t_0 .. t_3 in rbx, rbp,
	; r9, rcx; r10 q, r11 a carry word
.two:
	SAVE56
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
	mov r14, [rsp + 112]        ; inv (6th argument)
%else
	mov r14, r11
%endif
	mov r15, rcx
	mov rsi, [rdx]
	mov rdi, [rdx + 8]
	mov r12, [r9]
	mov r13, [r9 + 8]
	cmp rdx, r8
	je .twosq                   ; X = Y: the square
	; y_0: t = X·y_0, then t = (t + q·M) / β
	mov rax, rsi
	mul qword [r8]
	mov rbx, rax                ; t_0
	mov rbp, rdx
	mov rax, rdi
	mul qword [r8]
	add rbp, rax                ; t_1
	adc rdx, 0
	mov r9, rdx                 ; t_2
	mov r10, rbx
	imul r10, r14               ; q
	mov rax, r10
	mul r12
	add rax, rbx                ; 0, CF the carry
	adc rdx, 0
	mov r11, rdx
	mov rax, r10
	mul r13
	add rax, r11
	adc rdx, 0
	add rax, rbp
	adc rdx, 0
	mov rbx, rax                ; t_0
	add rdx, r9
	mov rbp, rdx                ; t_1
	mov r9d, 0
	adc r9, 0                   ; t_2 (0 or 1)
	; y_1: t += X·y_1, then t = (t + q·M) / β
	mov rax, rsi
	mul qword [r8 + 8]
	add rax, rbx
	adc rdx, 0
	mov rbx, rax                ; t_0
	mov r11, rdx
	mov rax, rdi
	mul qword [r8 + 8]
	add rax, r11
	adc rdx, 0
	add rax, rbp
	adc rdx, 0
	mov rbp, rax                ; t_1
	add r9, rdx                 ; t_2
	mov ecx, 0
	adc rcx, 0                  ; t_3
	mov r10, rbx
	imul r10, r14               ; q
	mov rax, r10
	mul r12
	add rax, rbx                ; 0, CF the carry
	adc rdx, 0
	mov r11, rdx
	mov rax, r10
	mul r13
	add rax, r11
	adc rdx, 0
	add rax, rbp
	adc rdx, 0                  ; rax: t_0
	add rdx, r9                 ; t_1
	adc rcx, 0                  ; t_2
	; R = t, less M once when t >= M
.twofinal:
	test rcx, rcx
	jnz .twosub
	cmp rdx, r13
	ja .twosub
	jb .twostore
	cmp rax, r12
	jb .twostore
.twosub:
	sub rax, r12
	sbb rdx, r13
.twostore:
	mov [r15], rax
	mov [r15 + 8], rdx
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret

	; ---- two words, X = Y: the square in three products (x_0², x_0·x_1 twice, x_1²), then the
	; two reduction steps; t_0 .. t_3 in rbx, rbp, r9, r8, t_4 in rcx ----
.twosq:
	mov rax, rsi
	mul rsi                     ; x_0²
	mov rbx, rax                ; t_0
	mov rbp, rdx
	mov rax, rsi
	mul rdi                     ; x_0·x_1
	mov r9, rax
	mov r11, rdx
	mov rax, rdi
	mul rdi                     ; x_1²
	add r9, r9                  ; 2·x_0·x_1
	adc r11, r11
	adc rdx, 0                  ; a product's high word is at most β - 2
	add rbp, r9                 ; t_1
	adc rax, r11
	mov r9, rax                 ; t_2
	adc rdx, 0
	mov r8, rdx                 ; t_3
	mov r10, rbx
	imul r10, r14               ; q
	mov rax, r10
	mul r12
	add rax, rbx                ; 0, CF the carry
	adc rdx, 0
	mov r11, rdx
	mov rax, r10
	mul r13
	add rax, r11
	adc rdx, 0
	add rbp, rax                ; t_1
	adc r9, rdx                 ; t_2
	adc r8, 0                   ; t_3
	mov ecx, 0
	adc rcx, 0                  ; t_4
	mov r10, rbp
	imul r10, r14               ; q
	mov rax, r10
	mul r12
	add rax, rbp                ; 0, CF the carry
	adc rdx, 0
	mov r11, rdx
	mov rax, r10
	mul r13
	add rax, r11
	adc rdx, 0
	add rax, r9                 ; R_0
	adc rdx, r8                 ; R_1
	adc rcx, 0                  ; R_2: 0 or 1
	jmp .twofinal

	align 64
ENTRY Fullint64MontMulWIN_adx
%ifdef FULLINT_WIN64
	cmp dword [rsp + 40], 2     ; n (5th argument)
%else
	cmp r8d, 2
%endif
	jle KREF(Fullint64MontMulWIN)  ; one or two words: the baseline body
%ifdef FULLINT_WIN64
	mov eax, dword [rsp + 40]
%else
	mov eax, r8d
%endif
	cmp eax, 16
	jbe .small                  ; 3 .. 16 words: straight code (MontMulSmall.asm)
	MONT_ENTER
	sub rsp, 48                 ; [rsp] 0, [+8] row 1's start index, [+16] its entry, [+24] row 2's
	                            ; start index, [+32] its entry, [+40] t_(n+1) between the rows
	mov rsi, rcx                ; Y
	mov rdi, r8                 ; Y's end
	lea r8, [r11 - 1]           ; -n
	xor eax, eax
	mov [rsp], rax
	; row 1 runs words 1 .. n-1 in the loop (n - 1 >= 1), row 2 words 2 .. n-1 (none when n = 2):
	; groups of four entered at the step (4 - count) mod 4, the index from -(count + that)
	mov rax, r8
	neg rax                     ; n
	lea r10, [rax - 1]          ; row 1's count
	mov rcx, r10
	neg rcx
	and rcx, 3                  ; its entry step
	lea r11, [rel .entry1]
	movsxd rdx, dword [r11 + rcx*4]
	add rdx, r11
	mov [rsp + 16], rdx
	add r10, rcx
	neg r10
	mov [rsp + 8], r10
	lea r10, [rax - 2]          ; row 2's count
	lea rdx, [rel .row2end]
	test r10, r10
	jz .noloop2
	mov rcx, r10
	neg rcx
	and rcx, 3
	lea r11, [rel .entry2]
	movsxd rdx, dword [r11 + rcx*4]
	add rdx, r11
	add r10, rcx
	neg r10
.noloop2:
	mov [rsp + 24], r10
	mov [rsp + 32], rdx

	; R = 0, t_0 = 0 (rbx), t_n = 0
	mov rcx, r8
	xor eax, eax
.clear:
	mov [r14 + rcx*8], rax
	inc rcx
	jnz .clear
	xor ebx, ebx
	xor r15d, r15d

.outer:
	; ---- t += X·y_i; word 0 apart: t_0 stays in rbx (q = t_0·inv needs no store and load) ----
	mov rdx, [rsi]              ; y_i
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r12 + r8*8] ; x_0·y_i
	adox rax, rbx               ; + t_0
	mov rbx, rax
	mov r10, r11
	mov rcx, [rsp + 8]
	jmp [rsp + 16]
	align 32
.row1:
	mulx r10, rax, [r12 + rcx*8]
	adcx rax, r11
	adox rax, [r14 + rcx*8]
	mov [r14 + rcx*8], rax
.r1k1:
	mulx r11, rax, [r12 + rcx*8 + 8]
	adcx rax, r10
	adox rax, [r14 + rcx*8 + 8]
	mov [r14 + rcx*8 + 8], rax
.r1k2:
	mulx r10, rax, [r12 + rcx*8 + 16]
	adcx rax, r11
	adox rax, [r14 + rcx*8 + 16]
	mov [r14 + rcx*8 + 16], rax
.r1k3:
	mulx r11, rax, [r12 + rcx*8 + 24]
	adcx rax, r10
	adox rax, [r14 + rcx*8 + 24]
	mov [r14 + rcx*8 + 24], rax
	lea rcx, [rcx + 4]
	jrcxz .row1end
	jmp .row1
.row1end:
	adcx r11, [rsp]             ; + CF (no overflow: a high word is at most β - 2)
	adox r11, r15               ; + t_n
	mov r15, r11                ; t_n
	mov eax, 0
	adox rax, [rsp]             ; t_(n+1) = OF
	mov [rsp + 40], rax
	mov rbp, rbx
	imul rbp, r9                ; q (imul sets CF / OF: not inside a row; out of order it starts
	                            ; as soon as t_0 is known)

	; ---- t = (t + q·M) / β; words 0 and 1 apart: the new t_0 stays in rbx ----
	mov rdx, rbp
	xor eax, eax                ; CF = OF = 0
	mulx r11, rax, [r13 + r8*8] ; q·m_0
	adcx rax, rbx               ; 0, CF the carry
	mulx r10, rax, [r13 + r8*8 + 8]
	adcx rax, r11
	adox rax, [r14 + r8*8 + 8]  ; + t_1
	mov [r14 + r8*8], rax       ; the new t_0
	mov rbx, rax
	mov r11, r10
	mov rcx, [rsp + 24]
	jmp [rsp + 32]
	align 32
.row2:
	mulx r10, rax, [r13 + rcx*8]
	adcx rax, r11
	adox rax, [r14 + rcx*8]
	mov [r14 + rcx*8 - 8], rax
.r2k1:
	mulx r11, rax, [r13 + rcx*8 + 8]
	adcx rax, r10
	adox rax, [r14 + rcx*8 + 8]
	mov [r14 + rcx*8], rax
.r2k2:
	mulx r10, rax, [r13 + rcx*8 + 16]
	adcx rax, r11
	adox rax, [r14 + rcx*8 + 16]
	mov [r14 + rcx*8 + 8], rax
.r2k3:
	mulx r11, rax, [r13 + rcx*8 + 24]
	adcx rax, r10
	adox rax, [r14 + rcx*8 + 24]
	mov [r14 + rcx*8 + 16], rax
	lea rcx, [rcx + 4]
	jrcxz .row2end
	jmp .row2
.row2end:
	adcx r11, [rsp]
	adox r11, r15
	mov [r14 - 8], r11          ; t_(n-1)
	mov r15, [rsp + 40]
	adox r15, [rsp]             ; t_n = t_(n+1) + OF (0 or 1)
	add rsi, 8
	cmp rsi, rdi
	jne .outer

	add rsp, 48
	lea r11, [r8 + 1]           ; 1 - n
	MONT_FINAL
	MONT_LEAVE

	; 3 .. 16 words (eax): the straight bodies, the arguments untouched
.small:
	cmp eax, 4
	jb KREF(Fullint64MontMul3WIN_adx)
	je KREF(Fullint64MontMul4WIN_adx)
	cmp eax, 6
	jb KREF(Fullint64MontMul5WIN_adx)
	je KREF(Fullint64MontMul6WIN_adx)
	cmp eax, 8
	jb KREF(Fullint64MontMul7WIN_adx)
	je KREF(Fullint64MontMul8WIN_adx)
	cmp eax, 10
	jb KREF(Fullint64MontMul9WIN_adx)
	je KREF(Fullint64MontMul10WIN_adx)
	cmp eax, 12
	jb KREF(Fullint64MontMul11WIN_adx)
	je KREF(Fullint64MontMul12WIN_adx)
	cmp eax, 14
	jb KREF(Fullint64MontMul13WIN_adx)
	je KREF(Fullint64MontMul14WIN_adx)
	cmp eax, 15
	je KREF(Fullint64MontMul15WIN_adx)
	jmp KREF(Fullint64MontMul16WIN_adx)

	; the entries into the groups of four (offsets from the table)
.entry1:
	dd .row1 - .entry1, .r1k1 - .entry1, .r1k2 - .entry1, .r1k3 - .entry1
.entry2:
	dd .row2 - .entry2, .r2k1 - .entry2, .r2k2 - .entry2, .r2k3 - .entry2

	align 64
