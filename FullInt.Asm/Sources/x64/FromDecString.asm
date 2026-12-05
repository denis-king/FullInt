
default rel
%include "abi.inc"
CODE_SECTION

; rax = the value of the 8 decimal digits at [rdi] (the first one the most significant), rdi += 8;
; rdx scratch, r12 = '0' in every byte, r13 = 00FF00FF00FF00FFh
%macro EIGHT_DIGITS 0
	mov rax, [rdi]
	sub rax, r12                  ; byte i: digit i
	mov rdx, rax
	shr rdx, 8
	imul rax, rax, 10
	add rax, rdx
	and rax, r13                  ; the even bytes: pairs (10 * d0 + d1)
	mov rdx, rax
	shr rdx, 16
	imul rax, rax, 100
	add rax, rdx
	mov rdx, 0000FFFF0000FFFFh
	and rax, rdx                  ; the even 16-bit lanes: fours
	mov rdx, rax
	shr rdx, 32
	imul rax, rax, 10000
	add rax, rdx
	mov eax, eax                  ; eight
	add rdi, 8
%endmacro

; rbx = the next full chunk, 19 digits = 8 + 8 + 3: eight at once (SWAR - the bytes to digits,
; then pairs, fours, eights by multiply and shift; the chunks do not wait for each other) against
; the multiply per digit, whose chain cost ~5 cycles a digit; rax, rdx, r12, r13 scratch
%macro CHUNK19 0
	mov r12, 3030303030303030h    ; '0' in every byte
	mov r13, 00FF00FF00FF00FFh
	EIGHT_DIGITS
	mov rbx, 100000000000         ; 10^11
	imul rbx, rax
	EIGHT_DIGITS
	imul rax, rax, 1000
	add rbx, rax
	movzx eax, byte [rdi]         ; the last three
	sub eax, '0'
	movzx edx, byte [rdi + 1]
	sub edx, '0'
	lea eax, [rax + rax * 4]
	lea eax, [rdx + rax * 2]
	movzx edx, byte [rdi + 2]
	sub edx, '0'
	lea eax, [rax + rax * 4]
	lea eax, [rdx + rax * 2]
	add rdi, 3
	add rbx, rax
%endmacro

;------------------------------------------------------------------------------------
; The digits (lenValue >= 1) in base-10^19 chunks (the first one lenValue mod 19 digits; when 0
; the value starts at 0 and every chunk is full), Horner's rule in base 2^64 at resultBuf's end:
; value = value * 10^19 + chunk, the value growing down by a word when the carry out is not
; zero; *lenResult in: the buffer's length, out: the first word's index (0 when the buffer ran
; out). valueBuf is not used.
; The pass runs from the lowest word up, two words a step: the products are independent, the
; chain is the carry alone (add / adc / adc for two words), where the division of the chunks by
; 2^64 (the old scheme) chained every multiplication to the one before (~5 cycles a word).
; Body: rdi the digits, rcx resultBuf, r9 the digits left, r8 lenResult, r10 the first word's
; index, r11 = 10^19, rsi the value's end, rbx the chunk / the carry, r12 the pass's pointer, r13
; the value's first word (both: the SWAR masks while reading), r14 / r15 and rax / rdx the products.
ENTRY Fullint64FromDecStringWin
	SAVE rdi, rsi, rbx, r12, r13, r14, r15
%ifdef FULLINT_WIN64
	mov rdi, rcx
	mov rsi, rdx
	mov rcx, r8
	movsxd rdx, r9d
	mov r8, STACKARG(5, FI_NPUSH)
%else
	xchg rcx, rdx
	movsxd rdx, edx
%endif
Fullint64FromDecString_body:
	mov r9, rdx                   ; the digits left
	mov r11, 10000000000000000000 ; 10^19
	movsxd r10, dword [r8]        ; the buffer's length (ref int: 4 bytes)
	lea rsi, [rcx + r10 * 8]      ; the value's end
	dec r10                       ; the first word's index
	mov rax, r9
	xor edx, edx
	mov ebx, 19
	div rbx
	xor ebx, ebx
	test rdx, rdx
	jz .first
	sub r9, rdx
.digit:                           ; the first chunk digit by digit: the value's one word
	movzx eax, byte [rdi]
	inc rdi
	sub eax, '0'
	lea rbx, [rbx + rbx * 4]
	lea rbx, [rax + rbx * 2]      ; x * 10 + d
	dec rdx
	jnz .digit
.first:
	mov [rsi - 8], rbx

.chunk:
	test r9, r9
	jz .done
	sub r9, 19
	CHUNK19                       ; the carry in: the chunk
	mov r12, rsi
	lea r13, [rcx + r10 * 8]
	mov rax, rsi
	sub rax, r13
	test eax, 8
	jz .pairs
	mov rax, [r12 - 8]            ; an odd word alone
	mul r11
	add rax, rbx
	adc rdx, 0
	mov [r12 - 8], rax
	mov rbx, rdx
	sub r12, 8
.pairs:
	cmp r12, r13
	je .passDone
	align 16
.pair:                            ; two words: r14 the lower one's product, rax the upper one's
	mov rax, [r12 - 8]
	mul r11
	mov r14, rax
	mov r15, rdx
	mov rax, [r12 - 16]
	mul r11
	add r14, rbx
	adc rax, r15
	adc rdx, 0
	mov [r12 - 8], r14
	mov [r12 - 16], rax
	mov rbx, rdx
	sub r12, 16
	cmp r12, r13
	jne .pair
.passDone:
	test rbx, rbx                 ; the carry out: a new top word
	jz .chunk
	test r10, r10
	jz .bufferOut
	dec r10
	mov [rcx + r10 * 8], rbx
	jmp .chunk

.bufferOut:
	xor r10, r10
.done:
	mov [r8], r10d                ; the first word's index (ref int: 4 bytes)
	ARET rdi, rsi, rbx, r12, r13, r14, r15

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
