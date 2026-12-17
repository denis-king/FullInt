default rel
%include "abi.inc"
CODE_SECTION

; =============================================================================
;  Magnitude shifts with AVX2 (Haswell, Zen and later; OS ymm support).
;  New kernels next to Shift.asm (the baseline, kept as is); picked at start-up when
;  Fullint64CpuFeatures reports AVX2. Same contracts (index 0 = most significant word):
;
;    void Fullint64ShlWIN_avx2(A, R, int lenA, int lenR, int shift)
;      lenR >= lenA + ws + 1;  R = [lead zeros][A shifted: lenA + 1 words][ws zeros]
;      R does not overlap A
;    void Fullint64ShrWIN_avx2(A, R, int lenA, int lenR, int shift)
;      lenR >= max(lenA - ws, 1);  R = [lead zeros][A[0 .. lenA-ws-1] shifted right by s];
;      R may alias A
;    shift = ws * 64 + s
;
;  Every result word comes from two neighbouring words of A:
;    Shl:  R[lead + k] = (A[k-1] << s) | (A[k] >> (64 - s))      (A[-1] = A[lenA] = 0)
;    Shr:  R[lead + k] = (A[k] >> s)   | (A[k-1] << (64 - s))    (A[-1] = 0)
;  - the word at the lower address shifted left, the next one shifted right (Shl by s and
;  64 - s, Shr by 64 - s and s): the two counts go to xmm4 (left) and xmm5 (right) and the
;  words of the middle (k = 1 .. count - 1) are the same code for both (SHIFT_MIDDLE): eight
;  words a pass (two 32-byte loads one word apart, vpsllq / vpsrlq, vpor), then four, then the
;  rest. vpsllq / vpsrlq give 0 for a count of 64, so s = 0 needs no branch.
;
;  The passes go down from the low end (the high addresses), and k = 0 is stored last: a
;  result word lies one word above the lower of its two source words, so when R's and A's
;  buffers sit at the same offset in their 4 KiB pages (two buffers of one size class: the
;  usual case) a pass going up loads, eight bytes into the words the pass before has just
;  stored as far as the page offset tells - and waits for that store. Going down, a pass's
;  loads end where the stores of the pass before begin. Zen 3, a << 13 / a >> 13 of the
;  kernels alone (cycles; four words a pass with two branches and a word tail, Shl going up
;  -> now): see the commit.
;
;  Shr may run in place (R = A, any lead): every pass reads its words before it stores, its
;  stores lie at or above the words it read, and later passes read only below them; the lead
;  zeros go last. So Shr's rest is two words and one (Shl's: the first four again over the
;  pass before - R is not A - no word tail).
;
;  Registers (Win64 volatile only): rcx A, r9 R[lead], rdx the middle's words, rax the words
;  left, r8 the word k = 0 until the end, r10 / r11 the zeros; xmm0-5. vzeroupper on return.
; =============================================================================

; zero %2 words at [%1], upwards; %1, %2 are advanced / used up (ymm3 = 0)
%macro ZERO_UP 2
%%blocks:
	cmp %2, 4
	jb %%words
	vmovdqu [%1], ymm3
	add %1, 32
	sub %2, 4
	jmp %%blocks
%%words:
	test %2, %2
	jz %%done
	mov qword [%1], 0
	add %1, 8
	dec %2
	jmp %%words
%%done:
%endmacro

; four (ymm) / two (xmm) words: [%1 ..] << xmm4 | [%1 + 8 ..] >> xmm5 -> [%2 ..]
%macro MID4 3
	vmovdqu %3 %+ 0, [%1]
	vmovdqu %3 %+ 1, [%1 + 8]
	vpsllq %3 %+ 0, %3 %+ 0, xmm4
	vpsrlq %3 %+ 1, %3 %+ 1, xmm5
	vpor %3 %+ 0, %3 %+ 0, %3 %+ 1
	vmovdqu [%2], %3 %+ 0
%endmacro

; the middle: rdx > 0 words, word j (0 ..) = [rcx + j*8] << xmm4 | [rcx + j*8 + 8] >> xmm5
; -> [r9 + j*8 + 8], going down; %1 = 1: the rest as the first four again (R is not A)
%macro SHIFT_MIDDLE 1
	mov rax, rdx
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
%if %1
	cmp rdx, 4
	jb %%small
	MID4 rcx, r9 + 8, ymm               ; the first four words (over the pass before)
	jmp %%done
