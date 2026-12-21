// Stage 1b of docs/FULLDECIMAL_DESIGN.md: the cost of the binary mantissa. Each FullDecimal
// operation as FullDecimal will do it (FullInt's public methods on the mantissa) against
// libmpdec's own operation on the same values (base-10^19 words, the reference and the rival):
//   add        a + b, same scale
//   align7     a (scale 7) + b (scale 0): b aligned by 10^7 first
//   alignhalf  the same with k = D/2 digits;  alignfull: k = D (D = the operands' digits)
//   round7     cut 7 digits, HalfEven (Round to a scale 7 lower);  roundhalf: cut D/2 digits;
//              roundmost: cut all but 7 (Round(x, 2) of a value with a long fraction)
//   digits     the digit count (libmpdec keeps it in the value: a field read)
//   tostr      the coefficient's digits as text;  parse: back from text
//   mul        a * b, exact
//   div        a / b to exactly D significant digits, HalfEven (the explicit path)
// In-place on both sides (results into existing values), memory reuse alike.
// Each cell: batches of >= 3 ms, the minimum over rounds, the two sides interleaved.
// Before timing, every operation's result is compared with libmpdec's: digits and exponent alike.
//
// usage: fulldecimal_bench_mpdec [--max WORDS] [--ops add,mul,...] [--cpu K] [--quick] [--csv file]
// libmpdec is a benchmark / reference dependency only (BSD); outputs compared, never its code.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/Tuning.h>
#include <fullnumerics/Version.h>

extern "C" {
#include <mpdecimal.h>
}

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#if defined(_WIN32)
#define NOMINMAX
#include <windows.h>
#endif

using fullnumerics::FullInt;
using fullnumerics::RoundingMode;

namespace {

uint64_t state = 12345;
uint64_t Next()   // splitmix64
{
    uint64_t z = (state += 0x9E3779B97F4A7C15ull);
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ull;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBull;
    return z ^ (z >> 31);
}

FullInt Random(int words)
{
    std::vector<uint64_t> w(words);
    for (auto& x : w) x = Next();
    if (w[0] == 0) w[0] = 1;
    return FullInt::FromWords(w, fullnumerics::WordOrder::MostSignificantFirst);
}

long long Now()
{
    return std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
}

template <class F>
FULLINT_NOINLINE void Call(const F& f) { f(); }

template <class F>
double Batch(const F& f, long long iters)
{
    long long t0 = Now();
    for (long long i = 0; i < iters; i++) Call(f);
    return double(Now() - t0) / iters;
}

double batchTarget = 3e6;
int quickRounds = 0;

template <class F>
long long Calibrate(const F& f)
{
    for (long long iters = 1;; iters *= 4)
    {
        double per = Batch(f, iters);
        if (per * iters >= batchTarget / 4 || iters >= (1LL << 30)) return std::max(1LL, (long long)(batchTarget / std::max(per, 0.01)));
    }
}

template <class F, class G>
std::pair<double, double> Run(const F& ours, const G& theirs)
{
    long long io = Calibrate(ours), it = Calibrate(theirs);
    double perCall = Batch(ours, 1);
    int rounds = quickRounds ? quickRounds : perCall > 20e6 ? 3 : perCall > 2e6 ? 5 : 11;
    double bo = 1e300, bt = 1e300;
    for (int r = 0; r < rounds; r++)
    {
        bo = std::min(bo, Batch(ours, io));
        bt = std::min(bt, Batch(theirs, it));
    }
    return { bo, bt };
}

std::string Fmt(double ns)
{
    char buf[32];
    if (ns >= 1e6) std::snprintf(buf, sizeof buf, "%.2f ms", ns / 1e6);
    else if (ns >= 1e3) std::snprintf(buf, sizeof buf, "%.2f us", ns / 1e3);
    else std::snprintf(buf, sizeof buf, "%.1f ns", ns);
    return buf;
}

// a libmpdec value; the context: unbounded precision (exact) unless set
struct Mpd
{
    mpd_t* p = mpd_qnew();
    Mpd() = default;
    Mpd(const Mpd&) = delete;
    Mpd& operator=(const Mpd&) = delete;
    ~Mpd() { mpd_del(p); }
};

mpd_context_t exact;

void Set(Mpd& x, const FullInt& mantissa, long long exponent)
{
    std::string s = mantissa.ToString() + "E" + std::to_string(exponent);
    uint32_t st = 0;
    mpd_qset_string_exact(x.p, s.c_str(), &st);
    if (st & MPD_Errors) { std::printf("set failed: %s\n", s.c_str()); std::exit(3); }
}

int failures = 0;

// our result (mantissa, exponent = -scale) against libmpdec's: the same digits and exponent
void Check(const char* op, int words, const FullInt& m, long long exponent, const Mpd& expected)
{
    Mpd got;
    Set(got, m, exponent);
    if (mpd_cmp_total(got.p, expected.p) != 0)
    {
        failures++;
        char* e = mpd_to_sci(expected.p, 0);
        std::string g = m.ToString();
        std::printf("MISMATCH %s n=%d: ours %.40s...E%lld, libmpdec %.40s...\n", op, words, g.c_str(), exponent, e);
        mpd_free(e);
    }
}

volatile long long sink;
std::string ops;
FILE* csv;

bool Want(const char* op) { return ops.empty() || ops.find(std::string(",") + op + ",") != std::string::npos; }

void Report(const char* op, int words, long long digits, std::pair<double, double> t)
{
    std::printf("| %-9s | %6d | %7lld | %10s | %10s | %6.2f |\n", op, words, digits, Fmt(t.first).c_str(), Fmt(t.second).c_str(), t.second / t.first);
    std::fflush(stdout);
    if (csv) std::fprintf(csv, "%s,%d,%lld,%.1f,%.1f\n", op, words, digits, t.first, t.second);
}

}  // namespace

