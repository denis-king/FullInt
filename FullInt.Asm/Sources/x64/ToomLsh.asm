default rel
%include "abi.inc"

; =============================================================================
;  Fused passes for the Karatsuba / Toom levels (C++ only; the counterpart of arm64/ToomLsh.s).
;  New code: in the section after the kernels' block (CODE_SECTION_TAIL), so the kernels before
;  it keep their places.
;
;  The middle of a Karatsuba level in one pass (Karatsuba.cpp, KaraDirectX; BMI2 + ADX):
;    uint64 Fullint64KaraMidAddWIN_adx(uint64* p, const uint64* zmEnd, int64 m, int64 hl)
;    uint64 Fullint64KaraMidSubWIN_adx(uint64* p, const uint64* zmEnd, int64 m, int64 hl)
;  p: past the lowest word of r (z0 in r's low 2m words, z2 above; position i at p[-1 - i]);
;  zmEnd: past the lowest word of zm (2m words); hl: z2h's words (<= m). Writes, for i < m,
;    H = z0h + z2l,  r[m + i] = z0l + H +- zml,  r[2m + i] = H + z2h +- zmh
;  and returns the two carries still to add, each in -1..3: at 2m (bits 0-7, + 1) and at 3m
;  (bits 8-15, + 1) - as the AArch64 kernel. Where the level took five passes over m to 2m
;  words (four AddN calls and a SubN / AddN, each with its own carry loop).
;  Four positions a step, three phases: H on CF alone (adc), the low block with c1 on CF and
;  d1 on OF, the high block with c2 on CF and d2 on OF (adcx / adox); between the phases the
;  chains wait in r8 (cH as 0 / -1) and four bytes on the stack (setc / seto; restored by
;  add -1 for CF and adox with 2^64 - 1 for OF). A subtraction adds the complement: d starts
;  at 1 (no borrow) and the result takes 1 off it.
;  Registers (Win64 body): r10 z0l, r11 z0h / the low block, r12 z2l / the high block, r13 z2h,
;  r14 zml, r15 zmh (each past its next word); rbx, rbp, rsi, rdi H; rax the word, rdx zm's
;  complement; rcx the steps; r8 cH; r9 the positions without z2h.
; =============================================================================

%ifdef FULLINT_CPP
CODE_SECTION_TAIL

; restore CF from the byte at [rsp + %1] and OF from the byte at [rsp + %2] (0 / 1 each)
%macro KM_FLAGS_IN 2
	movzx eax, byte [rsp + %1]
	add rax, -1                 ; CF = the byte, OF = 0
	movzx edx, byte [rsp + %2]
	adox rdx, [rel KaraMidOnes]        ; OF = the byte (adox: its unsigned carry, 1 + 2^64 - 1)
%endmacro

%macro KM_FLAGS_OUT 2
	setc byte [rsp + %1]
	seto byte [rsp + %2]
%endmacro

; one word of the low block (%1: 0 / -8 / -16 / -24 below the pointers, %2 the H register)
%macro KM_LOW 3
	mov rax, [r10 + %1 - 8]
	adcx rax, %2
%ifidn %3, sub
	mov rdx, [r14 + %1 - 8]
	not rdx
	adox rax, rdx
%else
	adox rax, [r14 + %1 - 8]
%endif
	mov [r11 + %1 - 8], rax
%endmacro

; one word of the high block (%4: 1 with z2h, 0 without)
%macro KM_HIGH 4
%if %4
	mov rax, [r13 + %1 - 8]
%else
	mov eax, 0                  ; (mov: the flags stay)
%endif
	adcx rax, %2
%ifidn %3, sub
	mov rdx, [r15 + %1 - 8]
	not rdx
	adox rax, rdx
%else
	adox rax, [r15 + %1 - 8]
%endif
	mov [r12 + %1 - 8], rax
%endmacro

; four positions: %1 add / sub, %2 1 with z2h
%macro KM_FOUR 2
	bt r8, 0                    ; CF = cH
	mov rbx, [r11 - 8]
	adc rbx, [r12 - 8]
	mov rbp, [r11 - 16]
	adc rbp, [r12 - 16]
	mov rsi, [r11 - 24]
	adc rsi, [r12 - 24]
	mov rdi, [r11 - 32]
	adc rdi, [r12 - 32]
	sbb r8, r8
	KM_FLAGS_IN 0, 1
	KM_LOW 0, rbx, %1
	KM_LOW -8, rbp, %1
	KM_LOW -16, rsi, %1
	KM_LOW -24, rdi, %1
	KM_FLAGS_OUT 0, 1
	KM_FLAGS_IN 2, 3
	KM_HIGH 0, rbx, %1, %2
	KM_HIGH -8, rbp, %1, %2
	KM_HIGH -16, rsi, %1, %2
	KM_HIGH -24, rdi, %1, %2
	KM_FLAGS_OUT 2, 3
	lea r10, [r10 - 32]
	lea r11, [r11 - 32]
	lea r12, [r12 - 32]
%if %2
	lea r13, [r13 - 32]
%endif
	lea r14, [r14 - 32]
	lea r15, [r15 - 32]
%endmacro

%macro KM_ONE 2
	bt r8, 0
	mov rbx, [r11 - 8]
	adc rbx, [r12 - 8]
	sbb r8, r8
	KM_FLAGS_IN 0, 1
	KM_LOW 0, rbx, %1
	KM_FLAGS_OUT 0, 1
	KM_FLAGS_IN 2, 3
	KM_HIGH 0, rbx, %1, %2
	KM_FLAGS_OUT 2, 3
	lea r10, [r10 - 8]
	lea r11, [r11 - 8]
	lea r12, [r12 - 8]
%if %2
	lea r13, [r13 - 8]
%endif
	lea r14, [r14 - 8]
	lea r15, [r15 - 8]
%endmacro

; rcx positions: the singles to a multiple of four, then the steps of four
%macro KM_RUN 3
	mov rax, rcx
	shr rcx, 2
	and eax, 3
	jz %%four
	mov [rsp + 8], rcx
	mov rcx, rax
%%one:
	KM_ONE %1, %2
	dec rcx
	jnz %%one
	mov rcx, [rsp + 8]
%%four:
	test rcx, rcx
	jz %%end
%%loop:
	KM_FOUR %1, %2
	dec rcx
	jnz %%loop
%%end:
%endmacro

; %1 add / sub, %2 d's start (0 / 1)
%macro KM_BODY 2
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
	sub rsp, 24                 ; [rsp] c1 d1 c2 d2 (bytes), [rsp + 8] a count
	mov dword [rsp], (%2 << 8) | (%2 << 24)
	lea rax, [r8*8]             ; 8m
	mov r10, rcx                ; z0l
	mov r11, rcx
	sub r11, rax                ; z0h / the low block
	mov r12, r11
	sub r12, rax                ; z2l / the high block
	mov r13, r12
	sub r13, rax                ; z2h
	mov r14, rdx                ; zml
	mov r15, rdx
	sub r15, rax                ; zmh
	sub r8, r9
	mov [rsp + 16], r8          ; the positions without z2h
	xor r8d, r8d                ; cH
	mov rcx, r9
	KM_RUN %1, 1, 0
	mov rcx, [rsp + 16]
	KM_RUN %1, 0, 0
	; at 2m: cH + c1 + d1 + 1 - d's start; at 3m: cH + c2 + d2 + 1 - d's start
	movzx eax, byte [rsp]
	movzx edx, byte [rsp + 1]
	add eax, edx
	sub eax, r8d                ; cH (r8 = -cH)
	add eax, 1 - %2
	movzx ecx, byte [rsp + 2]
	movzx edx, byte [rsp + 3]
	add ecx, edx
	sub ecx, r8d
	add ecx, 1 - %2
	movzx eax, al
	movzx ecx, cl
	shl ecx, 8
	or eax, ecx
	add rsp, 24
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	WRET
%endmacro

ENTRY Fullint64KaraMidAddWIN_adx
	WIN64_ARGS
	KM_BODY add, 0

ENTRY Fullint64KaraMidSubWIN_adx
	WIN64_ARGS
	KM_BODY sub, 1

; =============================================================================
;  uint64 Fullint64DivExactMWIN_adx(const uint64* a, uint64* q, int64 len, uint64 m)   (BMI2 + ADX)
;  q = a / d for an a known to be a multiple of d, d an odd divisor of 2^64 - 1 (3, 5, 15, 17,
;  51, 85, 255, 257, ...), m = (2^64 - 1) / d; len >= 1 words, q may be a. a / d = a·m / (2^64 - 1),
;  and y = a·m = q·2^64 - q gives from the low end
;    q_i = q_(i-1) - y_i - borrow
;  - a subtraction chain on top of the products a_i·m, none of them on it (the Hensel division
;  by a word waits on two products a word: Fullint64DivExactWIN, 7-9 cycles a word on Zen 3;
;  this one ~2.1). y_i = lo(a_i·m) + hi(a_(i-1)·m) on CF (adcx), q_i = q_(i-1) + ~y_i + carry
;  on OF (adox, the carry 1 - borrow, starting at 1). Returns 0 when a was a multiple of d (the
;  top word of y against q's: y_len = q_(len-1) - borrow).
;  Registers: rsi a, rdi q (each past its next word), rdx m, rcx the words (singles, then
;  steps of four), r11 the steps, r8 / r9 the high words (alternating), rax y, r10 q_i.
; =============================================================================
%macro DE3_WORD 3                   ; %1 the displacement, %2 the high word out, %3 the previous one
	mulx %2, rax, [rsi + %1]
	adcx rax, %3
	not rax
	adox r10, rax
	mov [rdi + %1], r10
%endmacro

ENTRY Fullint64DivExactMWIN_adx
	WIN64_ARGS
	push rsi
	push rdi
	lea rsi, [rcx + r8*8]       ; past a's lowest word
	lea rdi, [rdx + r8*8]
	mov r11, r8
	shr r11, 2                  ; the steps of four
	mov rcx, r8
	and ecx, 3                  ; the single words first
	mov rdx, r9                 ; m
	xor r8d, r8d                ; the previous high word; CF = OF = 0
	xor r10d, r10d              ; q_(-1)
	mov rax, -1
	mov r9d, 1
	adox r9, rax                ; OF = 1: no borrow into the first word
.de3One:
	jrcxz .de3Steps
	DE3_WORD -8, r9, r8
	mov r8, r9
	lea rsi, [rsi - 8]
	lea rdi, [rdi - 8]
	lea rcx, [rcx - 1]
	jmp .de3One
.de3Steps:
	mov rcx, r11
.de3Step:
	jrcxz .de3End
	DE3_WORD -8, r9, r8
	DE3_WORD -16, r8, r9
	DE3_WORD -24, r9, r8
	DE3_WORD -32, r8, r9
	lea rsi, [rsi - 32]
	lea rdi, [rdi - 32]
	lea rcx, [rcx - 1]
	jmp .de3Step
.de3End:
	mov eax, 0
	adcx r8, rax                ; y's top word
	adox r10, rax               ; q's top word + the carry
	lea rax, [r10 - 1]
	sub rax, r8                 ; 0 when exact
	pop rdi
	pop rsi
	WRET

align 8
KaraMidOnes:
	dq -1

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
%endif
