using System;

namespace FullNumerics
{
    // The in-place division (quotient and remainder written into existing numbers, the work in
    // stack or pooled buffers) and the one-word operations (a number by a ulong).
    internal partial class FullIntEngine
    {
        // quotient = value1 / value2, remainder = value1 % value2 (truncating, as / and %); either
        // may be null, they must not be the same object; either may be value1 or value2 (the
        // results are made in scratch buffers and written last).
        internal void divRemInto(FullInt? quotient, FullInt? remainder, FullInt value1, FullInt value2)
        {
            if (quotient != null && ReferenceEquals(quotient, remainder))
                throw new ArgumentException("The quotient and the remainder must be different numbers.");
            Span<ulong> dividend = FullHelper.DeleteZeros(value1.value), divisor = FullHelper.DeleteZeros(value2.value);
            if (divisor.Length == 1 && divisor[0] == 0) throw new DivideByZeroException();
            bool negQ = value1.IsNegative != value2.IsNegative, negR = value1.IsNegative;

            if (CompareAbsQuick(dividend, divisor) < 0)   // |a| < |b|: q = 0, r = a
            {
                if (remainder != null) WriteWords(remainder, dividend, negR);
                if (quotient != null) WriteWord(quotient, 0, false);
                return;
            }
            if (divisor.Length == 1)
            {
                ulong[]? rented = null;
                Span<ulong> q = quotient == null ? default
                    : dividend.Length <= FullHelper.StackAllocLimitWords ? stackalloc ulong[dividend.Length]
                    : FullHelper.RentZeroed(dividend.Length, out rented);
                ulong r = DivRemWord(dividend, divisor[0], q);
                if (quotient != null) WriteWords(quotient, q, negQ);
                FullHelper.Return(rented);
                if (remainder != null) WriteWord(remainder, r, negR);
                return;
            }

            int qLen = dividend.Length - divisor.Length + 1;
            ulong[]? qRented = null, rRented = null;
            Span<ulong> qBuf = qLen <= FullHelper.StackAllocLimitWords ? stackalloc ulong[qLen] : FullHelper.RentZeroed(qLen, out qRented);
            Span<ulong> rBuf = divisor.Length + 2 <= FullHelper.StackAllocLimitWords
                ? stackalloc ulong[divisor.Length + 2]   // the kernels' work room, as divRem
                : FullHelper.RentZeroed(divisor.Length + 2, out rRented);
            div_internal(dividend, divisor, qBuf, rBuf, SettingsSnapshot.Current, quotientOnly: remainder == null);
            if (quotient != null) WriteWords(quotient, qBuf, negQ);
            if (remainder != null) WriteWords(remainder, rBuf, negR);
            FullHelper.Return(qRented);
            FullHelper.Return(rRented);
        }

        // result = value · w; result may be value (the product is made from the lowest word up,
        // each word read before its place is written)
        internal void multWordInto(FullInt result, FullInt value, ulong w)
        {
            Span<ulong> a = FullHelper.DeleteZeros(value.value);
            if (w == 0 || (a.Length == 1 && a[0] == 0))
            {
                WriteWord(result, 0, false);
                return;
            }
            bool negative = value.IsNegative;
            int n = a.Length;
            ulong[] r = result.WritableBuffer(n + 1, mustBeNew: false);
            int off = r.Length - n;   // a's lowest word and the product's share the last place
            if (n >= MulKernelFrom && !ReferenceEquals(r, value.value))   // the multiplication kernel, one-word operand
            {
                Span<ulong> wb = stackalloc ulong[1];
                wb[0] = w;
                if (off > 1) r.AsSpan(0, off - 1).Clear();
                _core.Mult(a, wb, r.AsSpan(off - 1, n + 1));
                result.SetResult(negative);
                return;
            }
            ulong c = 0;
            for (int j = n - 1; j >= 0; j--)
            {
                ulong hi = FullHelper.BigMul(a[j], w, out ulong lo);
                lo += c;
                hi += lo < c ? 1UL : 0;
                r[off + j] = lo;
                c = hi;
            }
            r[off - 1] = c;
            if (off > 1) r.AsSpan(0, off - 1).Clear();
            result.SetResult(negative);
        }

        // quotient = value / d truncated (the sign of value; quotient may be value or null), the
        // remainder's magnitude returned
        internal ulong divRemWordInto(FullInt? quotient, FullInt value, ulong d)
        {
            if (d == 0) throw new DivideByZeroException();
            Span<ulong> a = FullHelper.DeleteZeros(value.value);
            bool negative = value.IsNegative;
            if (quotient == null) return ModWords(a, d);
            ulong[] q = quotient.WritableBuffer(a.Length, mustBeNew: false);
            int off = q.Length - a.Length;
            if (off > 0) q.AsSpan(0, off).Clear();
            ulong r;
            if (a.Length >= KernelFrom && !ReferenceEquals(q, value.value))
                _core.Div(a, d, q.AsSpan(off), out r);   // the division kernel (not in place)
            else
                r = DivRemWord(a, d, q.AsSpan(off));   // top word first: a word is read before its place is written
            quotient.SetResult(negative);
            return r;
        }