%endif
%%small:                                ; one to three words left
	test al, 2
	jz %%one
	MID4 rcx + rax*8 - 16, r9 + rax*8 - 8, xmm
%%one:
	test al, 1
	jz %%done
	vmovq xmm0, [rcx]
	vmovq xmm1, [rcx + 8]
	vpsllq xmm0, xmm0, xmm4
	vpsrlq xmm1, xmm1, xmm5
	vpor xmm0, xmm0, xmm1
	vmovq [r9 + 8], xmm0
%%done:
%endmacro

; System V: the Win64 registers from System V's and the shift (the fifth argument, r8 there) in
; eax - no stack, no frame (WIN64_ARGS's frame cost a short shift about 1 ns on Linux)
%macro SHIFT_ARGS 0
%ifdef FULLINT_WIN64
	movsxd r8, r8d              ; lenA
	movsxd r9, r9d              ; lenR
	mov eax, [rsp+28h]          ; shift
%else
	mov eax, r8d                ; shift
	movsxd r8, edx              ; lenA
	movsxd r9, ecx              ; lenR
	mov rcx, rdi
	mov rdx, rsi
%endif
%endmacro

ENTRY Fullint64ShrWIN_avx2
	SHIFT_ARGS
	mov r10, rax
	shr r10, 6                  ; ws
	and eax, 63                 ; s
	vmovd xmm5, eax             ; s: the right shift
	mov r11d, 64
	sub r11d, eax
	vmovd xmm4, r11d            ; 64 - s: the left one
	sub r8, r10                 ; count = lenA - ws source words
	jle .allZero
	mov r11, rdx                ; R
	mov r10, r9
	sub r10, r8                 ; lead = lenR - count (zeroed last)
	lea r9, [rdx + r10*8]       ; R[lead]: k = 0's place
	vmovq xmm0, [rcx]           ; k = 0: A[0] >> s, stored last
	vpsrlq xmm0, xmm0, xmm5
	lea rdx, [r8 - 1]           ; the middle: k = 1 .. count - 1
	vmovq r8, xmm0
	test rdx, rdx
	jz .shrTop
	SHIFT_MIDDLE 0
.shrTop:
	mov [r9], r8
	vpxor ymm3, ymm3, ymm3
	ZERO_UP r11, r10            ; lead zeros, after every read of A
	vzeroupper
	ret

.allZero:                       ; lenA <= ws: everything shifted out
	vpxor ymm3, ymm3, ymm3
	ZERO_UP rdx, r9
	vzeroupper
	ret

; The file's part of the kernels' block keeps the size it had before these passes (Windows 240h,
; ELF 280h), so the kernels linked after this file stay where they were; Shl goes after the
; block (abi.inc, CODE_SECTION_TAIL). A change that outgrows the size fails here: move more to
; the tail, or accept that the kernels after this file move, and measure them.
%ifdef FULLINT_WIN64
	times 240h - ($ - $$) db 0CCh
%elifdef FULLINT_MACHO
	align 64, int3
%else
	times 280h - ($ - $$) db 0CCh
%endif

;------------------------------------------------------------------------------
CODE_SECTION_TAIL
ENTRY Fullint64ShlWIN_avx2
	SHIFT_ARGS
	mov r10, rax
	shr r10, 6                  ; ws
	and eax, 63                 ; s
	vmovd xmm4, eax             ; s: the left shift
	mov r11d, 64
	sub r11d, eax
	vmovd xmm5, r11d            ; 64 - s: the right one
	vpxor ymm3, ymm3, ymm3

	; lead zeros: lenR - lenA - 1 - ws words at R's top
	mov r11, r9
	sub r11, r8
	sub r11, 1
	sub r11, r10
	ZERO_UP rdx, r11
	mov r9, rdx                 ; R[lead]: k = 0's place
	lea rax, [rdx + r8*8 + 8]
	ZERO_UP rax, r10            ; ws zero words at the low end

	vmovq xmm0, [rcx + r8*8 - 8]    ; k = lenA: A[lenA-1] << s
	vpsllq xmm0, xmm0, xmm4
	vmovq [r9 + r8*8], xmm0
	vmovq xmm0, [rcx]           ; k = 0: A[0] >> (64 - s), stored last
	vpsrlq xmm0, xmm0, xmm5
	lea rdx, [r8 - 1]           ; the middle: k = 1 .. lenA - 1
	vmovq r8, xmm0
	test rdx, rdx
	jz .shlTop
	SHIFT_MIDDLE 1
.shlTop:
	mov [r9], r8
	vzeroupper
	ret

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
