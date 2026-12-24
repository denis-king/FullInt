using System;

namespace FullNumerics
{
    // The Jacobi symbol and probable primes.
    //
    // JacobiSymbol: a reduced modulo n, then along Euclid's remainder sequence by the gcd's Lehmer
    // passes with sure quotients, the symbol followed by the residues mod 8 (Gcd.Jacobi; from 384
    // words the half gcd first); on words once n fits in one.
    //
    // IsProbablePrime: Baillie-PSW. Trial division by the primes below 1000 (a value below 10^6 is
    // then decided), a strong probable-prime test to base 2 (ModPow), and a strong Lucas test with
    // Selfridge's parameters (the first D of 5, -7, 9, -11, ... with (D/n) = -1; P = 1,
    // Q = (1 - D) / 4; a square has no such D and is rejected first). No composite is known to pass
    // both. Below 2^64 a word path decides exactly instead: Miller-Rabin to the seven bases known to
    // separate every n below 2^64 (Sinclair's set).
    // IsProbablePrime(value, rounds) adds strong tests to bases drawn from a generator seeded by
    // the value: deterministic, the same in C# and C++.
    internal static class Primes
    {
        internal static readonly ushort[] Small = MakeSmall();   // the primes below 1000

        private static ushort[] MakeSmall()
        {
            var list = new System.Collections.Generic.List<ushort>();
            for (int q = 2; q < 1000; q++)
            {
                bool prime = true;
                for (int f = 2; f * f <= q; f++) if (q % f == 0) { prime = false; break; }
                if (prime) list.Add((ushort)q);
            }
            return list.ToArray();
        }

        // ---- Jacobi ----

        internal static int Jacobi(FullInt a, FullInt n)   // n odd, positive
        {
            if (n.IsOne) return 1;
            var x = a % n;
            if (x.IsNegative) x += n;
            if (n.MagnitudeBitLength() <= 64) return JacobiWords((ulong)x, (ulong)n);
            if (n.GetBitLength() > 64L * Gcd.JacobiHalfFrom) return Gcd.JacobiHalf(x, n);   // long: through the half gcd
            return Gcd.Jacobi(x.ToWords(WordOrder.LeastSignificantFirst), n.ToWords(WordOrder.LeastSignificantFirst), 1);
        }

        internal static int JacobiWords(ulong a, ulong n)   // n odd, a < n
        {
            int result = 1;
            while (a != 0)
            {
                int t = FullHelper.TrailingZeroCount(a);
                a >>= t;
                if ((t & 1) != 0 && ((n & 7) == 3 || (n & 7) == 5)) result = -result;
                if ((a & 3) == 3 && (n & 3) == 3) result = -result;
                ulong r = n % a;
                n = a;
                a = r;
            }
            return n == 1 ? result : 0;
        }

        // ---- the tests ----

        // n odd > 1: the strong probable-prime test to base b (1 < b < n - 1)
        private static bool StrongProbable(FullInt n, FullInt b)
        {
            var nm1 = n - 1;
            long s = (long)FullInt.TrailingZeroCount(nm1);
            var d = nm1 >> (int)s;
            var x = FullInt.ModPow(b, d, n);
            if (x.IsOne || x == nm1) return true;
            for (long i = 1; i < s; i++)
            {
                x = x * x % n;
                if (x == nm1) return true;
                if (x.IsOne) return false;
            }
            return false;
        }

