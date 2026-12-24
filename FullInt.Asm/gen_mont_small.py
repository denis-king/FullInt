"""Writes Sources/x64/MontMulSmall.asm: the Montgomery product for 3 .. 8 words as straight code
(BMI2 + ADX), the running sum in registers. Run: python gen_mont_small.py (from FullInt.Asm).

Fullint64MontMulWIN_adx (MontMul.asm) jumps here for those lengths; the arguments are MontMul's
(R, X, Y, M, int n, uint64 inv), n not read again.

Operand scanning (CIOS) as MontMul, for i = 0 .. n-1:
  t += X·y_i            mulx hi, lo, x_j; adox t_j, lo; adcx t_(j+1), hi   (two carry chains)
  q = t_0·inv
  t = (t + q·M) / β     the same row on M; t_0 becomes 0 and its register is the next top word:
                        the words move down by renaming the registers, not by moves
t holds n + 2 words (t_n, t_(n+1) small: t < 2M + X·y_i < 2^(64n + 65)). At the end R = t, less M
once when t >= M (t is stored first, then t - M over it unless that borrows).
Registers: rdx y_i / q, rax lo, the t words and hi from the pool below, X in r14, M in r15;
[rsp] R, [rsp + 8] Y, [rsp + 16] inv.
"""
import os

def r32(r):   # the 32-bit name (a write to it clears the upper half)
    return r + 'd' if r[1:].isdigit() else 'e' + r[1:]


POOL = ['rbx', 'rbp', 'rsi', 'rdi', 'r8', 'r9', 'r10', 'r11', 'r12', 'r13', 'rcx']


def body(n):
    out = []
    e = out.append
    e('')
    e('\talign 64')
    e(f'ENTRY Fullint64MontMul{n}WIN_adx')
    e('\tSAVE56                      ; System V: inv (6th) in r11')
    e('\tARGS4')
    for r in ('rbx', 'rbp', 'rsi', 'rdi', 'r12', 'r13', 'r14', 'r15'):
        e(f'\tpush {r}')
    e('%ifdef FULLINT_WIN64')
    e('\tmov rax, [rsp + 112]        ; inv (6th argument: rsp + 48 at entry, 8 pushes)')
    e('%else')
    e('\tmov rax, r11')
    e('%endif')
    e('\tsub rsp, 24')
    e('\tmov [rsp], rcx              ; R')
    e('\tmov [rsp + 8], r8           ; Y')
    e('\tmov [rsp + 16], rax         ; inv')
    e('\tmov r14, rdx                ; X')
    e('\tmov r15, r9                 ; M')
    t = POOL[:n + 2]   # t_0 .. t_(n+1)
    hi = POOL[n + 2]
    for r in t:
        e(f'\txor {r32(r)}, {r32(r)}')
    for i in range(n):
        e(f'\t; ---- y_{i} ----')
        e('\tmov rdx, [rsp + 8]')
        e(f'\tmov rdx, [rdx + {8 * i}]   ; y_i')
        e('\txor eax, eax                ; CF = OF = 0')
        for j in range(n):
            e(f'\tmulx {hi}, rax, [r14 + {8 * j}]')
            e(f'\tadox {t[j]}, rax')
            e(f'\tadcx {t[j + 1]}, {hi}')
        e(f'\tmov {hi}, 0')
        e(f'\tadox {t[n]}, {hi}')
        e(f'\tadcx {t[n + 1]}, {hi}')
        e(f'\tadox {t[n + 1]}, {hi}')
        e(f'\tmov rdx, {t[0]}')
        e('\timul rdx, [rsp + 16]        ; q')
        e('\txor eax, eax')
        for j in range(n):
            e(f'\tmulx {hi}, rax, [r15 + {8 * j}]')
            e(f'\tadox {t[j]}, rax')
            e(f'\tadcx {t[j + 1]}, {hi}')
        e(f'\tmov {hi}, 0')
        e(f'\tadox {t[n]}, {hi}')
        e(f'\tadcx {t[n + 1]}, {hi}')
        e(f'\tadox {t[n + 1]}, {hi}')
        t = t[1:] + t[:1]   # t_0 is 0 now: the new top word
    e('\t; ---- R = t, less M when t >= M ----')
    e('\tmov rax, [rsp]')
    for j in range(n):
        e(f'\tmov [rax + {8 * j}], {t[j]}')
    e(f'\tsub {t[0]}, [r15]')
    for j in range(1, n):
        e(f'\tsbb {t[j]}, [r15 + {8 * j}]')
    e(f'\tsbb {t[n]}, 0')
    e('\tjc .done' + str(n))
    for j in range(n):
        e(f'\tmov [rax + {8 * j}], {t[j]}')
    e(f'.done{n}:')
    e('\tadd rsp, 24')
    for r in ('r15', 'r14', 'r13', 'r12', 'rdi', 'rsi', 'rbp', 'rbx'):
        e(f'\tpop {r}')
    e('\tret')
    return out