        private const int FoldFrom = 16;       // the folding: its five setup divisions pay off from about here
        private const int KernelFrom = 4;      // the quotient kernel from this many words (not in place)
        private const int MulKernelFrom = 12;  // the product kernel (below, its call costs more than the loop)
        private const int ScratchWords = 256;  // a scratch quotient on the stack up to this length

        // |a| mod d alone. By folding: four words at a time through the precomputed B^k mod d (B =
        // 2^64), the partial remainder kept in two words - five independent products a step, no
        // division in the loop (Möller and Granlund's method); the two words hold the sum while
        // 5·d + 1 <= B: d < 2^61. Otherwise the division kernel with the quotient dropped.
        private ulong ModWords(Span<ulong> a, ulong d)
        {
            int n = a.Length;
            if (n < FoldFrom || d >= (1UL << 61))
            {
                if (n < KernelFrom || n > ScratchWords) return DivRemWord(a, d, default);
                Span<ulong> scratch = stackalloc ulong[n];
                _core.Div(a, d, scratch, out ulong rk);
                return rk;
            }
            Span<ulong> p = stackalloc ulong[6];   // p[k] = B^k mod d
            p[0] = 1;
            FullHelper.Div128(1, 0, d, out p[1]);
            for (int k = 2; k <= 5; k++) FullHelper.Div128(p[k - 1], 0, d, out p[k]);
            ulong p1 = p[1], p2 = p[2], p3 = p[3], p4 = p[4], p5 = p[5];
            ulong r1 = a[0], r0 = a[1];   // the top two words as they are
            int i = 2;
            for (; n - i >= 4; i += 4)   // (r1:r0)·B^4 + a[i..i+4): five products, summed in two words
            {
                ulong h0 = FullHelper.BigMul(r1, p5, out ulong l0);
                ulong h1 = FullHelper.BigMul(r0, p4, out ulong l1);
                ulong h2 = FullHelper.BigMul(a[i], p3, out ulong l2);
                ulong h3 = FullHelper.BigMul(a[i + 1], p2, out ulong l3);
                ulong h4 = FullHelper.BigMul(a[i + 2], p1, out ulong l4);
                ulong s0 = l0 + l1, s1 = h0 + h1 + (s0 < l1 ? 1UL : 0);
                s0 += l2; s1 += h2 + (s0 < l2 ? 1UL : 0);
                s0 += l3; s1 += h3 + (s0 < l3 ? 1UL : 0);
                s0 += l4; s1 += h4 + (s0 < l4 ? 1UL : 0);
                ulong w = a[i + 3];
                s0 += w; s1 += s0 < w ? 1UL : 0;
                r1 = s1;
                r0 = s0;
            }
            for (; i < n; i++)   // the last words one at a time: (r1:r0)·B + a[i]
            {
                ulong h0 = FullHelper.BigMul(r1, p2, out ulong l0);
                ulong h1 = FullHelper.BigMul(r0, p1, out ulong l1);
                ulong s0 = l0 + l1, s1 = h0 + h1 + (s0 < l1 ? 1UL : 0);
                ulong w = a[i];
                s0 += w; s1 += s0 < w ? 1UL : 0;
                r1 = s1;
                r0 = s0;
            }
            FullHelper.Div128(r1 % d, r0, d, out ulong r);
            return r;
        }

        // a / d by words, top first, into q (q.Length == a.Length; q may be a, or empty: the
        // remainder only); the normalized divisor's reciprocal once, one product a word
        private static ulong DivRemWord(Span<ulong> a, ulong d, Span<ulong> q)
        {
            bool keep = q.Length != 0;
            ulong r = 0;
            if (a.Length < 3)   // the reciprocal costs about one Div128
            {
                for (int i = 0; i < a.Length; i++)
                {
                    ulong qi = FullHelper.Div128(r, a[i], d, out r);
                    if (keep) q[i] = qi;
                }
                return r;
            }
            int s = FullHelper.LeadingZeroCount(d);
            ulong dn = d << s, v = FullHelper.Reciprocal2By1(dn);
            for (int i = 0; i < a.Length; i++)
            {
                ulong w = a[i];
                ulong u1 = s == 0 ? r : (r << s) | (w >> (64 - s));
                ulong qi = FullHelper.Div2By1(u1, w << s, dn, v, out ulong rn);
                if (keep) q[i] = qi;
                r = rn >> s;
            }
            return r;
        }

        // words (top first, leading zeros allowed) into a number's buffer
        private static void WriteWords(FullInt target, Span<ulong> words, bool negative)
        {
            words = FullHelper.DeleteZeros(words);
            ulong[] r = target.WritableBuffer(words.Length, mustBeNew: false);
            int off = r.Length - words.Length;
            if (off > 0) r.AsSpan(0, off).Clear();
            words.CopyTo(r.AsSpan(off));   // may be the same place (target is the operand): a copy onto itself
            target.SetResult(negative);
        }

        private static void WriteWord(FullInt target, ulong w, bool negative)
        {
            ulong[] r = target.WritableBuffer(1, mustBeNew: false);
            if (r.Length > 1) r.AsSpan(0, r.Length - 1).Clear();
            r[r.Length - 1] = w;
            target.SetResult(negative);
        }
    }
}