        // n odd > 1, not a square: the strong Lucas test with Selfridge's parameters
        private static bool StrongLucas(FullInt n)
        {
            long dAbs = 5;
            bool dNeg = false;
            while (true)
            {
                var D = new FullInt(dNeg ? -dAbs : dAbs);
                int j = Jacobi(D, n);
                if (j == -1) break;
                if (j == 0 && FullInt.Abs(D) != n) return false;   // a factor
                dAbs += 2;
                dNeg = !dNeg;
            }
            long Dv = dNeg ? -dAbs : dAbs;
            long Qv = (1 - Dv) / 4;   // P = 1
            var np1 = n + 1;
            long s = (long)FullInt.TrailingZeroCount(np1);
            var d = np1 >> (int)s;
            int words = FullHelper.DeleteZeros(n.value).Length;
            if (words < ModPower.RedcFrom) return LucasMontgomery(n, words, Dv, Qv, d, s);

            FullInt Mod(FullInt v) { var r = v % n; return r.IsNegative ? r + n : r; }
            FullInt Half(FullInt v) => (v.IsEven ? v : v + n) >> 1;   // v / 2 mod n, v in [0, n)
            var Dm = Mod(new FullInt(Dv));
            var Q = Mod(new FullInt(Qv));

            // U_1 = 1, V_1 = P = 1, Q^1; then the bits of d below its top
            FullInt U = new FullInt(1), V = new FullInt(1), Qk = Q;
            for (long i = d.MagnitudeBitLength() - 2; i >= 0; i--)
            {
                U = U * V % n;                    // U_2k = U_k·V_k
                V = Mod(V * V - (Qk << 1));       // V_2k = V_k² - 2Q^k
                Qk = Qk * Qk % n;
                if (BitOf(d, i))
                {
                    var u2 = Half(Mod(U + V));          // U_2k+1 = (P·U + V) / 2
                    V = Half(Mod(Dm * U + V));          // V_2k+1 = (D·U + P·V) / 2
                    U = u2;
                    Qk = Qk * Q % n;
                }
            }
            if (U.IsZero || V.IsZero) return true;
            for (long r = 1; r < s; r++)
            {
                V = Mod(V * V - (Qk << 1));
                if (V.IsZero) return true;
                Qk = Qk * Qk % n;
            }
            return false;
        }

        // The same ladder in Montgomery form (x·R mod n, R = 2^(64·words)) on little-endian words: the
        // products by the one-pass Montgomery multiplication, the sums, differences and halves
        // modulo n on the words ((x·R) / 2 = (x / 2)·R) - no division in the loop.
        private static bool LucasMontgomery(FullInt n, int k, long Dv, long Qv, FullInt d, long s)
        {
            var m = n.ToWords(WordOrder.LeastSignificantFirst);
            ulong inv = ModPower.NegInverse(m[0]);
            var t = new ulong[k + 2];
            ulong[] ToForm(long v)
            {
                var x = (new FullInt(v) << (64 * k)) % n;
                if (x.IsNegative) x += n;
                var w = x.ToWords(WordOrder.LeastSignificantFirst);
                if (w.Length != k) Array.Resize(ref w, k);
                return w;
            }
            var Dm = ToForm(Dv);
            var Q = ToForm(Qv);
            var U = ToForm(1);
            var V = ToForm(1);
            var Qk = (ulong[])Q.Clone();
            var tmp = new ulong[k];
            var tmp2 = new ulong[k];
            void Mul(ulong[] r, ulong[] x, ulong[] y) { ModPower.MontMul(tmp, x, y, m, inv, t); Array.Copy(tmp, r, k); }
            void Double2Sub(ulong[] v, ulong[] q)   // v = v² - 2q
            {
                ModPower.MontMul(tmp, v, v, m, inv, t);
                SubMod(tmp, q, m);
                SubMod(tmp, q, m);
                Array.Copy(tmp, v, k);
            }
            var dw = d.value;
            for (long i = d.MagnitudeBitLength() - 2; i >= 0; i--)
            {
                Mul(U, U, V);
                Double2Sub(V, Qk);
                Mul(Qk, Qk, Qk);
                if (((dw[dw.Length - 1 - (int)(i >> 6)] >> (int)(i & 63)) & 1) != 0)
                {
                    Array.Copy(U, tmp2, k);
                    AddMod(tmp2, V, m);
                    HalfMod(tmp2, m);                     // U_2k+1 = (U + V) / 2
                    ModPower.MontMul(tmp, Dm, U, m, inv, t);
                    AddMod(tmp, V, m);
                    HalfMod(tmp, m);                      // V_2k+1 = (D·U + V) / 2
                    Array.Copy(tmp, V, k);
                    Array.Copy(tmp2, U, k);
                    Mul(Qk, Qk, Q);
                }
            }
            if (IsZero(U) || IsZero(V)) return true;
            for (long r = 1; r < s; r++)
            {
                Double2Sub(V, Qk);
                if (IsZero(V)) return true;
                Mul(Qk, Qk, Qk);
            }
            return false;
        }

