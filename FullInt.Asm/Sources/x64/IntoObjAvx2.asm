default rel
%include "abi.inc"
CODE_SECTION_TAIL               ; a file added later: after the kernels' block (abi.inc)

; =============================================================================
;  x64, AVX2 (Haswell, Zen and later; OS ymm support): the C++ shifts into an existing result on
;  the number objects themselves, next to IntoObj.asm (SSE2, kept as is). C++ only: FullInt's
;  layout (IntoObj.asm; a static_assert in FullIntEngine.cpp). Picked by the caller when
;  Fullint64CpuFeatures reports AVX2 (KernelChoice::LogicAvx2, as ShiftAvx2.asm). The whole
;  common case in one call - the checks, the words' addresses, the words, the result's header -
;  and 0; anything else: 1 with nothing written (in the C++ library on Windows a jump on to its
;  general path with the arguments as they came - the caller has no frame of its own).
;
;    int Fullint64ShlObjWIN_avx2(FullInt* r, const FullInt* a, int shift)
;      r = a << shift when r is not a, a is not zero, shift > 0 and not a multiple of 64, r has
;      room (la + shift/64 + 1 words): r[i] = a[i-1] << b | a[i] >> (64 - b), b = shift % 64,
;      then shift/64 zero words; only r[0] can be zero. Any length.
;
;    int Fullint64ShrObjWIN_avx2(FullInt* r, const FullInt* a, int shift)
;      r = a >> shift when r is not a, a is not negative, 0 < shift < 64, r has room (la words):
;      r[i] = a[i] >> b | a[i-1] << (64 - b); only r[0] can be zero (one word stays). Any length.
;
;  Both are one loop: every word of the middle comes from two neighbouring words of a - the one
;  at the lower address shifted left, the next one shifted right (Shl: by b and 64 - b; Shr: by
;  64 - b and b) - so the two counts go to xmm4 (left) and xmm5 (right) and the words are the
;  same code: eight words a pass (two 32-byte loads one word apart, vpsllq / vpsrlq by a count
;  in a register, vpor), then four, then the first four over the pass before (r is not a: the
;  overlap writes the same words again) - no word-by-word tail; under four words: two, one.
;  Zen 3: 0.36-0.4 cycles a word at eight a pass (four a pass with two branches: 0.5; SSE2 two a
;  pass: 0.87); 8 words 16 cycles the call, 32 words 26, 64 words 37.
;
;  The passes go down from the low end (the high addresses), and r[0] is stored last: a result
;  word lies one word above the lower of its two source words, so when r's and a's buffers sit
;  at the same offset in their 4 KiB pages (two buffers of one size class, two large blocks:
;  the usual case) a pass going up would load, eight bytes into the words the pass before has
;  just stored, as far as the page offset tells - the load waits for that store (Zen 3: 33-64
;  words 40-49 cycles instead of 26-37). Going down, a pass's loads end where the stores of the
;  pass before begin.
;
;  Registers (Win64 volatile only): r11 r, rcx a's words, r9 r's words, r10 la, rdx the middle's
;  words, rax the words left, r8 r[0] until the end; xmm0-5. vzeroupper on return.
; =============================================================================

%define OBJ_CAP  40h
%define OBJ_OFF  44h
%define OBJ_SIZE 48h
%define OBJ_NEG  4Ch
%define OBJ_INLINE 8

; the middle: rdx words, word j (0 ..) = [rcx + j*8] << xmm4 | [rcx + j*8 + 8] >> xmm5 -> [r9 + j*8 + 8].
; rax clobbered
%macro MID4 3                           ; %1 the source at word j, %2 the destination, %3 ymm / xmm pair
	vmovdqu %3 %+ 0, [%1]
	vmovdqu %3 %+ 1, [%1 + 8]
	vpsllq %3 %+ 0, %3 %+ 0, xmm4
	vpsrlq %3 %+ 1, %3 %+ 1, xmm5
	vpor %3 %+ 0, %3 %+ 0, %3 %+ 1
	vmovdqu [%2], %3 %+ 0
%endmacro

