// Port of FullInt.Core/NttOps.cs: multiplication through number-theoretic transforms with the
// AVX2 kernels (NttAvx2.asm, x64 and x86). 32-bit digits, the cyclic convolution of length L
// (2^k or 3·2^k, the shortest at least the product's digits: at most 1.5 times the product)
// modulo three primes p < 2^30 with 3·2^22 | p - 1 (943718401 = 225·2^22 + 1, 918552577 =
// 219·2^22 + 1, 880803841 = 105·2^23 + 1): forward transforms, pointwise products, the inverse
// transform, times L^-1; every term is below (L/2)·2^64 <= 2^85 < p1·p2·p3 (2^89.3), so
// Garner's CRT gives it exactly and the carries put the words together. L <= 2^22 digits.
// A length 3·2^k: a radix-3 level on top (R3Dif / R3Dit, twiddles made on the way; AArch64, x64, x86:
// R3PfaDif / R3PfaDit, the prime-factor map - 3 and 2^k coprime, no twiddles), then three
// transforms of 2^k.
// Transforms: radix-2 levels two at a time, depth-first above Block values; the last three
// levels inside the registers. Twiddles in Montgomery form, W[h + j] = w_2h^j·2^32 mod p for
// every level h, with Wq = W·p^-1 mod 2^32; the inverse transform has its own tables.
#include <fullnumerics/Karatsuba.h>
#include <fullnumerics/kernels.h>

#include <algorithm>
#include <cstring>
#include <atomic>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <vector>
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
#include <arm_neon.h>
#endif

namespace fullnumerics {

namespace {

constexpr int MaxLog = 22;

// the kernels: NttAvx2.asm on x64 / x86 (with AVX2), the portable C++ ones on AArch64
// (ntt_portable.cpp)
#if FULLINT_X86_FAMILY
bool Available() { return Cpu::Has(Cpu::Avx2); }
#define NTT(name) Fullint64Ntt##name##WIN_avx2
#define NTT_CRT Fullint64NttCrtWIN
#define NTT_V(name) Fullint64Ntt##name##WIN_avx2
#else
bool Available() { return true; }
#if FULLINT_ARM64_ASM
#define NTT(name) Fullint64Ntt##name##WIN_neon     // NttNeon.s: every kernel
#define NTT_V(name) Fullint64Ntt##name##WIN_neon
#define NTT_CRT Fullint64NttCrtWIN_neon
#elif FULLINT_ARM32_ASM
// ARMv7: arm32/NttNeon.s when the CPU has NEON (optional there), the portable kernels otherwise
#define NTT(name) (Cpu::Has(Cpu::Neon) ? Fullint64Ntt##name##WIN_neon : Fullint64Ntt##name##WIN_portable)
#define NTT_V(name) NTT(name)
#define NTT_CRT (Cpu::Has(Cpu::Neon) ? Fullint64NttCrtWIN_neon : Fullint64NttCrtWIN_portable)
#else
#define NTT(name) Fullint64Ntt##name##WIN_portable
#define NTT_V(name) Fullint64Ntt##name##WIN_portable
#define NTT_CRT Fullint64NttCrtWIN_portable
#endif
#endif

#if (FULLINT_ARM64 && FULLINT_ARM64_ASM) || FULLINT_X86_FAMILY
#define R3DIF_NAME R3PfaDif
#define R3DIT_NAME R3PfaDit
#else
#define R3DIF_NAME R3Dif
#define R3DIT_NAME R3Dit
#endif
#define NTT_VX(name) NTT_V(name)   // (the name macro expanded first)

constexpr size_t Block = size_t(1) << 12;
constexpr uint32_t Primes[3] = { 943718401u, 918552577u, 880803841u };
constexpr uint32_t Generators[3] = { 7u, 5u, 26u };

constexpr uint64_t PowMod(uint64_t a, uint64_t e, uint64_t p)
{
    uint64_t r = 1;
    a %= p;
    while (e != 0)
    {
        if (e & 1) r = r * a % p;
        a = a * a % p;
        e >>= 1;
    }
    return r;
}

// the twiddles of one prime for transforms up to size values; immutable once published
struct Tables
{
    size_t size;
    uint32_t p, pinv;
    std::vector<uint32_t> W, Wq, IW, IWq;   // size + 8 entries: the kernels read 4 bytes past a vector