def body_mem(n):
    """9 .. 16 words: the same rows with t on the stack (n + 2 words at [rsp + 24]): each step
    mulx; adcx lo, prev_hi; adox lo, t_j; store - the reduction row stores one word down"""
    out = []
    e = out.append
    T = lambda j: f'[rsp + {24 + 8 * j}]'
    e('')
    e('\talign 64')
    e(f'ENTRY Fullint64MontMul{n}WIN_adx')
    e('\tSAVE56                      ; System V: inv (6th) in r11')
    e('\tARGS4')
    for r in ('rbx', 'rbp', 'rsi', 'rdi', 'r12', 'r13', 'r14', 'r15'):
        e(f'\tpush {r}')
    e('%ifdef FULLINT_WIN64')
    e('\tmov rax, [rsp + 112]        ; inv (6th argument)')
    e('%else')
    e('\tmov rax, r11')
    e('%endif')
    words = n + 2 + (n % 2)   # 24 + 8·words: rsp stays 16-aligned
    e(f'\tsub rsp, {24 + 8 * words}')
    e('\tmov [rsp], rcx              ; R')
    e('\tmov [rsp + 8], r8           ; Y')
    e('\tmov rbp, rax                ; inv')
    e('\tmov r14, rdx                ; X')
    e('\tmov r15, r9                 ; M')
    e('\txor eax, eax')
    for j in range(n + 2):
        e(f'\tmov qword {T(j)}, 0')
    e('\tmov rsi, r8                 ; Y')
    e('\txor ebx, ebx                ; zero')
    for i in range(n):
        e(f'\t; ---- y_{i} ----')
        e(f'\tmov rdx, [rsi + {8 * i}]')
        e('\txor eax, eax                ; CF = OF = 0')
        h = ['r10', 'r11']
        for j in range(n):
            cur, prev = h[j % 2], h[(j + 1) % 2]
            e(f'\tmulx {cur}, rax, [r14 + {8 * j}]')
            if j: e(f'\tadcx rax, {prev}')
            e(f'\tadox rax, {T(j)}')
            e(f'\tmov {T(j)}, rax')
        last = h[(n - 1) % 2]
        e(f'\tadcx {last}, rbx            ; + CF (a high word is at most β - 2)')
        e(f'\tadox {last}, {T(n)}')
        e(f'\tmov {T(n)}, {last}')
        e(f'\tmov {last}, {T(n + 1)}')
        e(f'\tadox {last}, rbx')
        e(f'\tmov {T(n + 1)}, {last}')
        e(f'\tmov rdx, {T(0)}')
        e('\timul rdx, rbp               ; q')
        e('\txor eax, eax')
        for j in range(n):
            cur, prev = h[j % 2], h[(j + 1) % 2]
            e(f'\tmulx {cur}, rax, [r15 + {8 * j}]')
            if j: e(f'\tadcx rax, {prev}')
            e(f'\tadox rax, {T(j)}')
            if j: e(f'\tmov {T(j - 1)}, rax')
        e(f'\tadcx {last}, rbx')
        e(f'\tadox {last}, {T(n)}')
        e(f'\tmov {T(n - 1)}, {last}')
        e(f'\tmov {last}, {T(n + 1)}')
        e(f'\tadox {last}, rbx')
        e(f'\tmov {T(n)}, {last}')
        e(f'\tmov qword {T(n + 1)}, 0')
    e('\t; ---- R = t, less M when t >= M ----')
    e('\tmov rdi, [rsp]')
    for j in range(n):
        e(f'\tmov rax, {T(j)}')
        e(f'\tmov [rdi + {8 * j}], rax')
    e(f'\tmov rax, {T(0)}')
    e('\tsub rax, [r15]')
    e(f'\tmov {T(0)}, rax')
    for j in range(1, n):
        e(f'\tmov rax, {T(j)}')
        e(f'\tsbb rax, [r15 + {8 * j}]')
        e(f'\tmov {T(j)}, rax')
    e(f'\tmov rax, {T(n)}')
    e('\tsbb rax, 0')
    e(f'\tjc .done{n}')
    for j in range(n):
        e(f'\tmov rax, {T(j)}')
        e(f'\tmov [rdi + {8 * j}], rax')
    e(f'.done{n}:')
    e(f'\tadd rsp, {24 + 8 * words}')
    for r in ('r15', 'r14', 'r13', 'r12', 'rdi', 'rsi', 'rbp', 'rbx'):
        e(f'\tpop {r}')
    e('\tret')
    return out


def main():
    lines = ['default rel', '%include "abi.inc"', 'CODE_SECTION_TAIL', '',
             '; =============================================================================',
             ';  Written by FullInt.Asm/gen_mont_small.py - edit that, not this file.']
    lines += ['; ' + l if l else ';' for l in __doc__.strip().splitlines()]
    lines.append('; =============================================================================')
    for n in range(3, 9):
        lines += body(n)
    for n in range(9, 17):
        lines += body_mem(n)
    lines += ['', '\talign 64', '']
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'Sources', 'x64', 'MontMulSmall.asm')
    with open(path, 'w', newline='\n', encoding='utf-8') as f:
        f.write('\n'.join(lines))


main()