%macro SHIFT_MIDDLE 0
	mov rax, rdx                        ; the words left: the passes go down from the low end
	cmp rax, 8
	jb %%four
	align 32
%%eight:
	vmovdqu ymm0, [rcx + rax*8 - 64]
	vmovdqu ymm1, [rcx + rax*8 - 56]
	vmovdqu ymm2, [rcx + rax*8 - 32]
	vmovdqu ymm3, [rcx + rax*8 - 24]
	vpsllq ymm0, ymm0, xmm4
	vpsrlq ymm1, ymm1, xmm5
	vpsllq ymm2, ymm2, xmm4
	vpsrlq ymm3, ymm3, xmm5
	vpor ymm0, ymm0, ymm1
	vpor ymm2, ymm2, ymm3
	vmovdqu [r9 + rax*8 - 56], ymm0
	vmovdqu [r9 + rax*8 - 24], ymm2
	sub rax, 8
	cmp rax, 8
	jae %%eight
%%four:
	cmp rax, 4
	jb %%tail
	MID4 rcx + rax*8 - 32, r9 + rax*8 - 24, ymm
	sub rax, 4
%%tail:
	test rax, rax
	jz %%done
	cmp rdx, 4
	jb %%small
	MID4 rcx, r9 + 8, ymm               ; the first four words (over the pass before)
	jmp %%done
%%small:                                ; one to three words in all
	test dl, 2
	jz %%one
	MID4 rcx + rax*8 - 16, r9 + rax*8 - 8, xmm
%%one:
	test dl, 1
	jz %%done
	vmovq xmm0, [rcx]
	vmovq xmm1, [rcx + 8]
	vpsllq xmm0, xmm0, xmm4
	vpsrlq xmm1, xmm1, xmm5
	vpor xmm0, xmm0, xmm1
	vmovq [r9 + 8], xmm0
%%done:
%endmacro

%ifdef FULLINT_CPP
%ifdef FULLINT_WIN64
	extern Fullint64ShlIntoGeneral
	extern Fullint64ShrIntoGeneral
%endif
%endif

; System V: the Win64 registers from System V's - no stack, no frame (WIN64_ARGS's frame cost a
; short shift into a result about 1 ns on Linux)
%macro OBJ_ARGS 0
%ifndef FULLINT_WIN64
	mov r8, rdx
	mov rcx, rdi
	mov rdx, rsi
%endif
%endmacro

ENTRY Fullint64ShlObjWIN_avx2
	OBJ_ARGS
	cmp rcx, rdx                  ; (rcx r, rdx a, r8 shift kept until every check has passed)
	je .shlNo
	test r8d, r8d
	jle .shlNo                    ; 0 or negative
	test r8d, 63
	jz .shlNo                     ; whole words: a copy (the C++ path)
	mov r10d, [rdx + OBJ_SIZE]    ; la
	mov eax, r8d
	shr eax, 6
	lea eax, [rax + r10 + 1]      ; n
	cmp eax, [rcx + OBJ_CAP]
	ja .shlNo
	mov r11, rcx                  ; r
	mov r9d, [rdx + OBJ_OFF]
	mov rcx, [rdx]
	cmp dword [rdx + OBJ_CAP], OBJ_INLINE
	cmovbe rcx, rdx
	lea rcx, [rcx + r9*8]         ; a's words from the top
	cmp r10d, 1
	jne .shlGo
	cmp qword [rcx], 0
	jne .shlGo
	mov rcx, r11                  ; zero: the C++ path with the arguments as they came
	jmp .shlNo
.shlGo:
	mov [r11 + OBJ_SIZE], eax     ; n (a leading zero word taken off below)
	movzx eax, byte [rdx + OBJ_NEG]
	mov [r11 + OBJ_NEG], al
	mov r9, [r11]
	cmp dword [r11 + OBJ_CAP], OBJ_INLINE
	cmovbe r9, r11                ; r's words from the top
	mov eax, r8d
	and eax, 63                   ; b
	vmovd xmm4, eax
	neg eax
	add eax, 64
	vmovd xmm5, eax               ; 64 - b
	vmovq xmm2, [rcx]             ; r[0] = a[0] >> (64 - b): stored last
	vpsrlq xmm2, xmm2, xmm5
	vmovq xmm1, [rcx + r10*8 - 8] ; r[la] = a[la-1] << b
	vpsllq xmm1, xmm1, xmm4
	vmovq [r9 + r10*8], xmm1
	shr r8d, 6                    ; shift / 64 zero words below r[la]
	jz .shlWords
	lea rax, [r9 + r10*8]
