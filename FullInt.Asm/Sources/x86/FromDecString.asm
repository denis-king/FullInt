
; =============================================================================
;  x86 (32-bit) port of x64/FromDecString.asm. cdecl.
;
;  void Fullint64FromDecStringWin(value, valueBuf, resultBuf, int lenValue, ref int lenResult)
;    value: ASCII digits; lenResult: in = the result buffer length (words), out = the start
;    (0 when the buffer ran out); valueBuf is not used.
;
;  Same algorithm: 19-digit chunks (the first one lenValue mod 19 digits; when 0 the value starts
;  at 0 and every chunk is full), Horner's rule at the buffer's end: value = value·10^19 + chunk,
;  growing down by a word when the carry out is not zero. The pass runs over the 32-bit halves
;  from the lowest up (a word: its low half at [q], its high half at [q + 4]), each half x times
;  10^19 = (B1:B0) with a 64-bit carry (c1:c0):
;    x·B0 + c0             -> the half out, t = the high 32 bits
;    x·B1 + t + c1         -> the new carry (<= (2^32 - 1)^2 + 2(2^32 - 1) = 2^64 - 1)
;  The products do not wait for the carry, the chain is the adds alone (the old scheme, the
;  chunks divided by 2^64, chained every multiplication to the one before).
;
;  Registers in the pass: edi the pointer (a word's end), esi the half, ebx:ecx the carry
;  (c0, c1), eax / edx the products, ebp scratch.
; =============================================================================

%include "abi86.inc"
CODE_SECTION

; eax = the value of the 4 decimal digits in eax (as loaded: the first char the low byte, the most
; significant digit); edx scratch
%macro DIGITS4 0
	sub eax, 30303030h
	mov edx, eax
	shr edx, 8
	imul eax, eax, 10
	add eax, edx
	and eax, 00FF00FFh            ; pairs
	mov edx, eax
	shr edx, 16
	imul eax, eax, 100
	add eax, edx
	and eax, 0FFFFh               ; four
%endmacro

; the half at [edi + %1]: [edi + %1] = low(x·10^19 + carry), carry = the rest
%macro HALF 1
	mov esi, [edi + %1]
	mov eax, esi
	mov edx, TEN19_LO
	mul edx
	add eax, ebx
	adc edx, 0
	mov [edi + %1], eax
	mov ebp, edx                  ; t
	mov eax, esi
	mov edx, TEN19_HI
	mul edx
	add eax, ebp
	adc edx, 0
	add eax, ecx
	adc edx, 0
	mov ebx, eax
	mov ecx, edx
%endmacro

%define LEFT   esp
%define SPTR   esp+4
%define LIM    esp+8
%define RIDX   esp+12
%define VEND   esp+16
%define FRAME  20

%define TEN19_LO 89E80000h        ; 10^19 = 8AC72304_89E80000h
%define TEN19_HI 8AC72304h

ENTRY Fullint64FromDecStringWin
	push ebp
	push ebx
	push esi
	push edi
	sub esp, FRAME
	; arguments: [esp+FRAME+20] value, +24 valueBuf, +28 resultBuf, +32 lenValue, +36 &lenResult
	mov esi, [esp+FRAME+20]       ; the chars
	mov ebp, [esp+FRAME+32]       ; the digits left
	mov edi, [esp+FRAME+28]
	mov eax, [esp+FRAME+36]
	mov eax, [eax]                ; the buffer's length (ref int)
	lea edx, [edi + eax*8]
	mov [VEND], edx               ; the value's end
	dec eax
	mov [RIDX], eax               ; the first word's index

	mov eax, ebp                  ; the first chunk: len % 19 digits
	xor edx, edx
	mov ecx, 19
	div ecx
	xor ebx, ebx                  ; chunk = 0 (ecx:ebx)
	xor ecx, ecx
	test edx, edx
	jz .first
	sub ebp, edx
	mov edi, edx
.digit:                           ; digit by digit: chunk·10 + digit (< 10^19, fits 64 bits)
	imul ecx, ecx, 10
	mov eax, ebx
	mov edx, 10
	mul edx
	mov ebx, eax
	add ecx, edx
	movzx eax, byte [esi]
	inc esi
	sub eax, 30h
	add ebx, eax
	adc ecx, 0
	dec edi
	jnz .digit
.first:
	mov edi, [VEND]
	mov [edi - 8], ebx
	mov [edi - 4], ecx

.chunk:
	test ebp, ebp
	jz .done
	; a full chunk, 19 digits = 8 + 8 + 3: four at once (SWAR, as x64's eight),
	; chunk = (A * 10^8 + B) * 1000 + C
	mov eax, [esi]
	DIGITS4
	mov ebx, eax
	mov eax, [esi + 4]
	DIGITS4
	imul ebx, ebx, 10000
	add ebx, eax                  ; A: the first eight
	mov eax, [esi + 8]
	DIGITS4
	mov ecx, eax
	mov eax, [esi + 12]
	DIGITS4
	imul ecx, ecx, 10000
	add ecx, eax                  ; B: the next eight
	mov eax, ebx
	mov edx, 100000000
	mul edx
	add eax, ecx
	adc edx, 0                    ; A * 10^8 + B (< 10^16)
	imul ecx, edx, 1000
	mov edx, 1000
	mul edx
	add edx, ecx                  ; * 1000
	mov ebx, eax
	mov ecx, edx
	movzx eax, byte [esi + 16]    ; C: the last three
	sub eax, 30h
	movzx edx, byte [esi + 17]
	sub edx, 30h
	lea eax, [eax + eax * 4]
	lea eax, [edx + eax * 2]
	movzx edx, byte [esi + 18]
	sub edx, 30h
	lea eax, [eax + eax * 4]
	lea eax, [edx + eax * 2]
	add ebx, eax                  ; the carry in: the chunk
	adc ecx, 0
	add esi, 19
	sub ebp, 19
	mov [SPTR], esi
	mov [LEFT], ebp

	mov edi, [esp+FRAME+28]       ; the pass: value = value·10^19 + chunk, from the lowest word up
	mov eax, [RIDX]
	lea eax, [edi + eax*8]
	mov [LIM], eax
	mov edi, [VEND]
	align 16
.word:
	HALF -8
	HALF -4
	sub edi, 8
	cmp edi, [LIM]
	jne .word

	mov esi, [SPTR]
	mov ebp, [LEFT]
	mov eax, ebx                  ; the carry out: a new top word
	or eax, ecx
	jz .chunk
	mov eax, [RIDX]
	test eax, eax
	jz .bufferOut
	dec eax
	mov [RIDX], eax
	mov edi, [esp+FRAME+28]
	mov [edi + eax*8], ebx
	mov [edi + eax*8 + 4], ecx
	jmp .chunk

.bufferOut:
	mov dword [RIDX], 0
.done:
	mov eax, [esp+FRAME+36]
	mov ecx, [RIDX]
	mov [eax], ecx                ;return the start position of the result words (ref int)
	add esp, FRAME
	pop edi
	pop esi
	pop ebx
	pop ebp
	ret

; the file ends on a 64-byte boundary (the section align=64): the code linked after it keeps
; its alignment whatever changes here
	align 64, int3