int main(int argc, char** argv)
{
    int maxWords = 10000, cpu = -1;
    for (int i = 1; i < argc; i++)
    {
        std::string a = argv[i];
        if (a == "--max" && i + 1 < argc) maxWords = std::atoi(argv[++i]);
        else if (a == "--cpu" && i + 1 < argc) cpu = std::atoi(argv[++i]);
        else if (a == "--quick") { batchTarget = 1e6; quickRounds = 3; }
        else if (a == "--ops" && i + 1 < argc) ops = std::string(",") + argv[++i] + ",";
        else if (a == "--csv" && i + 1 < argc) csv = std::fopen(argv[++i], "w");
        else { std::printf("usage: %s [--max WORDS] [--ops add,...] [--cpu K] [--quick] [--csv file]\n", argv[0]); return 2; }
    }
    if (cpu < 0) cpu = fullnumerics::Tuning::StrongCore();
#if defined(_WIN32)
    SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS);
    if (cpu >= 0) SetThreadAffinityMask(GetCurrentThread(), 1ull << cpu);
#endif
    if (csv) std::fprintf(csv, "op,words,digits,fullint_ns,mpdec_ns\n");

    mpd_maxcontext(&exact);
    exact.traps = 0;
    std::printf("# libmpdec %s; FullInt C++ %d.%d.%d; core %d\n", mpd_version(), FULLINT_VERSION_MAJOR, FULLINT_VERSION_MINOR, FULLINT_VERSION_PATCH, cpu);
    std::printf("| op        |  words |  digits |    FullInt |   libmpdec | mpd/FI |\n");
    std::printf("|---|---|---|---|---|---|\n");

    const int sizes[] = { 1, 4, 16, 64, 256, 1024, 4096, 10000 };
    for (int n : sizes)
    {
        if (n > maxWords) break;
        FullInt ma = Random(n), mb = Random(n);
        long long D = std::min(ma.GetDecimalDigitCount(), mb.GetDecimalDigitCount());
        FullInt r, t;
        Mpd xa, xb, xr;
        uint32_t st = 0;

        // ---- add, same scale
        if (Want("add"))
        {
            Set(xa, ma, 0); Set(xb, mb, 0);
            fullnumerics::Add(r, ma, mb);
            mpd_qadd(xr.p, xa.p, xb.p, &exact, &st);
            Check("add", n, r, 0, xr);
            Report("add", n, D, Run([&] { fullnumerics::Add(r, ma, mb); }, [&] { mpd_qadd(xr.p, xa.p, xb.p, &exact, &st); }));
        }

        // ---- alignment: a has scale k, b scale 0; b is aligned by 10^k
        struct { const char* name; long long k; } aligns[] = { { "align7", 7 }, { "alignhalf", D / 2 }, { "alignfull", D } };
        for (auto& al : aligns)
        {
            if (!Want(al.name) || al.k < 1) continue;
            int k = (int)al.k;
            Set(xa, ma, -k); Set(xb, mb, 0);
            fullnumerics::MultiplyByPow10(t, mb, k);
            fullnumerics::Add(r, ma, t);
            mpd_qadd(xr.p, xa.p, xb.p, &exact, &st);
            Check(al.name, n, r, -k, xr);
            Report(al.name, n, D, Run([&] { fullnumerics::MultiplyByPow10(t, mb, k); fullnumerics::Add(r, ma, t); },
                                      [&] { mpd_qadd(xr.p, xa.p, xb.p, &exact, &st); }));
        }

        // ---- round: cut k digits, HalfEven (a has exponent 0; the result exponent k)
        struct { const char* name; long long k; } rounds[] = { { "round7", 7 }, { "roundhalf", D / 2 }, { "roundmost", D - 7 } };
        for (auto& rd : rounds)
        {
            if (!Want(rd.name) || rd.k < 1) continue;
            int k = (int)rd.k;
            Set(xa, ma, 0);
            mpd_context_t ctx = exact;
            ctx.round = MPD_ROUND_HALF_EVEN;
            fullnumerics::DivideByPow10(r, ma, k, RoundingMode::HalfEven);
            mpd_qrescale(xr.p, xa.p, k, &ctx, &st);
            Check(rd.name, n, r, k, xr);
            Report(rd.name, n, D, Run([&] { fullnumerics::DivideByPow10(r, ma, k, RoundingMode::HalfEven); },
                                      [&] { mpd_qrescale(xr.p, xa.p, k, &ctx, &st); }));
        }

        // ---- the digit count
        if (Want("digits"))
        {
            Set(xa, ma, 0);
            if (ma.GetDecimalDigitCount() != xa.p->digits) { failures++; std::printf("MISMATCH digits n=%d\n", n); }
            Report("digits", n, D, Run([&] { sink = ma.GetDecimalDigitCount(); }, [&] { sink = xa.p->digits; }));
        }

        // ---- text
        std::string text = ma.ToString();
        if (Want("tostr"))
        {
            Set(xa, ma, 0);
            char* s = mpd_to_sci(xa.p, 0);
            if (text != s) { failures++; std::printf("MISMATCH tostr n=%d\n", n); }
            mpd_free(s);
            Report("tostr", n, D, Run([&] { std::string u = ma.ToString(); sink = (long long)u.size(); },
                                      [&] { char* u = mpd_to_sci(xa.p, 0); sink = (long long)u[0]; mpd_free(u); }));
        }
        if (Want("parse"))
        {
            r = FullInt::Parse(text);
            mpd_qset_string(xr.p, text.c_str(), &exact, &st);
            Check("parse", n, r, 0, xr);
            Report("parse", n, D, Run([&] { r = FullInt::Parse(text); }, [&] { mpd_qset_string(xr.p, text.c_str(), &exact, &st); }));
        }

        // ---- mul, exact
        if (Want("mul"))
        {
            Set(xa, ma, 0); Set(xb, mb, 0);
            fullnumerics::Multiply(r, ma, mb);
            mpd_qmul(xr.p, xa.p, xb.p, &exact, &st);
            Check("mul", n, r, 0, xr);
            Report("mul", n, D, Run([&] { fullnumerics::Multiply(r, ma, mb); }, [&] { mpd_qmul(xr.p, xa.p, xb.p, &exact, &st); }));
        }

        // ---- div to exactly D digits, HalfEven: a * 10^e / b with e chosen (outside the timing)
        //      so that the quotient has D digits; the result exponent is -e
        if (Want("div"))
        {
            Set(xa, ma, 0); Set(xb, mb, 0);
            long long e = D - (ma.GetDecimalDigitCount() - mb.GetDecimalDigitCount()) - 1;
            for (;;)
            {
                fullnumerics::MultiplyByPow10(t, ma, (int)e);
                fullnumerics::Divide(r, t, mb, RoundingMode::Down);
                long long dq = r.GetDecimalDigitCount();
                if (dq == D) break;
                e += dq < D ? 1 : -1;
            }
            int ei = (int)e;
            fullnumerics::MultiplyByPow10(t, ma, ei);
            fullnumerics::Divide(r, t, mb, RoundingMode::HalfEven);
            // (a carry to 10^D would need one digit dropped; the check below would show it)
            mpd_context_t ctx = exact;
            ctx.prec = D;
            ctx.round = MPD_ROUND_HALF_EVEN;
            mpd_qdiv(xr.p, xa.p, xb.p, &ctx, &st);
            Check("div", n, r, -e, xr);
            Report("div", n, D, Run([&] { fullnumerics::MultiplyByPow10(t, ma, ei); fullnumerics::Divide(r, t, mb, RoundingMode::HalfEven); },
                                    [&] { mpd_qdiv(xr.p, xa.p, xb.p, &ctx, &st); }));
        }
    }
    std::printf("# result checks against libmpdec: %d mismatches\n", failures);
    if (csv) std::fclose(csv);
    return failures == 0 ? 0 : 1;
}