        private static bool IsZero(ulong[] x)
        {
            foreach (var w in x) if (w != 0) return false;
            return true;
        }

        // a = a + b mod m (a, b < m), little-endian
        private static void AddMod(ulong[] a, ulong[] b, ulong[] m)
        {
            int k = m.Length;
            ulong c = 0;
            for (int i = 0; i < k; i++)
            {
                ulong s = a[i] + c;
                c = s < c ? 1UL : 0;
                s += b[i];
                c += s < b[i] ? 1UL : 0;
                a[i] = s;
            }
            if (c != 0 || !Less(a, m)) Sub(a, m);
        }

        // a = a - b mod m (a, b < m)
        private static void SubMod(ulong[] a, ulong[] b, ulong[] m)
        {
            if (Sub(a, b) != 0)
            {
                ulong c = 0;   // add m back (the carry out cancels the borrow)
                for (int i = 0; i < m.Length; i++)
                {
                    ulong s = a[i] + c;
                    c = s < c ? 1UL : 0;
                    s += m[i];
                    c += s < m[i] ? 1UL : 0;
                    a[i] = s;
                }
            }
        }

        // a = a / 2 mod m (m odd): a + m first when a is odd, the carry into the top bit
        private static void HalfMod(ulong[] a, ulong[] m)
        {
            int k = m.Length;
            ulong top = 0;
            if ((a[0] & 1) != 0)
            {
                ulong c = 0;
                for (int i = 0; i < k; i++)
                {
                    ulong s = a[i] + c;
                    c = s < c ? 1UL : 0;
                    s += m[i];
                    c += s < m[i] ? 1UL : 0;
                    a[i] = s;
                }
                top = c;
            }
            for (int i = 0; i < k - 1; i++) a[i] = (a[i] >> 1) | (a[i + 1] << 63);
            a[k - 1] = (a[k - 1] >> 1) | (top << 63);
        }

        private static bool Less(ulong[] a, ulong[] m)
        {
            for (int i = m.Length - 1; i >= 0; i--) if (a[i] != m[i]) return a[i] < m[i];
            return false;
        }

        private static ulong Sub(ulong[] a, ulong[] b)   // a -= b, the borrow out
        {
            ulong borrow = 0;
            for (int i = 0; i < a.Length; i++)
            {
                ulong x = a[i], y = b[i], r = x - y - borrow;
                borrow = (x < y || (x == y && borrow != 0)) ? 1UL : 0;
                a[i] = r;
            }
            return borrow;
        }

        private static bool BitOf(FullInt v, long i)
        {
            var w = v.value;
            int k = (int)(i >> 6);
            return k < w.Length && ((w[w.Length - 1 - k] >> (int)(i & 63)) & 1) != 0;
        }

        // 1: prime, 0: composite, -1: undecided (no factor below 1000 and value >= 10^6)
        private static int TrialDivision(FullInt value)
        {
            if (value.MagnitudeBitLength() <= 20)
            {
                ulong v = (ulong)value;
                if (v < 2) return 0;
                foreach (var p in Small)
                {
                    if ((ulong)p * p > v) return 1;
                    if (v % p == 0) return v == p ? 1 : 0;
                }
                return v < 1_000_000 ? 1 : -1;   // 997² < 10^6 <= 1009²
            }
            if (value.IsEven) return 0;
            foreach (var group in Groups)
            {
                ulong prod = 1;
                foreach (var q in group) prod *= q;
                ulong m = FullInt.DivRem(null, value, prod);
                foreach (var q in group) if (m % q == 0) return 0;
            }
            return -1;
        }

        private static readonly ulong[] OddSmall = Array.ConvertAll(Array.FindAll(Small, q => q != 2), q => (ulong)q);

        // the odd primes below 1000 in products below 2^61 (one pass over the value a group)
        internal static readonly ulong[][] Groups = MakeGroups();