    Tables(int k, size_t n) : size(n), p(Primes[k])
    {
        uint32_t inv = 1;
        for (int i = 0; i < 5; i++) inv *= 2 - p * inv;
        pinv = inv;
        W.assign(n + 8, 0); Wq.assign(n + 8, 0); IW.assign(n + 8, 0); IWq.assign(n + 8, 0);
        // the top level h = n/2 by multiplication, the others every other entry of the next
        size_t h = n / 2;
        uint64_t w = PowMod(Generators[k], (p - 1) / n, p);
#if FULLINT_X86_FAMILY
        uint64_t cur = (uint64_t(1) << 32) % p;   // w^0 in Montgomery form
#else
        uint64_t cur = 1;                         // AArch64: w^0 itself (Shoup's form, below)
#endif
        for (size_t j = 0; j < h; j++)
        {
            W[h + j] = (uint32_t)cur;
            cur = cur * w % p;
        }
        // w^-j = w^(2h - j) = -w^(h - j)
        IW[h] = W[h];
        for (size_t j = 1; j < h; j++) IW[h + j] = p - W[2 * h - j];
        for (size_t lh = h / 2; lh >= 1; lh /= 2)
            for (size_t j = 0; j < lh; j++)
            {
                W[lh + j] = W[2 * lh + 2 * j];
                IW[lh + j] = IW[2 * lh + 2 * j];
            }
        for (size_t i = 1; i < n; i++)
        {
#if FULLINT_X86_FAMILY
            Wq[i] = W[i] * inv;
            IWq[i] = IW[i] * inv;
#else
            // AArch64: the twiddles by Shoup's method, wq = floor(w·2^32 / p): a·w mod p as
            // a·w - hi(a·wq)·p in [0, 2p) for any a < 2^32 - five NEON instructions against
            // Montgomery's nine (ntt_portable.cpp, NttNeon.s)
            Wq[i] = (uint32_t)(((uint64_t)W[i] << 32) / p);
            IWq[i] = (uint32_t)(((uint64_t)IW[i] << 32) / p);
#endif
        }
    }
};

// the published tables; the replaced ones stay alive (a transform may still read them)
// constinit (here and in the other files): ready before any dynamic initializer - a FullInt may be
// used before main
constinit std::atomic<const Tables*> current[3];
constinit std::mutex gate;
// a function's static, made when first reached (a vector / string cannot be constinit with GCC 11's library or MSVC's Debug one)
std::vector<std::unique_ptr<Tables>>& Built() { static std::vector<std::unique_ptr<Tables>> v; return v; }

const Tables& Get(int k, size_t size)
{
    const Tables* t = current[k].load(std::memory_order_acquire);
    if (t && t->size >= size) return *t;
    std::lock_guard<std::mutex> lock(gate);
    t = current[k].load(std::memory_order_relaxed);
    if (!t || t->size < size)
    {
        size_t s = std::max(size, Block);
        if (t) s = std::max(s, std::min(2 * t->size, size_t(1) << MaxLog));
        Built().push_back(std::make_unique<Tables>(k, s));
        t = Built().back().get();
        current[k].store(t, std::memory_order_release);
    }
    return *t;
}

// Garner's constants: p1, p2, p3, p1^-1 mod p2 and its Shoup factor, p1 mod p3 and its Shoup
// factor, (p1·p2)^-1 mod p3 and its Shoup factor, p1·p2
struct Crt
{
    uint64_t k[10] = {};
    constexpr Crt()
    {
        uint64_t p1 = Primes[0], p2 = Primes[1], p3 = Primes[2];
        uint64_t inv12 = PowMod(p1 % p2, p2 - 2, p2);
        uint64_t p1m3 = p1 % p3;
        uint64_t inv123 = PowMod(p1 % p3 * (p2 % p3) % p3, p3 - 2, p3);
        uint64_t v[10] = { p1, p2, p3, inv12, (inv12 << 32) / p2, p1m3, (p1m3 << 32) / p3, inv123, (inv123 << 32) / p3, p1 * p2 };
        std::copy(v, v + 10, k);
    }
};
// made by the compiler: computed at start-up, a FullInt used before main (a static initializer;
// FULLINT_PROFILE=auto's tuner) multiplied by zero constants - garbage, and ToString's Newton never ended
constexpr Crt crt;

#if FULLINT_ARM64 && FULLINT_ARM64_ASM
// Garner in passes (in place of NttNeon.s's digit at a time, a long chain of products a digit):
// v2 and v3 a digit at a time, independent (the compiler's vector loop; into x1 and x2), then
// the sum of the digits' values as numbers - V1 + p1·(V2 + p2·V3), Vk the string of the vk
// (len words each) - by two products by a word below 2^32 and two additions. x0..x2: nd = 2·len
// residues in [0, p) (x1, x2 overwritten); r: len words; returns the carry out of the top word.
uint64_t CrtPasses(uint32_t* x0, uint32_t* x1, uint32_t* x2, int64_t nd, uint64_t* r, int64_t len, const uint64_t* k)
{
    const uint32_t p1 = (uint32_t)k[0], p2 = (uint32_t)k[1], p3 = (uint32_t)k[2];
    const uint32_t inv12 = (uint32_t)k[3], inv12s = (uint32_t)k[4], p1m3 = (uint32_t)k[5], p1m3s = (uint32_t)k[6];
    const uint32_t inv123 = (uint32_t)k[7], inv123s = (uint32_t)k[8];
    // four digits a step (NEON): Shoup's product by a constant - q = hi32(a·cs) (umull, umull2,
    // uzp2), a·c - q·p by mul / mls; the reductions as min(v, v - p)
    const uint32x4_t P2 = vdupq_n_u32(p2), P3 = vdupq_n_u32(p3), P3x2 = vdupq_n_u32(2 * p3);
    auto shoup = [](uint32x4_t a, uint32_t c, uint32_t cs, uint32x4_t p) {
        uint32x4_t q = vuzp2q_u32(vreinterpretq_u32_u64(vmull_n_u32(vget_low_u32(a), cs)),
                                  vreinterpretq_u32_u64(vmull_high_n_u32(a, cs)));
        uint32x4_t v = vmlsq_u32(vmulq_n_u32(a, c), q, p);
        return vminq_u32(v, vsubq_u32(v, p));
    };
    int64_t i = 0;
    for (; i + 4 <= nd; i += 4)
    {
        uint32x4_t v1 = vld1q_u32(x0 + i), a1 = vld1q_u32(x1 + i), a2 = vld1q_u32(x2 + i);
        uint32x4_t m2 = vminq_u32(v1, vsubq_u32(v1, P2)), m3 = vminq_u32(v1, vsubq_u32(v1, P3));
        uint32x4_t d = vsubq_u32(vaddq_u32(a1, P2), m2);
        d = vminq_u32(d, vsubq_u32(d, P2));
        uint32x4_t v2 = shoup(d, inv12, inv12s, P2);
        uint32x4_t t = vsubq_u32(vsubq_u32(vaddq_u32(a2, P3x2), m3), shoup(v2, p1m3, p1m3s, P3));
        t = vminq_u32(t, vsubq_u32(t, P3));
        t = vminq_u32(t, vsubq_u32(t, P3));
        vst1q_u32(x1 + i, v2);
        vst1q_u32(x2 + i, shoup(t, inv123, inv123s, P3));
    }
    for (; i < nd; i++)
    {
        uint32_t v1 = x0[i];
        uint32_t m2 = v1 >= p2 ? v1 - p2 : v1, m3 = v1 >= p3 ? v1 - p3 : v1;   // (p1 < 2·p2, 2·p3)
        uint32_t d = x1[i] + p2 - m2;                                        // (0, 2·p2)
        d = d >= p2 ? d - p2 : d;
        uint32_t v2 = d * inv12 - (uint32_t)(((uint64_t)d * inv12s) >> 32) * p2;   // Shoup: [0, 2·p2)
        v2 = v2 >= p2 ? v2 - p2 : v2;
        uint32_t e = v2 * p1m3 - (uint32_t)(((uint64_t)v2 * p1m3s) >> 32) * p3;
        e = e >= p3 ? e - p3 : e;
        uint32_t t = x2[i] + 2 * p3 - m3 - e;                                // (0, 3·p3), 3·p3 < 2^32
        t = t >= p3 ? t - p3 : t;
        t = t >= p3 ? t - p3 : t;
        uint32_t v3 = t * inv123 - (uint32_t)(((uint64_t)t * inv123s) >> 32) * p3;
        x1[i] = v2;
        x2[i] = v3 >= p3 ? v3 - p3 : v3;
    }
    // the digit strings as words, the high word first
    for (int64_t w = 0; w < len; w++) std::memcpy(r + (len - 1 - w), x0 + 2 * w, 8);
    auto reverse = [len](uint32_t* x) {
        for (int64_t i = 0, j = len - 1; i < j; i++, j--)
        {
            uint64_t a, b;
            std::memcpy(&a, x + 2 * i, 8);
            std::memcpy(&b, x + 2 * j, 8);
            std::memcpy(x + 2 * i, &b, 8);
            std::memcpy(x + 2 * j, &a, 8);
        }
    };
    reverse(x1);
    reverse(x2);
    uint64_t *v2 = reinterpret_cast<uint64_t*>(x1), *v3 = reinterpret_cast<uint64_t*>(x2);
    uint64_t c = Fullint64MulSmallWIN(v3, v3, len, p2);   // T = V2 + p2·V3 (+ c·β^len)
    c += Fullint64AddNWIN(v3, v2, v3, len);
    uint64_t top = Fullint64MulSmallWIN(v3, v3, len, p1) + p1 * c;   // V1 + p1·T
    return top + Fullint64AddNWIN(r, v3, r, len);
}
#undef NTT_CRT
#define NTT_CRT CrtPasses
#endif

// decimation in frequency, depth-first
void Forward(uint32_t* x, size_t L, const uint32_t* w, const uint32_t* wq, uint32_t p)
{
    if (L > Block)
    {
        NTT_V(Dif2)(x, (int64_t)L, (int64_t)(L / 2), w, wq, p);
        size_t q = L / 4;
        for (int i = 0; i < 4; i++) Forward(x + i * q, q, w, wq, p);
        return;
    }
    size_t h = L / 2;
    for (; h >= 16; h /= 4) NTT_V(Dif2)(x, (int64_t)L, (int64_t)h, w, wq, p);
    if (h == 8) NTT_V(Dif1)(x, (int64_t)L, 8, w, wq, p);
    NTT_V(Dif3)(x, (int64_t)L, w, wq, p);
}

// decimation in time with the inverse twiddles: Forward backwards (without the L^-1)
void Inverse(uint32_t* x, size_t L, const uint32_t* w, const uint32_t* wq, uint32_t p)
{
    if (L > Block)
    {
        size_t q = L / 4;
        for (int i = 0; i < 4; i++) Inverse(x + i * q, q, w, wq, p);
        NTT_V(Dit2)(x, (int64_t)L, (int64_t)(L / 2), w, wq, p);
        return;
    }
    NTT_V(Dit3)(x, (int64_t)L, w, wq, p);
    size_t h = 8;
    while (h < L)
    {
        if (2 * h < L)
        {
            NTT_V(Dit2)(x, (int64_t)L, (int64_t)(2 * h), w, wq, p);
            h *= 4;
        }
        else
        {
            NTT_V(Dit1)(x, (int64_t)L, (int64_t)h, w, wq, p);
            h *= 2;
        }
    }
}

// the transform length for n digits: the shortest 2^k or 3·2^k (k >= 4) from n
size_t Length(size_t n)
{
    size_t L = 16;
    while (L < n) L *= 2;
    size_t l3 = L / 4 * 3;   // 3·2^(k-2)
    return l3 >= n && l3 >= 48 ? l3 : L;
}

// the radix-3 level's constants for N = 3M (NttAvx2.asm): w = w_N (inverse: w^-1), ω = w^M;
// nine vectors: w^0..7, w^0,2,..,14, w^8 and its q, w^16 and its q, ω and its q, p^-1
// (Montgomery form: ·2^32 mod p; q = ·p^-1 mod 2^32)
// AArch64 (NttNeon.s's R3Pfa kernels): the prime-factor map, no twiddles between the levels -
// ω = w^M (a cube root of unity), fourteen vectors: ω^(c mod 3) for c = 4i .. 4i + 3 of the
// phases i = 0, 1, 2 and their q, ω^(2c mod 3) and their q, ρ = ω^M and its q (Shoup's form).
// x64 / x86 (NttAvx2.asm's R3Pfa): the same map on 8 lanes, Montgomery form - twenty vectors:
// ω^(c mod 3) of the phases 0, 1, 2 (c = 8i .. 8i + 7, i mod 3), their odd lanes, their q;
// the same for ω^(2c mod 3); ρ and its q.
struct R3Constants
{
    alignas(32) uint32_t c[160];
    R3Constants(int k, const Tables& t, size_t n, bool inverse)
    {
        uint64_t p = t.p, r = (uint64_t(1) << 32) % p;
        uint64_t w = PowMod(Generators[k], (p - 1) / n, p);
        if (inverse) w = PowMod(w, p - 2, p);
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
        (void)r;
        size_t M = n / 3;
        uint64_t cube = PowMod(w, M, p), pw[3] = { 1, cube, cube * cube % p };
        auto put = [&](int vec, int lane, uint64_t v) {
            c[4 * vec + lane] = (uint32_t)v;
            c[4 * (vec + 3) + lane] = (uint32_t)((v << 32) / p);
        };
        for (int ph = 0; ph < 3; ph++)
            for (int l = 0; l < 4; l++)
            {
                size_t col = 4 * ph + l;
                put(ph, l, pw[col % 3]);
                put(6 + ph, l, pw[2 * col % 3]);
            }
        uint64_t rho = pw[M % 3];
        for (int l = 0; l < 4; l++)
        {
            c[48 + l] = (uint32_t)rho;
            c[52 + l] = (uint32_t)((rho << 32) / p);
        }
        return;
#elif FULLINT_X86_FAMILY
        size_t M = n / 3;
        uint64_t cube = PowMod(w, M, p), pw[3] = { 1, cube, cube * cube % p };
        auto montf = [&](uint64_t v) { return (uint32_t)(v * r % p); };
        for (int s = 1; s <= 2; s++)
            for (int ph = 0; ph < 3; ph++)
            {
                uint32_t* v = c + 8 * (9 * (s - 1) + ph);
                for (int l = 0; l < 8; l++) v[l] = montf(pw[s * ((ph + l) % 3) % 3]);
                uint32_t* odd = v + 24;
                uint32_t* q = v + 48;
                for (int l = 0; l < 8; l++)
                {
                    odd[l] = l % 2 == 0 ? v[l + 1] : 0;   // vpsrlq 32
                    q[l] = v[l] * t.pinv;
                }
            }
        uint32_t rho = montf(pw[M % 3]);
        for (int l = 0; l < 8; l++)
        {
            c[144 + l] = rho;
            c[152 + l] = rho * t.pinv;
        }
        return;
#endif
        auto mont = [&](uint64_t v) { return (uint32_t)(v * r % p); };
        uint64_t wj = 1, w2 = w * w % p, w2j = 1;
        for (int j = 0; j < 8; j++)
        {
            c[j] = mont(wj);
            c[8 + j] = mont(w2j);
            wj = wj * w % p;
            w2j = w2j * w2 % p;
        }
        uint32_t s1 = mont(wj), s2 = mont(w2j), om = mont(PowMod(w, n / 3, p));
        for (int j = 0; j < 8; j++)
        {
            c[16 + j] = s1; c[24 + j] = s1 * t.pinv;
            c[32 + j] = s2; c[40 + j] = s2 * t.pinv;
            c[48 + j] = om; c[56 + j] = om * t.pinv;
            c[64 + j] = t.pinv;
        }
    }
};

// a transform of M (r3: 3M) values: the radix-3 level first, then three of M
void Forward3(uint32_t* x, size_t M, const R3Constants* k, const Tables& t)
{
    if (!k)
    {
        Forward(x, M, t.W.data(), t.Wq.data(), t.p);
        return;
    }
    NTT_VX(R3DIF_NAME)(x, (int64_t)M, k->c, t.p);
    for (int i = 0; i < 3; i++) Forward(x + i * M, M, t.W.data(), t.Wq.data(), t.p);
}

void Inverse3(uint32_t* x, size_t M, const R3Constants* k, const Tables& t)
{
    if (!k)
    {
        Inverse(x, M, t.IW.data(), t.IWq.data(), t.p);
        return;
    }
    for (int i = 0; i < 3; i++) Inverse(x + i * M, M, t.IW.data(), t.IWq.data(), t.p);
    NTT_VX(R3DIT_NAME)(x, (int64_t)M, k->c, t.p);
}

// the cyclic convolution of a and b in L 32-bit digits (L = 2^k or 3·2^k, at least the digits
// of both; a and b the same words: a square), its digits put together into the r.size() <= L/2
// words of r; returns the carry out of the top
uint64_t NttConvolve(CSpan a, CSpan b, Span r, size_t L, const uint32_t* image = nullptr)
{
    bool square = !image && a.data() == b.data() && a.size() == b.size();
    size_t len = r.size(), nd = 2 * len;
    // one buffer per thread, grown on demand (the transforms call nothing that multiplies)
    thread_local std::unique_ptr<uint32_t[]> buffer;
    thread_local size_t capacity = 0;
    if (capacity < 4 * L)
    {
        buffer = std::make_unique_for_overwrite<uint32_t[]>(4 * L);
        capacity = 4 * L;
    }
    uint32_t* buf = buffer.get();
    uint32_t* y = buf + 3 * L;
    bool r3 = (L & (L - 1)) != 0;   // 3·2^k: a radix-3 level on top
    size_t M = r3 ? L / 3 : L;
    for (int k = 0; k < 3; k++)
    {
        const Tables& t = Get(k, M);
        uint32_t* x = buf + k * L;
        std::unique_ptr<R3Constants> fk, ik;
        if (r3)
        {
            fk = std::make_unique<R3Constants>(k, t, L, false);
            ik = std::make_unique<R3Constants>(k, t, L, true);
        }
        NTT(Load)(a.data(), (int64_t)a.size(), x, (int64_t)L, t.p);
        Forward3(x, M, fk.get(), t);
        if (image)
        {
            NTT_V(Point)(x, image + k * L, (int64_t)L, t.p, t.pinv);   // b's transform kept
        }
        else if (square)
        {
            NTT_V(Point)(x, x, (int64_t)L, t.p, t.pinv);
        }
        else
        {
            NTT(Load)(b.data(), (int64_t)b.size(), y, (int64_t)L, t.p);
            Forward3(y, M, fk.get(), t);
            NTT_V(Point)(x, y, (int64_t)L, t.p, t.pinv);
        }
        Inverse3(x, M, ik.get(), t);
        // × 2^32·L^-1 (a Montgomery product by 2^64·L^-1): the pointwise products left one 2^-32
        uint64_t c = (uint64_t(1) << 32) % t.p;
        c = c * c % t.p * PowMod(L, t.p - 2, t.p) % t.p;
        NTT_V(Scale)(x, (int64_t)((nd + 7) & ~size_t(7)), t.p, (uint32_t)c, (uint32_t)c * t.pinv);
    }
    return NTT_CRT(buf, buf + L, buf + 2 * L, (int64_t)nd, r.data(), (int64_t)len, crt.k);
}

bool Fits(size_t len) { return 2 * len <= (size_t(1) << MaxLog); }

// + carry modulo β^m - 1 (the end-around carry), β^m - 1 written as 0
void WrapCarry(Span r, uint64_t carry)
{
    size_t m = r.size();
    while (carry != 0)
    {
        uint64_t c = carry;
        for (size_t i = m; i-- > 0 && c != 0;)
        {
            uint64_t v = r[i] + c;
            c = v < c ? 1 : 0;
            r[i] = v;
        }
        carry = c;
    }
    for (uint64_t w : r) if (w != ~0ull) return;
    std::fill(r.begin(), r.end(), 0);
}

#if !FULLINT_X86_FAMILY
// The truncated transform (van der Hoeven's TFT, over blocks): a power-of-two transform of
// L = S·M values of which only the first j blocks of M (memory order: the evaluation points of
// the first j·M outputs) are wanted; the inputs zero from block nin. The top levels (S = 8
// blocks) here, a level at a time over whole blocks with the column's twiddle; under them the
// transforms of M values by the kernels. The inverse: the first l blocks of values known, the
// coefficients from block l known zero - the unknown ones back by the mixed butterflies (the
// sum and one input known: the other input; both outputs: both inputs), the sub-trees with all
// their values by the kernels. Unnormalized: the coefficients come back L times, the caller
// scales by L^-1.
struct TftCtx
{
    size_t M;
    const Tables* t;
};

inline uint32_t MulSh(uint32_t a, uint32_t w, uint32_t wq, uint32_t p)
{
    uint32_t q = (uint32_t)(((uint64_t)a * wq) >> 32);
    return a * w - q * p;   // [0, 2p) for any a < 2^32
}

inline uint32_t Red2(uint32_t v, uint32_t p2) { return v >= p2 ? v - p2 : v; }

// x: S blocks; inputs zero from block nin; outputs wanted in blocks [0, nout)
void TftForward(uint32_t* x, size_t S, size_t nin, size_t nout, const TftCtx& c)
{
    if (nout == 0 || nin == 0) return;   // nothing wanted, or all zero (and stays zero)
    const Tables& t = *c.t;
    size_t M = c.M;
    if (nout >= S && nin >= S / 2)
    {
        Forward(x, S * M, t.W.data(), t.Wq.data(), t.p);   // all of it: the kernels
        return;
    }
    if (S == 1) { Forward(x, M, t.W.data(), t.Wq.data(), t.p); return; }
    size_t half = S / 2, h = half * M;
    uint32_t p = t.p, p2 = 2 * p;
    const uint32_t *w = t.W.data() + h, *wq = t.Wq.data() + h;
    bool second = nout > half;
    size_t n1 = std::min(nin, half);
    for (size_t r = 0; r < n1; r++)
    {
        uint32_t *u = x + r * M, *v = x + (r + half) * M;
        const uint32_t *wr = w + r * M, *wqr = wq + r * M;
        if (r + half >= nin)   // v zero: (u, u·w)
        {
            if (second) for (size_t i = 0; i < M; i++) v[i] = MulSh(u[i], wr[i], wqr[i], p);
        }
        else if (second)
            for (size_t i = 0; i < M; i++)
            {
                uint32_t a = u[i], b = v[i];
                u[i] = Red2(a + b, p2);
                v[i] = MulSh(a - b + p2, wr[i], wqr[i], p);
            }
        else
            for (size_t i = 0; i < M; i++) u[i] = Red2(u[i] + v[i], p2);
    }
    TftForward(x, half, n1, std::min(nout, half), c);
    if (second) TftForward(x + h, half, n1, nout - half, c);
}

// x: S blocks; [0, l) the values, [l, S) the known coefficients S·M times (zero at the top).
// Unnormalized: the coefficients come back S·M times (a sub-tree of s blocks: s·M times), so a
// sub-tree with all its values (l = S) is the kernels' inverse transform at once, and a pair with
// both outputs wanted is X = A ± B/w (A, B from the halves, (S/2)·M times) - one product.
void TftInverse(uint32_t* x, size_t S, size_t l, const TftCtx& c)
{
    if (l == 0) return;
    const Tables& t = *c.t;
    size_t M = c.M;
    if (l == S) { Inverse(x, S * M, t.IW.data(), t.IWq.data(), t.p); return; }
    size_t half = S / 2, h = half * M;
    uint32_t p = t.p, p2 = 2 * p;
    const uint32_t *w = t.W.data() + h, *wq = t.Wq.data() + h, *iw = t.IW.data() + h, *iwq = t.IWq.data() + h;
    if (l >= half)
    {
        size_t m = l - half;
        TftInverse(x, half, half, c);   // the first half's inputs A_r = x_r + x_(r+half), all
        // x_(r+half) known (X, S·M times): X_r = 2A_r - X, B_r = (x_r - x_(r+half))·w = (A_r - X)·w
        for (size_t r = m; r < half; r++)
        {
            uint32_t *u = x + r * M, *v = x + (r + half) * M;
            const uint32_t *wr = w + r * M, *wqr = wq + r * M;
            for (size_t i = 0; i < M; i++)
            {
                uint32_t a = Red2(u[i], p2), b = v[i];   // (AArch64: the kernels' inverse leaves [0, 4p))
                u[i] = Red2(Red2(a + a, p2) - b + p2, p2);
                v[i] = MulSh(a - b + p2, wr[i], wqr[i], p);
            }
        }
        TftInverse(x + h, half, m, c);   // B_r for r < m
        for (size_t r = 0; r < m; r++)   // both: X_r, X_(r+half) = A_r ± B_r / w
        {
            uint32_t *u = x + r * M, *v = x + (r + half) * M;
            const uint32_t *iwr = iw + r * M, *iwqr = iwq + r * M;
            for (size_t i = 0; i < M; i++)
            {
                uint32_t a = Red2(u[i], p2), b = MulSh(v[i], iwr[i], iwqr[i], p);
                u[i] = Red2(a + b, p2);
                v[i] = Red2(a - b + p2, p2);
            }
        }
    }
    else
    {
        for (size_t r = l; r < half; r++)   // A_r = (X_r + X_(r+half)) / 2, both known
        {
            uint32_t *u = x + r * M, *v = x + (r + half) * M;
            for (size_t i = 0; i < M; i++)
            {
                uint32_t s = Red2(u[i] + v[i], p2);
                u[i] = (s + (p & (0u - (s & 1)))) >> 1;   // [0, 1.5p)
            }
        }
        TftInverse(x, half, l, c);
        for (size_t r = 0; r < l; r++)   // X_r = 2A_r - X_(r+half)
        {
            uint32_t *u = x + r * M, *v = x + (r + half) * M;
            for (size_t i = 0; i < M; i++)
            {
                uint32_t a = Red2(u[i], p2);
                u[i] = Red2(Red2(a + a, p2) - v[i] + p2, p2);
            }
        }
    }
}

// a·b through the truncated transform on L = S·M (a power of two; S = 8 or 16 blocks), j blocks
// of M (j·M >= the product's digits); r: the product's words
void NttConvolveTft(CSpan a, CSpan b, Span r, size_t L, size_t S, size_t j)
{
    bool square = a.data() == b.data() && a.size() == b.size();
    size_t len = r.size(), nd = 2 * len, M = L / S, lt = j * M;
    thread_local std::unique_ptr<uint32_t[]> buffer;
    thread_local size_t capacity = 0;
    if (capacity < 4 * L)
    {
        buffer = std::make_unique_for_overwrite<uint32_t[]>(4 * L);
        capacity = 4 * L;
    }
    uint32_t* buf = buffer.get();
    uint32_t* y = buf + 3 * L;
    size_t na = (2 * a.size() + M - 1) / M, nb = (2 * b.size() + M - 1) / M;
    for (int k = 0; k < 3; k++)
    {
        const Tables& t = Get(k, L);
        TftCtx c{ M, &t };
        uint32_t* x = buf + k * L;
        NTT(Load)(a.data(), (int64_t)a.size(), x, (int64_t)lt, t.p);
        TftForward(x, S, na, j, c);
        if (square) NTT_V(Point)(x, x, (int64_t)lt, t.p, t.pinv);
        else
        {
            NTT(Load)(b.data(), (int64_t)b.size(), y, (int64_t)lt, t.p);
            TftForward(y, S, nb, j, c);
            NTT_V(Point)(x, y, (int64_t)lt, t.p, t.pinv);
        }
        std::memset(x + lt, 0, (L - lt) * sizeof(uint32_t));   // the coefficients from block j: zero
        TftInverse(x, S, j, c);
        // × 2^32·L^-1 (the pointwise products left one 2^-32; the coefficients L times)
        uint64_t s = (uint64_t(1) << 32) % t.p;
        s = s * s % t.p * PowMod(L, t.p - 2, t.p) % t.p;
        NTT_V(Scale)(x, (int64_t)((nd + 7) & ~size_t(7)), t.p, (uint32_t)s, (uint32_t)s * t.pinv);
    }
    NTT_CRT(buf, buf + L, buf + 2 * L, (int64_t)nd, r.data(), (int64_t)len, crt.k);
}

// the truncated transform's choice for nd digits: L a power of two, j of its S blocks (S = 8,
// or 16 with NttTftBlocks 16, where that is shorter); 0: none - below NttTft digits, blocks
// under 64 values, or the plain lengths (2^a, 3·2^a) as short
size_t TftChoose(size_t nd, size_t& L, size_t& S)
{
    if (Karatsuba::NttTft <= 0 || nd < (size_t)Karatsuba::NttTft) return 0;
    L = 16;
    while (L < nd) L *= 2;
    size_t best = 0, bestLen = Length(nd);
    for (size_t s = 8; s <= (size_t)std::max(8, (int)Karatsuba::NttTftBlocks); s *= 2)
    {
        size_t M = L / s, j = (nd + M - 1) / M;
        if (M < 64 || 16 * j >= 15 * s || j * M >= bestLen) continue;   // (15/16 loses to 2^a)
        if (Karatsuba::NttTftForce > 0 && j != (size_t)Karatsuba::NttTftForce) continue;
        best = j;
        bestLen = j * M;
        S = s;
    }
    return best;
}
#endif

}  // namespace

bool Karatsuba::NttFits(size_t len) { return Available() && Fits(len); }

namespace {

// the transform's length for nd digits as NttMultiply takes it; tft: the truncated one (as fast
// a value as a power of two)
size_t UsedLength(size_t nd, bool& tft)
{
    tft = false;
#if !FULLINT_X86_FAMILY
    size_t L, S;
    if (size_t j = TftChoose(nd, L, S))
    {
        tft = true;
        return j * (L / S);
    }
#endif
    return Length(nd);
}

}  // namespace

bool Karatsuba::NttWorth(size_t len, bool full)
{
    if (!NttFits(len)) return false;
    size_t nd = 2 * len;
    bool tft;
    return full || 10 * nd >= 9 * UsedLength(nd, tft);
}

bool Karatsuba::NttWorthBalanced(size_t len, bool tftToo)
{
    if (!NttFits(len)) return false;
    bool tft;
    size_t nd = 2 * len, L = UsedLength(nd, tft);
    if (tft && !tftToo) L = Length(nd);   // as without the truncated transform
    return 6 * nd >= 5 * L;   // 2^a, 3·2^a (since its prime-factor level and the lazy inverse) or the TFT's
}

bool Karatsuba::NttMultiply(CSpan a, CSpan b, Span r)
{
    if (r.size() != a.size() + b.size()) throw std::invalid_argument("r.size() must be a.size() + b.size()");
    if (a.empty() || b.empty() || !Available() || !Fits(r.size())) return false;
#if !FULLINT_X86_FAMILY
    size_t L, S;
    if (size_t j = TftChoose(2 * r.size(), L, S))
    {
        NttConvolveTft(a, b, r, L, S, j);
        return true;
    }
#endif
    NttConvolve(a, b, r, Length(2 * r.size()));
    return true;
}

size_t Karatsuba::NttCyclicLength(size_t minWords)
{
    if (!Available()) return 0;
    size_t m = Length(2 * std::max(minWords, size_t(8))) / 2;   // 2^a or 3·2^a
    return Fits(m) ? m : 0;
}

void Karatsuba::NttMultiplyCyclic(CSpan a, CSpan b, Span r)
{
    WrapCarry(r, NttConvolve(a, b, r, 2 * r.size()));
}

Karatsuba::NttImage Karatsuba::NttPrepare(CSpan b, size_t words, bool cyclic)
{
    NttImage img;
    if (!Available() || !Fits(words)) return img;
    size_t L = cyclic ? 2 * words : Length(2 * words);
    img.L = L;
    img.words = words;
    img.cyclic = cyclic;
    img.data.resize(3 * L);
    bool r3 = (L & (L - 1)) != 0;
    size_t M = r3 ? L / 3 : L;
    for (int k = 0; k < 3; k++)
    {
        const Tables& t = Get(k, M);
        uint32_t* y = img.data.data() + k * L;
        std::unique_ptr<R3Constants> fk;
        if (r3) fk = std::make_unique<R3Constants>(k, t, L, false);
        NTT(Load)(b.data(), (int64_t)b.size(), y, (int64_t)L, t.p);
        Forward3(y, M, fk.get(), t);
    }
    return img;
}

void Karatsuba::NttMultiplyImage(CSpan a, const NttImage& b, Span r)
{
    uint64_t carry = NttConvolve(a, CSpan(), r, b.L, b.data.data());
    if (b.cyclic) WrapCarry(r, carry);
}

}  // namespace fullnumerics