.shlZero:
	mov qword [rax + 8], 0
	add rax, 8
	dec r8d
	jnz .shlZero
.shlWords:
	vmovq r8, xmm2
	lea rdx, [r10 - 1]            ; r[1 .. la-1]: a[i-1] << b | a[i] >> (64 - b)
	test rdx, rdx
	jz .shlLead
	SHIFT_MIDDLE
.shlLead:                         ; r[0] zero: one word off (a's top bits all went to r[1])
	mov [r9], r8
	xor eax, eax
	test r8, r8
	sete al
	mov [r11 + OBJ_OFF], eax
	sub [r11 + OBJ_SIZE], eax
	xor eax, eax
	vzeroupper
	ret
.shlNo:                           ; not this case: the arguments untouched
%ifdef FULLINT_CPP
%ifdef FULLINT_WIN64
	jmp Fullint64ShlIntoGeneral   ; the C++ library: on to its general path (a jump, its return is ours)
%endif
%endif
	mov eax, 1
	ret

	align 64
ENTRY Fullint64ShrObjWIN_avx2
	OBJ_ARGS
	cmp rcx, rdx                  ; (rcx r, rdx a, r8 shift kept until every check has passed)
	je .shrNo
	lea eax, [r8 - 1]
	cmp eax, 62
	ja .shrNo                     ; 1-63 bits only
	cmp byte [rdx + OBJ_NEG], 0
	jne .shrNo                    ; negative: floor rounding (the C++ path)
	mov r10d, [rdx + OBJ_SIZE]    ; la
	cmp r10d, [rcx + OBJ_CAP]
	ja .shrNo
	mov r11, rcx                  ; r
	mov r9d, [rdx + OBJ_OFF]
	mov rcx, [rdx]
	cmp dword [rdx + OBJ_CAP], OBJ_INLINE
	cmovbe rcx, rdx
	lea rcx, [rcx + r9*8]         ; a's words from the top
	mov r9, [r11]
	cmp dword [r11 + OBJ_CAP], OBJ_INLINE
	cmovbe r9, r11                ; r's words from the top
	vmovd xmm5, r8d               ; b: the right shift
	mov eax, 64
	sub eax, r8d
	vmovd xmm4, eax               ; 64 - b: the left one
	vmovq xmm2, [rcx]             ; r[0] = a[0] >> b: stored last
	vpsrlq xmm2, xmm2, xmm5
	vmovq r8, xmm2
	lea rdx, [r10 - 1]            ; r[1 .. la-1]: a[i-1] << (64 - b) | a[i] >> b
	test rdx, rdx
	jz .shrOne
	SHIFT_MIDDLE
	mov [r9], r8
	xor eax, eax                  ; r[0] zero: one word off
	test r8, r8
	sete al
	mov [r11 + OBJ_OFF], eax
	sub r10d, eax
	mov [r11 + OBJ_SIZE], r10d
	mov byte [r11 + OBJ_NEG], 0
	xor eax, eax
	vzeroupper
	ret
.shrOne:                          ; one word: it stays, zero or not
	mov [r9], r8
	mov dword [r11 + OBJ_OFF], 0
	mov dword [r11 + OBJ_SIZE], 1
	mov byte [r11 + OBJ_NEG], 0
	xor eax, eax
	ret
.shrNo:                           ; not this case: the arguments untouched
%ifdef FULLINT_CPP
%ifdef FULLINT_WIN64
	jmp Fullint64ShrIntoGeneral   ; the C++ library: on to its general path (a jump, its return is ours)
%endif
%endif
	mov eax, 1
	ret

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
%ifndef FULLINT_WIN64
	times 128 int3                ; System V: the frame-free entries shortened the file by 128 bytes -
                              ; padded back, so the kernels after it stay in place
%endif