        private static ulong[][] MakeGroups()
        {
            var groups = new System.Collections.Generic.List<ulong[]>();
            var cur = new System.Collections.Generic.List<ulong>();
            ulong prod = 1;
            foreach (ulong q in Small)
            {
                if (q == 2) continue;
                if (prod > ((1UL << 61) - 1) / q) { groups.Add(cur.ToArray()); cur.Clear(); prod = 1; }
                cur.Add(q); prod *= q;
            }
            if (cur.Count > 0) groups.Add(cur.ToArray());
            return groups.ToArray();
        }

        // ---- one word: Miller-Rabin to the seven bases that decide every n below 2^64 ----

        private static readonly ulong[] WordBases = { 2, 325, 9375, 28178, 450775, 9780504, 1795265022 };

        private static ulong MulMod(ulong a, ulong b, ulong n)
        {
            ulong hi = FullHelper.BigMul(a, b, out ulong lo);
            FullHelper.Div128(hi, lo, n, out ulong r);
            return r;
        }

        private static bool IsPrimeWord(ulong n)
        {
            if (n < 2) return false;
            foreach (ulong p in Small)
            {
                if (p * p > n) return true;
                if (n % p == 0) return n == p;
            }
            ulong d = n - 1;
            int s = FullHelper.TrailingZeroCount(d);
            d >>= s;
            foreach (ulong a0 in WordBases)
            {
                ulong a = a0 % n;
                if (a == 0) continue;
                ulong x = 1, b = a;
                for (ulong e = d; e != 0; e >>= 1)
                {
                    if ((e & 1) != 0) x = MulMod(x, b, n);
                    b = MulMod(b, b, n);
                }
                if (x == 1 || x == n - 1) continue;
                bool witness = true;
                for (int i = 1; i < s && witness; i++)
                {
                    x = MulMod(x, x, n);
                    if (x == n - 1) witness = false;
                }
                if (witness) return false;
            }
            return true;
        }

        internal static bool IsProbablePrime(FullInt value, int rounds)
        {
            if (value.IsNegative) return false;
            if (value.MagnitudeBitLength() <= 64) return IsPrimeWord((ulong)value);   // exact: rounds add nothing
            int t = TrialDivision(value);
            if (t >= 0) return t == 1;
            if (!StrongProbable(value, new FullInt(2))) return false;
            if (SquareRoot.IsSquare(value)) return false;
            if (!StrongLucas(value)) return false;
            if (rounds > 0)
            {
                // bases in [3, n - 2] from a xorshift generator seeded by the value
                var w = value.value;
                ulong state = w[w.Length - 1] ^ ((ulong)w.Length << 32) ^ 0x9E3779B97F4A7C15UL;
                if (state == 0) state = 0x9E3779B97F4A7C15UL;   // xorshift stays at zero forever
                var range = value - 4;   // n - 4 values: 3 .. n - 2... (n >= 10^6)
                for (int i = 0; i < rounds; i++)
                {
                    // a random number of n's bits plus 64, reduced: next word after word
                    var words = new ulong[w.Length + 1];
                    for (int k = 0; k < words.Length; k++)
                    {
                        state ^= state << 13; state ^= state >> 7; state ^= state << 17;
                        words[k] = state;
                    }
                    var b = new FullInt(false, words) % range + 3;
                    if (!StrongProbable(value, b)) return false;
                }
            }
            return true;
        }

        // the Kronecker symbol: (a/n) for n = ±2^e·m, m odd: (a/-1)·(a/2)^e·(a/m)
        internal static int Kronecker(FullInt a, FullInt n)
        {
            if (n.IsZero) return FullInt.Abs(a).IsOne ? 1 : 0;
            int s = 1;
            if (n.IsNegative)
            {
                if (a.IsNegative) s = -1;   // (a/-1) = sign of a
                n = -n;
            }
            long e = (long)FullInt.TrailingZeroCount(n);
            if (e > 0)
            {
                if (a.IsEven) return 0;
                // (a/2) = 1 for a = ±1 mod 8, -1 for a = ±3 mod 8
                ulong a8 = (ulong)(a & 7);
                if ((e & 1) != 0 && (a8 == 3 || a8 == 5)) s = -s;
                n >>= (int)e;
            }
            if (n.IsOne) return s;
            var am = a % n;   // the sign of a: (a mod m / m) with a non-negative representative
            if (am.IsNegative) am += n;
            return s * Jacobi(am, n);
        }

