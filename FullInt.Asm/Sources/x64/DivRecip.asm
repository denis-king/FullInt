
default rel
%include "abi.inc"
CODE_SECTION

; =============================================================================
;  Division with a precomputed reciprocal of the divisor (Moller, Granlund: "Improved division
;  by invariant integers", IEEE Trans. Computers 2011; GMP divides the same way).
;  New kernels next to Div.asm / Div2Long.asm (the baseline, kept as is). Only mul / imul /
;  add / sub / shld and SSE2's 64-bit lane shifts (the entries' shifted copies) - they run on any
;  x86-64 (Core 2 included); picked at start-up unless FULLINT_CPU=baseline.
;
;  The divisor is the same for the whole division, so its reciprocal is computed once (one div
;  instruction); then every quotient word costs a multiplication or two instead of a div
;  (div r64: ~40-90 cycles on Core 2 / Skylake, ~10-18 on Zen 3; mul r64: 3-5).
;
;  Limbs big-endian (index 0 = most significant word), as everywhere in FullInt.
; =============================================================================


; =============================================================================
;  void Fullint64Div2longWIN_recip(A, d, Q, u64* r, int lenA)
;  The contract of Fullint64Div2longWin: d != 0, lenA >= 1; Q = A / d (lenA words), *r = A mod d.
;
;  d is normalized (shifted left by sh until its top bit is set), A is shifted by the same sh on
;  the fly (shld), the remainder shifted back at the end. Per word (2-by-1, Algorithm 4):
;    (q1:q0) = v * u1 + (u1 + 1 : u0)
;    r = u0 - q1 * d;  r > q0: q1 - 1, r + d;  r >= d (rare): q1 + 1, r - d
;  v = floor((b^2 - 1) / d) - b  (b = 2^64): one div.
;
;  Registers: r11 A, rsi d (normalized), rdi v, r8 Q, r9 r, r10 words left, cl sh,
;  rbx remainder (u1), r12 u0, r13 quotient word, rax / rdx scratch.
; =============================================================================

; one quotient word: u1 = rbx (< d), u0 = r12 -> [r8] (r8 advanced), remainder in rbx
%macro STEP_2BY1 0
	mov rax, rdi
	mul rbx                     ; rdx:rax = v * u1
	add rax, r12                ; q0
	adc rdx, rbx                ; q1 = high + u1 + carry
	lea r13, [rdx + 1]          ;      + 1
	mov rdx, r13
	imul rdx, rsi
	mov rbx, r12
	sub rbx, rdx                ; r = u0 - q1 * d   (mod b)
	cmp rax, rbx                ; r > q0: one too many
	sbb rdx, rdx
	add r13, rdx
	and rdx, rsi
	add rbx, rdx
	cmp rbx, rsi
	jb %%stored
	sub rbx, rsi                ; rare: one too few
	inc r13
%%stored:
	mov [r8], r13
	add r8, 8
%endmacro
ENTRY Fullint64Div2longWIN_recip
	SAVE56                      ; System V: lenA in r10
	ARGS4
	push rbx
	push rsi
	push rdi
	push r12
	push r13
%ifdef FULLINT_WIN64
	movsxd r10, dword [rsp+50h] ; lenA (28h + 5 pushes)
%else
	movsxd r10, r10d
%endif
	mov r11, rcx                ; A

	bsr rcx, rdx
	xor ecx, 63                 ; sh = 63 - top bit
	shl rdx, cl
	mov rsi, rdx                ; d normalized
	not rdx                     ; b - 1 - d  (< d: no overflow)
	mov rax, -1
	div rsi
	mov rdi, rax                ; v

	xor ebx, ebx
	mov rax, [r11]
	shld rbx, rax, cl           ; the bits shifted out of A[0] start the remainder (< d)
	dec r10
	jz .last
.words:                         ; A[i] with the top bits of A[i+1]
	mov r12, [r11]
	mov rax, [r11 + 8]
	shld r12, rax, cl
	add r11, 8
	STEP_2BY1
	dec r10
	jnz .words
.last:
	mov r12, [r11]
	shl r12, cl
	STEP_2BY1

	shr rbx, cl                 ; the remainder, not normalized
	mov [r9], rbx
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbx
	ret