        internal static FullInt Prev(FullInt value)   // value > 2
        {
            if (value == 3) return new FullInt(2);
            var c = value - 1;
            if (c.IsEven) c -= 1;
            return c.MagnitudeBitLength() <= 21 ? Walk(c, -1) : Search(c, -1);
        }

        internal static FullInt Next(FullInt value)
        {
            if (value < 2) return new FullInt(2);
            var c = value + 1;
            if (c.IsEven) { if (c == 2) return c; c += 1; }
            return c.MagnitudeBitLength() <= 20 ? Walk(c, 1) : Search(c, 1);
        }

        private static FullInt Walk(FullInt c, int step)   // odd c, short: the test each odd number
        {
            while (!IsProbablePrime(c, 0)) c += 2 * step;
            return c;
        }

        // the odd primes below 2^16 (the prime search's sieve)
        private static readonly uint[] SievePrimes = MakeSievePrimes();

        private static uint[] MakeSievePrimes()
        {
            var composite = new bool[1 << 16];
            var list = new System.Collections.Generic.List<uint>();
            for (int i = 3; i < composite.Length; i += 2)
            {
                if (composite[i]) continue;
                list.Add((uint)i);
                for (long j = (long)i * i; j < composite.Length; j += 2 * i) composite[j] = true;
            }
            return list.ToArray();
        }

        // From an odd c >= 2^20: the first probable prime c + 2j·dir, j = 0, 1, ... A window of j
        // is sieved at once by the odd primes below a bound (q marks every q-th j from the first
        // with c + 2j·dir ≡ 0 mod q: j ≡ -dir·c / 2, 1/2 = (q + 1) / 2); only unmarked j reach the
        // test, without its trial division. The bound grows with c (32·bits to 2^16, 1000 up to two words): a
        // longer c makes each test dearer, a further sieve leaves fewer (about 2e^-γ / ln bound of
        // the odd numbers). The window: about three times the expected gap.
        private static FullInt Search(FullInt c, int dir)
        {
            long bits = c.MagnitudeBitLength();
            long bound = bits <= 128 ? 1000 : Math.Min(1L << 16, 32 * bits);   // short: the test is cheap
            int count = Array.BinarySearch(SievePrimes, (uint)bound);
            if (count < 0) count = ~count;
            var odd = SievePrimes;
            var residues = new ulong[count];
            for (int i = 0; i < count;)
            {
                int j = i;
                ulong prod = 1;
                while (j < count && prod <= ulong.MaxValue / odd[j]) prod *= odd[j++];
                ulong m = FullInt.DivRem(null, c, prod);
                for (; i < j; i++) residues[i] = m % odd[i];
            }
            int window = (int)Math.Min(8192, Math.Max(128, c.MagnitudeBitLength()));
            var hit = new bool[window];
            for (ulong j0 = 0; ; j0 += (ulong)window)
            {
                Array.Clear(hit, 0, window);
                for (int i = 0; i < count; i++)
                {
                    ulong q = odd[i];
                    ulong first = (dir > 0 ? (q - residues[i]) % q : residues[i]) * ((q + 1) / 2) % q;
                    for (ulong j = (first + q - j0 % q) % q; j < (ulong)window; j += q) hit[j] = true;
                }
                for (int j = 0; j < window; j++)
                {
                    if (hit[j]) continue;
                    ulong offset = 2 * (j0 + (ulong)j);
                    var candidate = dir > 0 ? c + offset : c - offset;
                    if (candidate.MagnitudeBitLength() <= 20) return Walk(candidate, dir);   // below 2^20 going down
                    if (AfterSieve(candidate)) return candidate;
                }
            }
        }

        // IsProbablePrime(n, 0) for an n > 1000 without a factor below 1000
        private static bool AfterSieve(FullInt n) =>
            n.MagnitudeBitLength() <= 64 ? IsPrimeWord((ulong)n)
                : StrongProbable(n, new FullInt(2)) && !SquareRoot.IsSquare(n) && StrongLucas(n);
    }
}