; =============================================================================
;  void Fullint64DivWIN_recip(A, B, Q, R, int lenA, int lenB, u64* work)
;  lenA >= lenB >= 2, B without leading zero words (the callers send other cases to the
;  baseline kernel). Q: lenA - lenB + 1 words; R: lenB + 2 words as Fullint64DivWin leaves it
;  (R[0] = R[1] = 0, the remainder in R[2 ..]); work: lenA + 1 words of scratch.
;
;  Long division (Knuth D) on U = [0, A] in work, one quotient word per step, the window
;  W = U[j .. j + lenB] moving down by a pointer (no copying):
;    q^ from the top three words of W and the top two of B, both normalized by sh (shld on
;    the fly; B and U stay as they are): 3-by-2 division with the reciprocal v (Algorithm 5);
;    q^ is the exact quotient of those words, the true word is q^ or (rarely) q^ - 1.
;    W -= q^ * B (two words a pass, the carry in a register; q^ = 0 skips it - the first word
;    of a normalized divisor's quotient is mostly 0); negative: q^ - 1, W += B.
;  (n2, n1) == (d1, d0) - the only case the 3-by-2 cannot take - gives q^ = b - 1.
;  v = floor((b^3 - 1) / (d1 b + d0)) - b: the 2-by-1 reciprocal of d1 (one div), adjusted
;  for d0 (the 3-by-2 reciprocal).
;
;  Registers: rsi B, rdi W (top word), r8 Q, r9 lenB, r10 steps left, cl sh (the submul loop
;  uses rcx too: sh is reloaded from the home slot of r8 per step), r12 d1, r13 d0, r14 v,
;  rbx q^; rax / rdx / rbp / r11 / r15 scratch. R's address waits in the home slot of r9.
; =============================================================================

;------------------------------------------------------------------------------
;  u64 Fullint64DivQWIN_recip(A, B, Q, R, int lenA, int lenB, u64* work)   (and _recipadx)
;  The quotient alone, approximately (a guard word below it): Q' ~ floor(A*beta / B), lenA -
;  lenB + 2 words (the quotient and one guard word below it), R unused, work: lenA + 2
;  words. U = [0, A, 0]; the window moves down as above, but the multiply-subtract pass
;  leaves out every word of U below index L = steps + 2 (counted from U's top; a step uses
;  only the top min(lenB, steps left + 2) words of B): the last lenB - 3 steps get shorter
;  and shorter (2N / N: about half the passes' work). A left-out product q^ * (B's low words)
;  is below 2 beta^(1 - kept) of B at its step, 2 / beta of B at the last window's scale; all of
;  them below 2 lenB / beta of B: a q^ can be off only by a window that close to a boundary,
;  and the add-back corrects it as for any estimate, so
;    Q' = floor(A*beta / B) + {-1, 0, 1}
;  (the final window is in [0, B + that error)), returns 0. The caller takes Q'[0 .. steps - 2]
;  when the guard word is not 0 or beta - 1, otherwise checks that against A by one product.
;  (n2 n1) == (d1 d0) gives q^ = beta - 1 as above (with the error the window may then stay a
;  little above B: the next words and the bound take that). A window above B's top words
;  (n2 n1 > d1 d0) or a nonzero top word after the pass - only the left-out error can do
;  that - ends it: the rest of Q' is beta - 1, returns 1 (the caller divides exactly).
;------------------------------------------------------------------------------

; the long division; %1 the name, %2 = 1: the multiply-subtract pass with mulx / adcx / adox,
; %3 = 1: the approximate quotient (above)
%macro DIV_RECIP_LONG 3
ENTRY %1
	SAVE56                      ; System V: lenA, lenB in r10 / r11
	ARGS4
	HOME_ENTER                  ; System V: room for the home slots below (sh, R)
	push rbx
	push rbp
	push rsi
	push rdi
	push r12
	push r13
	push r14
	push r15
	mov [rsp+60h], r9           ; R (home slot of r9: 20h + 8 pushes)
%ifdef FULLINT_WIN64
	movsxd r10, dword [rsp+68h] ; lenA
	movsxd r9, dword [rsp+70h]  ; lenB
%else
	movsxd r10, r10d
	movsxd r9, r11d
%endif
	mov rdi, [rsp+78h]          ; work (System V: 8 + 48 + 8 pushes, the same place)
	mov rsi, rdx                ; B

	; U = [0, A]
	mov qword [rdi], 0
	xor eax, eax
.copyA:
	mov rdx, [rcx + rax*8]
	mov [rdi + rax*8 + 8], rdx
	inc rax
	cmp rax, r10
	jb .copyA
	sub r10, r9
	inc r10                     ; steps = lenA - lenB + 1
%if %3
	mov qword [rdi + rax*8 + 8], 0   ; U = [0, A, 0]
	inc r10                     ; one more step: the guard word
%endif

	; d1, d0: the top two words of B normalized
	mov r12, [rsi]
	bsr rcx, r12
	xor ecx, 63                 ; sh
	mov r13, [rsi + 8]
	xor eax, eax
	cmp r9, 2
	je .d0
	mov rax, [rsi + 16]
.d0:
	shld r12, r13, cl           ; d1
	shld r13, rax, cl           ; d0
	mov [rsp+58h], ecx          ; sh (home slot of r8): rcx is a temp in the submul loop

	; v: 2-by-1 reciprocal of d1, then adjusted for d0
	mov rdx, r12
	not rdx
	mov rax, -1
	div r12
	mov r14, rax
	mov rax, r12
	imul rax, r14               ; p = d1 * v (mod b)
	add rax, r13                ; p += d0
	jnc .inv1
	dec r14
	cmp rax, r12
	jb .inv0
	dec r14
	sub rax, r12
.inv0:
	sub rax, r12
.inv1:
	mov rbx, rax
	mov rax, r13
	mul r14                     ; t1:t0 = d0 * v
	add rbx, rdx                ; p += t1
	jnc .invDone
	dec r14
	cmp rbx, r12
	jb .invDone
	ja .inv2
	cmp rax, r13
	jb .invDone
.inv2:
	dec r14
.invDone:

.step:
	; n2, n1, n0: the top three words of W normalized
	mov rbx, [rdi]
	mov r11, [rdi + 8]
	mov r15, [rdi + 16]
	xor eax, eax
	cmp r9, 2
	je .w3                      ; W has three words: nothing below them in the window
	mov rax, [rdi + 24]
.w3:
	shld rbx, r11, cl
	shld r11, r15, cl
	shld r15, rax, cl
%if %3
	cmp rbx, r12
	jb .estimate
	ja .saturate                ; (n2, n1) > (d1, d0): the left-out error only
	cmp r11, r13
	je .qMax                    ; (n2, n1) == (d1, d0): q^ = beta - 1 (exact data, all-ones B)
	ja .saturate
%else
	cmp rbx, r12
	jne .estimate
	cmp r11, r13
	je .qMax                    ; (n2, n1) == (d1, d0)
%endif

.estimate:                      ; 3-by-2: (n2 n1 n0) / (d1 d0) -> rbx
	mov rax, r14
	mul rbx                     ; rdx:rax = v * n2
	add rax, r11
	adc rdx, rbx                ; (q : q0) += (n2 : n1)
	mov rbx, rdx                ; q
	mov rbp, rax                ; q0
	mov rax, r12
	imul rax, rbx
	sub r11, rax                ; r1 = n1 - d1 * q
	sub r15, r13
	sbb r11, r12                ; (r1 : r0) = (r1 : n0) - (d1 : d0)
	mov rax, r13
	mul rbx                     ; t1:t0 = d0 * q
	sub r15, rax
	sbb r11, rdx                ; (r1 : r0) -= (t1 : t0)
	inc rbx                     ; q + 1
	cmp r11, rbp
	sbb rax, rax
	not rax                     ; mask = r1 >= q0
	add rbx, rax                ; q - 1
	mov rdx, rax
	and rax, r13
	and rdx, r12
	add r15, rax
	adc r11, rdx                ; (r1 : r0) += mask & (d1 : d0)
	cmp r11, r12
	jae .estimateFix            ; rare: (r1 : r0) >= (d1 : d0)

.submul:                        ; W -= q^ * B, from the low end
	test rbx, rbx
	jz .stored                  ; q^ = 0 (the top word of a normalized divisor's quotient): W stays
%if %2
	; mulx / adcx / adox: the product q^·B[i] + the previous high half on the CF chain, then
	; W[i] + ~that + 1 on the OF chain (a subtraction as an add); loop control by lea / jrcxz
	mov rdx, rbx
	mov rcx, r9                 ; index (rcx free here: sh reloaded per step)
%if %3
	lea rax, [r10 + 2]          ; the words of B kept: min(lenB, steps left + 2)
	cmp rcx, rax
	cmova rcx, rax
%endif
	xor r11d, r11d              ; the previous high half; OF = 1 (the + 1), CF = 0 set below
	test ecx, 1                 ; (flags: only OF / CF matter from here, and test clears both:
	jz .submulAdxPairs          ;  set them again below)
	mov al, 7Fh
	add al, 1
	mulx r15, rax, [rsi + rcx*8 - 8]   ; an odd count: one word first
	adcx rax, r11
	mov r11, r15
	not rax
	adox rax, [rdi + rcx*8]
	mov [rdi + rcx*8], rax
	lea rcx, [rcx - 1]
	jmp .submulAdxPairs2
.submulAdxPairs:
	mov al, 7Fh
	add al, 1
.submulAdxPairs2:               ; two words a pass
	mulx r15, rax, [rsi + rcx*8 - 8]
	adcx rax, r11
	not rax
	adox rax, [rdi + rcx*8]
	mov [rdi + rcx*8], rax
	mulx r11, rax, [rsi + rcx*8 - 16]
	adcx rax, r15
	not rax
	adox rax, [rdi + rcx*8 - 8]
	mov [rdi + rcx*8 - 8], rax
	lea rcx, [rcx - 2]
	jrcxz .submulAdxTop
	jmp .submulAdxPairs2
.submulAdxTop:
	adcx r11, rcx               ; the top of the product (+ CF; rcx = 0)
	not r11
	mov rax, [rdi]
	adox rax, r11
	mov [rdi], rax
	seto al                     ; 0: a borrow out of the top - W < 0
	test al, al
	jz .addBack
%if %3
	cmp qword [rdi], 0
	jne .saturate               ; the window reached B (the left-out error)
%endif
%else
	mov rbp, r9
%if %3
	lea rax, [r10 + 2]          ; the words of B kept: min(lenB, steps left + 2)
	cmp rbp, rax
	cmova rbp, rax
%endif
	xor r11d, r11d              ; carry
	test ebp, 1
	jz .submulPairs
	mov rax, [rsi + rbp*8 - 8]  ; odd lenB: the lowest word alone
	mul rbx
	sub [rdi + rbp*8], rax
	adc rdx, 0
	mov r11, rdx
	dec rbp
.submulPairs:                   ; two words a pass: the product carries and the borrow
	mov rax, [rsi + rbp*8 - 8]  ; meet once per pass (rcx free here: sh reloaded per step)
	mul rbx
	add rax, r11
	adc rdx, 0
	mov r15, rax                ; low word's product, low half
	mov rcx, rdx
	mov rax, [rsi + rbp*8 - 16]
	mul rbx
	add rax, rcx                ; + the low word's high half
	adc rdx, 0
	sub [rdi + rbp*8], r15
	sbb [rdi + rbp*8 - 8], rax
	adc rdx, 0
	mov r11, rdx
	sub rbp, 2
	jnz .submulPairs
	sub [rdi], r11
	jc .addBack                 ; rare: q^ was one too many
%if %3
	jnz .saturate               ; the window reached B (the left-out error)
%endif
%endif
.stored:
	mov [r8], rbx
	add r8, 8
	add rdi, 8                  ; the next window: one word down
	mov ecx, [rsp+58h]          ; sh
	dec r10
	jnz .step
%if %3
	xor eax, eax                ; 0: Q' within 1
.done:
%else

	; the remainder: the last window's low lenB words (its top word is 0) -> R[2 ..]
	mov rdx, [rsp+60h]
	xor eax, eax
	mov [rdx], rax
	mov [rdx + 8], rax
	xor ecx, ecx
.copyR:
	mov rax, [rdi + rcx*8]
	mov [rdx + rcx*8 + 16], rax
	inc rcx
	cmp rcx, r9
	jb .copyR
%endif

	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	HOME_RET

;------------------------------------------------------------------------------
; cold paths
;------------------------------------------------------------------------------
.qMax:
	mov rbx, -1
	jmp .submul

.estimateFix:                   ; flags of cmp r1, d1
	ja .estimateInc
	cmp r15, r13
	jb .submul
.estimateInc:
	inc rbx
	jmp .submul

%if %3
.saturate:                      ; the rest of Q' (this word on) is beta - 1
	mov qword [r8], -1
	add r8, 8
	dec r10
	jnz .saturate
	mov eax, 1                  ; 1: saturated
	jmp .done
%endif

.addBack:                       ; W < 0: q^ - 1, W += B (until the carry comes out of the top)
	dec rbx
	mov rbp, r9
%if %3
	lea rax, [r10 + 2]          ; the same words of B as the pass
	cmp rbp, rax
	cmova rbp, rax
%endif
	xor eax, eax                ; CF = 0
.addBackLoop:
	mov rax, [rsi + rbp*8 - 8]
	adc [rdi + rbp*8], rax
	dec rbp
	jnz .addBackLoop
	adc qword [rdi], 0
	jnc .addBack
	jmp .stored
%endmacro

DIV_RECIP_LONG Fullint64DivWIN_recipf, 0, 0
DIV_RECIP_LONG Fullint64DivWIN_recipadxf, 1, 0    ; BMI2 + ADX
DIV_RECIP_LONG Fullint64DivQWIN_recipf, 0, 1
DIV_RECIP_LONG Fullint64DivQWIN_recipadxf, 1, 1

; =============================================================================
;  The kernels above as the entries run them: B and U normalized once (B copied shifted onto the
;  stack, U shifted as it is copied, two words a pass with SSE2 - see %%bCopy; B with its top
;  bit set: B itself), so a step works on whole
;  words: the top two words of the window stay in registers (r15, rbp), the 3-by-2 estimate gives
;  them as its remainder (r1 : r0), and the pass W -= q^*B covers B's words below its top two only
;  (B[2 ..] against W[3 ..]), its carry taken from (r2 : r1 : r0). No shifts in a step, two words
;  of the pass fewer, and the next estimate waits for the pass's carry only, not for words
;  reloaded from memory. A divisor of more than DIVN_STACK words to shift goes to the kernels
;  above (W in memory, shifted on the fly). The same arithmetic as arm64/Div.s (DIVN_STEP).
;
;  The pass of the mul kernels (_recip), four words a block: four products (q^ in r15), the row
;  by an adc chain (its top word, the carry, in r13), W by a sbb chain on the borrow (rbp): two
;  chains apart, short - the steps follow each other, so the pass's latency, not only its
;  throughput, counts. Zen 3: 2.45 cycles a word.
;
;  The pass of the mulx kernels (_recipadx, BMI2 + ADX) is an addition: B's copy on the stack is
;  complemented as it is made (always a copy, a normalized B too; the first window's compare
;  and subtraction read the complement), W += q^ * ~B + q^ by mulx / adcx / adox,
;  eight words a block entered in the middle (no leftover loop), B and W by pointers of their
;  own. Zen 3: 1.55-1.6 cycles a word. What held the subtracting pass at 2.45 there: mulx with
;  an indexed memory operand ([base + index*8 + d]) runs one in two cycles (1.3 with [base + d]
;  or a register), so does an indexed adox; and the borrow saved in a register and restored
;  costs operations the two flags of adcx / adox do not need. 16-word blocks: no gain.
;
;  Frame (below the eight pushes): [rsp + DN_*] the locals, B's copy from rsp + DN_FRAME.
;  Registers in a step: rsi B, rdi W (its top word), r15 / rbp W[0] / W[1] (n2 n1, then r1 r0);
;  the rest scratch (the mul pass takes all of them: r1, r0 wait in memory; the mulx pass leaves
;  r15, rbp alone).
; =============================================================================

DIVN_STACK equ 256
%define DN_Q      rsp + 00h            ; the next quotient word's address
%define DN_STEPS  rsp + 08h            ; steps left (this one included)
%define DN_N      rsp + 10h            ; lenB
%define DN_D1     rsp + 18h
%define DN_D0     rsp + 20h
%define DN_V      rsp + 28h
%define DN_SH     rsp + 30h
%define DN_R      rsp + 38h
%define DN_FREE   rsp + 40h            ; the bytes to free at the end
%define DN_R2     rsp + 48h            ; r2 before the pass: 0, or 1 (q^ = beta - 1)
%define DN_KEPT   rsp + 50h            ; the words of B a step uses (DivQ: min(n, steps + 1))
%define DN_RR1    rsp + 58h            ; r1, r0 during the pass
%define DN_RR0    rsp + 60h
DN_FRAME equ 70h

; one word of the pass (the leftovers, from the low end): B[rcx + 1] against W[rcx + 2]; the
; row's carry in r13, the borrow in rbp (0 / -1): two chains apart, the next word waits for neither
%macro DN_PASS1 1
%if %1
	mulx r10, rax, [rsi + rcx*8 + 8]
%else
	mov rax, [rsi + rcx*8 + 8]
	mul r15
	mov r10, rdx
%endif
	add rax, r13
	adc r10, 0
	mov r13, r10
	mov r11, [rdi + rcx*8 + 16]
	add rbp, rbp                        ; CF = the borrow
	sbb r11, rax
	sbb rbp, rbp
	mov [rdi + rcx*8 + 16], r11
%endmacro

; four words of the pass: B[rcx - 2 .. rcx + 1] against W[rcx - 1 .. rcx + 2]; the row (four
; products, the carry, an adc chain - its top word the next carry), then W by a sbb chain on the
; borrow: the carry's chain five operations a block, the borrow's six
%macro DN_PASS4 1
%if %1
	mulx r10, rax, [rsi + rcx*8 + 8]    ; h0 l0 (the lowest word)
	mulx r11, rbx, [rsi + rcx*8]        ; h1 l1
	mulx r12, r8, [rsi + rcx*8 - 8]     ; h2 l2
	add rax, r13
	mulx r13, r9, [rsi + rcx*8 - 16]    ; h3 l3 (mulx leaves the flags)
%else
	mov rax, [rsi + rcx*8 + 8]
	mul r15
	mov r10, rdx                        ; h0, l0 in r9 for now
	mov r9, rax
	mov rax, [rsi + rcx*8]
	mul r15
	mov rbx, rax                        ; l1
	mov r11, rdx                        ; h1
	mov rax, [rsi + rcx*8 - 8]
	mul r15
	mov r8, rax                         ; l2
	mov r12, rdx                        ; h2
	mov rax, [rsi + rcx*8 - 16]
	mul r15                             ; h3 l3 in rdx rax
	add r9, r13
	mov r13, rdx
	xchg rax, r9                        ; l0 in rax, l3 in r9
%endif
	adc rbx, r10
	adc r8, r11
	adc r9, r12
	adc r13, 0
	mov r10, [rdi + rcx*8 + 16]
	mov r11, [rdi + rcx*8 + 8]
	mov r12, [rdi + rcx*8]
	mov r14, [rdi + rcx*8 - 8]
	add rbp, rbp                        ; CF = the borrow
	sbb r10, rax
	sbb r11, rbx
	sbb r12, r8
	sbb r14, r9
	sbb rbp, rbp
	mov [rdi + rcx*8 + 16], r10
	mov [rdi + rcx*8 + 8], r11
	mov [rdi + rcx*8], r12
	mov [rdi + rcx*8 - 8], r14
%endmacro

; one word of the mulx / adcx / adox pass (B's copy complemented: W += q^*~B, the carry in q^):
; %1 the product's high word (the next word's carry), %2 the carry in, %3 the word's offset from
; the pointers (r14 ~B, rbx W). Two chains, CF (the row) and OF (W), neither waits for the other;
; no index register in an operand (Zen 3: mulx with an indexed operand runs one in two cycles,
; adox with one is slower as well)
%macro DN_AXW 3
	mov %1, [r14 + %3]
	mulx %1, rax, %1
	adcx rax, %2
	adox rax, [rbx + %3]
	mov [rbx + %3], rax
%endmacro

; one step on the window at rdi (W[0], W[1] in r15, rbp); the quotient word to [DN_Q], which
; moves on; after it r15, rbp hold W[1], W[2] (the next window's top two). %1 appr (DivQ: the
; pass on the top min(n, steps left + 1) words of B; (n2 n1) above (d1 d0) or r2 = 1 after the
; pass jump to %3), %2 mulx
%macro DIVN_STEP 3
	mov rbx, [rdi + 16]                 ; n0
	mov qword [DN_R2], 0
%if %1
	cmp r15, [DN_D1]
	jb %%est
	ja %3                               ; (n2, n1) > (d1, d0): the left-out error only
	cmp rbp, [DN_D0]
	je %%qmax
	ja %3
%else
	cmp r15, [DN_D1]
	jne %%est
	cmp rbp, [DN_D0]
	je %%qmax
%endif
%%est:                                  ; 3-by-2: (n2 n1 n0) / (d1 d0)
	mov rax, [DN_V]
	mul r15                             ; v * n2
	add rax, rbp
	adc rdx, r15                        ; (q : q0) = v*n2 + (n2 : n1)
	mov r8, rax                         ; q0
	mov rcx, rdx                        ; q
	imul rdx, [DN_D1]
	mov r15, rbp
	sub r15, rdx                        ; r1 = n1 - d1*q
	mov rbp, rbx
	sub rbp, [DN_D0]
	sbb r15, [DN_D1]                    ; (r1 : r0) = (r1 : n0) - (d1 : d0)
	mov rax, [DN_D0]
	mul rcx                             ; d0*q
	sub rbp, rax
	sbb r15, rdx                        ; (r1 : r0) -= d0*q
	cmp r15, r8
	adc rcx, 0                          ; q^ = q + 1 (r1 < q0) or q: two operations after r1
	cmp r15, r8
	sbb rax, rax
	not rax                             ; mask = r1 >= q0
	mov rdx, rax
	and rax, [DN_D0]
	and rdx, [DN_D1]
	add rbp, rax
	adc r15, rdx                        ; (r1 : r0) += mask & (d1 : d0)
	cmp r15, [DN_D1]
	jae %%fix                           ; rare: (r1 : r0) >= (d1 : d0)
%%pass:
	mov rax, [DN_Q]
	mov [rax], rcx
	test rcx, rcx
	jz %%stored                         ; q^ = 0: the window below stays
%if %2
	; the pass on B's complemented copy, W[3 .. kept] += q^ * ~B[2 .. kept-1] + q^: with
	; ~B = beta^m - 1 - B that is W - q^*B + q^*beta^m, so the carry out c (<= q^) leaves
	; q^ - c owed to (r2 r1 r0). An addition: two carry chains on CF / OF (adcx / adox), eight
	; words a block, entered at the word that leaves whole blocks ((-m) mod 8); the block's end
	; folds OF into the carry word (dec keeps CF only). (r1 : r0) stay in r15, rbp
	mov rdx, rcx
	mov r13, rcx                        ; the carry in: q^ (an even entry word takes it from r13,
	mov r10, rcx                        ;   an odd one from r10)
	mov rcx, [DN_KEPT]
	sub rcx, 2                          ; m words: B[2 .. kept-1] against W[3 .. kept]
	jz %%axDone                         ; (CF = 0)
	lea r14, [rsi + rcx*8]              ; the lowest word at [r14 + 8], [rbx + 8]
	lea rbx, [rdi + rcx*8 + 8]
	mov eax, ecx
	neg eax
	and eax, 7                          ; the entry word j: its offset is 8 - 8j
	lea r14, [r14 + rax*8]
	lea rbx, [rbx + rax*8]
	add rcx, 7
	shr rcx, 3                          ; blocks (the first one from word j)
	lea r9, [%%axTab]
	movsxd rax, dword [r9 + rax*4]
	add rax, r9
	xor r8d, r8d                        ; 0 for the fold; CF = OF = 0
	jmp rax
	align 16
%%ax0:
	DN_AXW r10, r13, 8
%%ax1:
	DN_AXW r13, r10, 0
%%ax2:
	DN_AXW r10, r13, -8
%%ax3:
	DN_AXW r13, r10, -16
%%ax4:
	DN_AXW r10, r13, -24
%%ax5:
	DN_AXW r13, r10, -32
%%ax6:
	DN_AXW r10, r13, -40
%%ax7:
	DN_AXW r13, r10, -48
	lea r14, [r14 - 64]
	lea rbx, [rbx - 64]
	adox r13, r8                        ; OF into the carry word (it cannot overflow)
	dec rcx
	jnz %%ax0
%%axDone:
	adc r13, 0                          ; c
	sub rdx, r13                        ; owed: q^ - c
	mov rax, [DN_R2]
	sub rbp, rdx                        ; (r2 r1 r0) -= it
	sbb r15, 0
	sbb rax, 0
	js %%addBack
%else
	mov [DN_RR1], r15                   ; (r1 : r0) wait in memory: the pass takes every register
	mov [DN_RR0], rbp
	mov r15, rcx
	xor r13d, r13d                      ; the carry (the row's word above)
	xor ebp, ebp                        ; the borrow
	mov rcx, [DN_KEPT]
	sub rcx, 2                          ; the pass: B[2 .. kept-1] against W[3 .. kept]
	jz %%passDone
	test ecx, 3
	jz %%blocks
%%one:                                  ; the leftovers (kept - 2 mod 4) first, from the low end
	DN_PASS1 %2
	dec rcx
	test ecx, 3
	jnz %%one
	test rcx, rcx
	jz %%passDone
%%blocks:
	DN_PASS4 %2
	sub rcx, 4
	jnz %%blocks
%%passDone:
	sub r13, rbp                        ; owed to (r2 r1 r0): the carry + the borrow
	mov rax, [DN_R2]
	mov r15, [DN_RR1]
	mov rbp, [DN_RR0]
	sub rbp, r13                        ; (r2 r1 r0) -= it
	sbb r15, 0
	sbb rax, 0
	js %%addBack
%endif
%if %1
	jnz %3                              ; the window reached beta^n (the left-out error)
%endif
%%stored:
	add qword [DN_Q], 8
	jmp %%end
%%qmax:                                 ; q^ = beta - 1: (r2 r1 r0) = (n2 n1 n0) - (beta - 1)(d1 d0)
	mov rcx, -1                         ;   = (d1 d0) + n0
	mov rbp, [DN_D0]
	add rbp, rbx
	mov r15, [DN_D1]
	adc r15, 0
	setc al
	movzx eax, al
	mov [DN_R2], rax
	jmp %%pass
%%fix:
	ja %%inc
	cmp rbp, [DN_D0]
	jb %%pass
%%inc:
	inc rcx                             ; q^ + 1, (r1 : r0) - (d1 : d0)
	sub rbp, [DN_D0]
	sbb r15, [DN_D1]
	jmp %%pass
%%addBack:                              ; W < 0: q^ - 1, W += B (until the carry comes out of the top)
	mov rdx, [DN_Q]
	dec qword [rdx]
	mov rcx, [DN_KEPT]
	sub rcx, 2
	clc
	jz %%addTop
%%addLoop:
	mov rdx, [rsi + rcx*8 + 8]
%if %2
	not rdx                             ; (B's copy is complemented)
%endif
	adc [rdi + rcx*8 + 16], rdx
	dec rcx
	jnz %%addLoop
%%addTop:
	adc rbp, [DN_D0]
	adc r15, [DN_D1]
	adc rax, 0
	js %%addBack
	jmp %%stored
%if %2
%%axTab:                                ; the pass's entry words (offsets from here)
	dd %%ax0 - %%axTab, %%ax1 - %%axTab, %%ax2 - %%axTab, %%ax3 - %%axTab
	dd %%ax4 - %%axTab, %%ax5 - %%axTab, %%ax6 - %%axTab, %%ax7 - %%axTab
%endif
%%end:
%endmacro

; the long division (Div: %2 = 0, DivQ: 1) on normalized B and U; %1 the name, %3 mulx,
; %4 the kernel above for a divisor of more than DIVN_STACK words to shift (mulx: to copy - the
; pass works on B's complement, a normalized B longer than that goes to %5, the mul kernel)
%macro DIVN_LONG 4-5
ENTRY %1
%ifdef FULLINT_WIN64
	mov rax, [rdx]                      ; B[0]
	mov r10d, [rsp + 30h]               ; lenB
%else
	mov rax, [rsi]
	mov r10d, r9d
%endif
%if %3
	cmp r10d, DIVN_STACK                ; always a copy: B's complement
	jbe %%go
	test rax, rax
	js KREF(%5)                         ; normalized, too long to copy: the mul kernel, on B itself
	jmp KREF(%4)
%else
	test rax, rax
	js %%go                             ; normalized: B itself
	cmp r10d, DIVN_STACK
	ja KREF(%4)
%endif
%%go:
	SAVE56                              ; System V: lenA, lenB in r10 / r11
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
	movsxd r10, dword [rsp + 68h]       ; lenA (28h + 8 pushes)
	movsxd r11, dword [rsp + 70h]       ; n = lenB
	mov rdi, [rsp + 78h]                ; work
%else
	movsxd r10, r10d
	movsxd r11, r11d
	mov rdi, [rsp + 48h]                ; work (argument 7: 8 + 8 pushes)
%endif
	mov rsi, rdx                        ; B
	mov rax, [rsi]
	bsr rbx, rax
	xor ebx, 63                         ; sh
%if %3
	lea r12, [r11*8 + 15]               ; B's copy: n words (rounded up to 16 bytes)
	and r12, -16
%else
	xor r12d, r12d                      ; B's copy: n words (rounded up to 16 bytes) when sh != 0
	test ebx, ebx
	jz %%noCopy
	lea r12, [r11*8 + 15]
	and r12, -16
%%noCopy:
%endif
	lea r13, [r12 + DN_FRAME]
	sub rsp, r13
	mov [DN_FREE], r13
	mov [DN_Q], r8
	mov [DN_R], r9
	mov [DN_N], r11
	mov [DN_KEPT], r11
	mov [DN_SH], rbx
	mov r8, rcx                         ; A
	; the shifted copies two words a pass in the 64-bit lanes of SSE2 (psllq / psrlq by a count
	; in a register: 64 gives 0, so sh = 0 is no case of its own); the last two words in one
	; pass of their own, over the pair before when the count is odd. (shld by cl, a word a
	; pass: several operations each, 2.5 cycles a word on Zen 3 - 2N / N of 8 words spent a
	; fifth of its time in these copies)
	movd xmm4, ebx                      ; sh
	mov eax, 64
	sub eax, ebx
	movd xmm5, eax                      ; 64 - sh
%if %3
	pcmpeqd xmm3, xmm3                  ; the copy of B complemented as it is made
%else
	test ebx, ebx
	jz %%bDone
%endif
	lea r12, [rsp + DN_FRAME]           ; B << sh onto the stack: B'[i] = B[i] << sh | B[i+1] >> (64 - sh)
	xor edx, edx
	lea rax, [r11 - 2]
	jmp %%bTest
%%bCopy:
	movdqu xmm0, [rsi + rdx*8]
	movdqu xmm1, [rsi + rdx*8 + 8]
	psllq xmm0, xmm4
	psrlq xmm1, xmm5
	por xmm0, xmm1
%if %3
	pxor xmm0, xmm3
%endif
	movdqu [r12 + rdx*8], xmm0
	add rdx, 2
%%bTest:
	cmp rdx, rax
	jb %%bCopy
	movdqu xmm0, [rsi + rax*8]          ; B[n-2], B[n-1]
	movq xmm1, [rsi + rax*8 + 8]        ; B[n-1], 0
	psllq xmm0, xmm4
	psrlq xmm1, xmm5
	por xmm0, xmm1
%if %3
	pxor xmm0, xmm3
%endif
	movdqu [r12 + rax*8], xmm0
	mov rsi, r12
%%bDone:
	movq xmm1, [r8]                     ; U = [0, A (, 0)] << sh: U[i] = A[i-1] << sh | A[i] >> (64 - sh)
	psrlq xmm1, xmm5
	movq [rdi], xmm1
	mov edx, 1
	lea rax, [r10 - 1]
	jmp %%uTest
%%uCopy:
	movdqu xmm0, [r8 + rdx*8 - 8]
	movdqu xmm1, [r8 + rdx*8]
	psllq xmm0, xmm4
	psrlq xmm1, xmm5
	por xmm0, xmm1
	movdqu [rdi + rdx*8], xmm0
	add rdx, 2
%%uTest:
	cmp rdx, rax
	jb %%uCopy
	movdqu xmm0, [r8 + rax*8 - 8]       ; A[lenA-2], A[lenA-1]
	movq xmm1, [r8 + rax*8]             ; A[lenA-1], 0
	psllq xmm0, xmm4
	psrlq xmm1, xmm5
	por xmm0, xmm1
	movdqu [rdi + rax*8], xmm0          ; U[lenA-1], U[lenA]
%if %2
	mov qword [rdi + r10*8 + 8], 0
%endif
	sub r10, r11
	inc r10                             ; steps = lenA - lenB + 1
%if %2
	inc r10                             ; one more: the guard word
%endif
	mov [DN_STEPS], r10

	; v: 2-by-1 reciprocal of d1, then adjusted for d0 (as the kernels above)
	mov r12, [rsi]
	mov r13, [rsi + 8]
%if %3
	not r12
	not r13
%endif
	mov [DN_D1], r12
	mov [DN_D0], r13
	mov rdx, r12
	not rdx
	mov rax, -1
	div r12
	mov r14, rax
	mov rax, r12
	imul rax, r14
	add rax, r13
	jnc %%inv1
	dec r14
	cmp rax, r12
	jb %%inv0
	dec r14
	sub rax, r12
%%inv0:
	sub rax, r12
%%inv1:
	mov rbx, rax
	mov rax, r13
	mul r14
	add rbx, rdx
	jnc %%invDone
	dec r14
	cmp rbx, r12
	jb %%invDone
	ja %%inv2
	cmp rax, r13
	jb %%invDone
%%inv2:
	dec r14
%%invDone:
	mov [DN_V], r14

	; U[0] = 0 (always when sh = 0): the first window [0, U[1 .. n]] is below 2B, its quotient
	; word 0 or 1 - by a comparison and a subtraction, not a step
	cmp qword [rdi], 0
	jne %%top
	xor ecx, ecx
%%cmp:
	mov rax, [rdi + rcx*8 + 8]
%if %3
	mov rdx, [rsi + rcx*8]
	not rdx
	cmp rax, rdx
%else
	cmp rax, [rsi + rcx*8]
%endif
	jne %%cmpDone
	inc rcx
	cmp rcx, r11
	jb %%cmp                            ; all equal: CF = 0 (>=)
%%cmpDone:
	mov eax, 0
	jb %%first                          ; U[1 .. n] < B: 0
	mov rcx, r11                        ; U[1 .. n] -= B from the low end
%if %3
	stc                                 ; (the complement: U += ~B + 1)
%else
	clc
%endif
%%sub1:
	mov rax, [rsi + rcx*8 - 8]
%if %3
	adc [rdi + rcx*8], rax
%else
	sbb [rdi + rcx*8], rax
%endif
	dec rcx
	jnz %%sub1
	mov eax, 1
%%first:
	mov rdx, [DN_Q]
	mov [rdx], rax
	add qword [DN_Q], 8
	add rdi, 8                          ; the next window: one word down
	dec qword [DN_STEPS]
%%top:
	mov r15, [rdi]                      ; the window's top two words
	mov rbp, [rdi + 8]
	cmp qword [DN_STEPS], 0
	je %%done                           ; (Div with lenA = lenB: that word was the quotient)
%%step:
%if %2
	mov rax, [DN_STEPS]                 ; the words of B kept: min(n, steps left + 1)
	inc rax
	cmp rax, [DN_N]
	cmova rax, [DN_N]
	mov [DN_KEPT], rax
%endif
	DIVN_STEP %2, %3, %%sat
	add rdi, 8                          ; the next window: one word down
	dec qword [DN_STEPS]
	jnz %%step
%%done:
%if %2
	xor eax, eax                        ; 0: Q' within 1
%%ret:
%else
	; the remainder: the last window's low n words (r15, rbp, then [rdi + 16 ..]) shifted back
	; by sh -> R[2 ..]; R[0] = R[1] = 0
	mov [rdi], r15
	mov [rdi + 8], rbp
	mov rdx, [DN_R]
	mov r11, [DN_N]
	xor eax, eax
	mov [rdx], rax
	mov [rdx + 8], rax
	pxor xmm1, xmm1                     ; the word above
	xor r9d, r9d
%%rem:                                  ; a word a pass (each loaded as it was stored)
	movq xmm0, [rdi + r9*8]
	psllq xmm1, xmm5
	movdqa xmm2, xmm0
	psrlq xmm2, xmm4
	por xmm2, xmm1
	movq [rdx + r9*8 + 16], xmm2
	movdqa xmm1, xmm0
	inc r9
	cmp r9, r11
	jb %%rem
%endif
	add rsp, [DN_FREE]
	pop r15
	pop r14
	pop r13
	pop r12
	pop rdi
	pop rsi
	pop rbp
	pop rbx
	ret
%if %2
%%sat:                                  ; saturated: the rest of Q' (this word on) beta - 1
	mov rdx, [DN_Q]
	mov rcx, [DN_STEPS]
%%satLoop:
	mov qword [rdx], -1
	add rdx, 8
	dec rcx
	jnz %%satLoop
	mov eax, 1
	jmp %%ret
%endif
%endmacro

DIVN_LONG Fullint64DivWIN_recip, 0, 0, Fullint64DivWIN_recipf
DIVN_LONG Fullint64DivWIN_recipadx, 0, 1, Fullint64DivWIN_recipadxf, Fullint64DivWIN_recip     ; BMI2 + ADX
DIVN_LONG Fullint64DivQWIN_recip, 1, 0, Fullint64DivQWIN_recipf

; The file's part of the kernels' block keeps the size it had before the entries' SSE2 copies
; (Windows 1C80h, ELF 1E00h; they made the four kernels above 448 bytes longer), so the kernels
; linked after this file stay where they were; the fourth kernel goes after the block (abi.inc,
; CODE_SECTION_TAIL). A change that outgrows the size fails here: move more to the tail, or
; accept that the kernels after this file move, and measure them.
%ifdef FULLINT_WIN64
	times 1C80h - ($ - $$) db 0CCh
%elifdef FULLINT_MACHO
	align 64, int3
%else
	times 1E00h - ($ - $$) db 0CCh
%endif

CODE_SECTION_TAIL
DIVN_LONG Fullint64DivQWIN_recipadx, 1, 1, Fullint64DivQWIN_recipadxf, Fullint64DivQWIN_recip

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
