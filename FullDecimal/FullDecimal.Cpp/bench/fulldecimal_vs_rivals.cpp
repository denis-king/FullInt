// Stage 11 of docs/FULLDECIMAL_DESIGN.md: C++ FullDecimal (the library itself) against libmpdec (the
// engine of Python's decimal, decimal like FullDecimal) and, when built with FULLDECIMAL_WITH_MPFR,
// MPFR (binary, correctly rounded: the speed reference for the functions; its results stay binary,
// the conversion to decimal is not timed). At D significant digits (MPFR: ceil(D·log2 10) bits):
//   mul       a * b, exact, operands of D digits      div     a / b to D digits
//   sqrt exp ln log10 pow(x, 2.5) sin atan           to D digits, x = 1.2345678901234567890123,
//                                                    0.7 for sin and atan (libmpdec has no trig)
//   tostr     the text of a D-digit value             parse   back from text
// Before timing every function result is compared with libmpdec's and MPFR's (MPFR with 64 more
// bits, printed to D digits half even): the same D digits. Each cell: batches of about 3 ms, the minimum over rounds, the libraries
// interleaved.
//
// usage: fulldecimal_bench_rivals [--digits 19,100,1000,10000] [--ops exp,ln,...] [--cpu K] [--quick] [--csv file]
// The rivals are benchmark / reference dependencies only: outputs compared, never their code.
#include <fullnumerics/FullDecimal.h>
#include <fullnumerics/Tuning.h>

extern "C" {
#include <mpdecimal.h>
}
#if defined(FULLDECIMAL_WITH_MPFR)
#include <gmp.h>
#include <mpfr.h>
#endif

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <functional>
#include <sstream>
#include <string>
#include <vector>

#if defined(_WIN32)
#define NOMINMAX
#include <windows.h>
#endif

using fullnumerics::FullDecimal;
using fullnumerics::RoundingMode;

namespace {

double batchTarget = 3e6;   // ns
int rounds = 7;
std::string ops;
FILE* csv = nullptr;
volatile size_t sink;

bool Wanted(const char* op) { return ops.empty() || ops.find(std::string(",") + op + ",") != std::string::npos; }

double NowNs() { return (double)std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count(); }

// the minimum ns per call of each function, interleaved rounds
std::vector<double> Time(const std::vector<std::function<void()>>& fs)
{
    std::vector<long> n(fs.size());
    for (size_t i = 0; i < fs.size(); i++)
    {
        fs[i]();   // warm
        long k = 1;
        while (true)
        {
            double t0 = NowNs();
            for (long j = 0; j < k; j++) fs[i]();
            double t = NowNs() - t0;
            if (t >= batchTarget / 4 || k > (1L << 28)) { n[i] = std::max(1L, (long)(k * batchTarget / std::max(t, 1.0))); break; }
            k *= 4;
        }
    }
    std::vector<double> best(fs.size(), 1e300);
    for (int r = 0; r < rounds; r++)
        for (size_t i = 0; i < fs.size(); i++)
        {
            double t0 = NowNs();
            for (long j = 0; j < n[i]; j++) fs[i]();
            best[i] = std::min(best[i], (NowNs() - t0) / n[i]);
        }
    return best;
}

std::string Show(double ns)
{
    char b[32];
    if (ns < 1e3) std::snprintf(b, sizeof b, "%.0f ns", ns);
    else if (ns < 1e6) std::snprintf(b, sizeof b, "%.2f us", ns / 1e3);
    else std::snprintf(b, sizeof b, "%.2f ms", ns / 1e6);
    return b;
}

std::string Ratio(double rival, double fd)
{
    if (rival <= 0) return "";
    char b[32];
    std::snprintf(b, sizeof b, "%.2f", rival / fd);
    return b;
}

uint64_t state = 12345;
uint64_t Next()   // splitmix64
{
    uint64_t z = (state += 0x9E3779B97F4A7C15ull);
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ull;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBull;
    return z ^ (z >> 31);
}

std::string RandomDigits(int digits)
{
    std::string s;
    s += (char)('1' + Next() % 9);
    for (int i = 1; i < digits; i++) s += (char)('0' + Next() % 10);
    return s;
}

// "d1.d2d3...E+e" or plain: the significant digits of a FullDecimal / libmpdec text
std::string Significant(const std::string& text)
{
    std::string d;
    bool exp = false;
    for (char c : text)
    {
        if (c == 'E' || c == 'e') exp = true;
        if (!exp && c >= '0' && c <= '9') d += c;
    }
    size_t z = d.find_first_not_of('0');
    return z == std::string::npos ? "0" : d.substr(z);
}

mpd_context_t exact, ctx;
long failures = 0;

struct Mpd
{
    mpd_t* p;
    Mpd() : p(mpd_qnew()) {}
    explicit Mpd(const std::string& s) : p(mpd_qnew())
    {
        uint32_t st = 0;
        mpd_qset_string(p, s.c_str(), &exact, &st);
    }
    ~Mpd() { mpd_del(p); }
    Mpd(const Mpd&) = delete;
    Mpd& operator=(const Mpd&) = delete;
    std::string Text() const
    {
        char* s = mpd_to_sci(p, 1);
        std::string r = s;
        mpd_free(s);
        return r;
    }
};

void Row(const char* op, int digits, double fd, double mpd, double mpfr)
{
    std::printf("| %-6s | %6d | %10s | %10s | %6s | %10s | %6s |\n", op, digits, Show(fd).c_str(),
                mpd > 0 ? Show(mpd).c_str() : "", Ratio(mpd, fd).c_str(), mpfr > 0 ? Show(mpfr).c_str() : "", Ratio(mpfr, fd).c_str());
    std::fflush(stdout);
    if (csv) std::fprintf(csv, "%s,%d,%.1f,%.1f,%.1f\n", op, digits, fd, mpd, mpfr);
}

void Check(const char* op, int digits, const std::string& fd, const std::string& rival, size_t compare)
{
    std::string a = Significant(fd).substr(0, compare), b = Significant(rival).substr(0, compare);
    if (a != b)
    {
        failures++;
        size_t at = 0;
        while (at < a.size() && at < b.size() && a[at] == b[at]) at++;
        size_t from = at > 20 ? at - 20 : 0;
        std::printf("# MISMATCH %s at %d digits, digit %zu: FullDecimal ...%s, rival ...%s\n", op, digits, at + 1,
                    a.substr(from, 40).c_str(), b.substr(from, 40).c_str());
    }
}

#if defined(FULLDECIMAL_WITH_MPFR)
std::string MpfrDigits(mpfr_t v, int digits)
{
    mpfr_exp_t e;
    char* s = mpfr_get_str(nullptr, &e, 10, (size_t)digits, v, MPFR_RNDN);
    std::string r = s;
    mpfr_free_str(s);
    return r;
}
#endif

void RunDigits(int digits)
{
    const RoundingMode he = RoundingMode::HalfEven;
    mpd_qsetprec(&ctx, digits);
    FullDecimal a(fullnumerics::FullInt::Parse(RandomDigits(digits)), digits / 2), b(fullnumerics::FullInt::Parse(RandomDigits(digits)), digits / 2);
    FullDecimal x = FullDecimal::Parse("1.2345678901234567890123"), y = FullDecimal::Parse("2.5"), t = FullDecimal::Parse("0.7");
    Mpd ma(a.ToString()), mb(b.ToString()), mx(x.ToString()), my(y.ToString()), mt(t.ToString()), mr;
    uint32_t st = 0;
#if defined(FULLDECIMAL_WITH_MPFR)
    mpfr_prec_t bits = (mpfr_prec_t)std::ceil(digits * 3.3219280948873623) + 1;
    mpfr_t fa, fb, fx, fy, ft, fr;
    mpfr_inits2(bits, fa, fb, fx, fy, ft, fr, (mpfr_ptr)0);
    mpfr_set_str(fa, a.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(fb, b.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(fx, x.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(fy, y.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(ft, t.ToString().c_str(), 10, MPFR_RNDN);
    // the check: 64 bits more, then D digits half even (a near tie at digit D aside, as FullDecimal rounds)
    mpfr_t hx, hy, ht, hr;
    mpfr_inits2(bits + 64, hx, hy, ht, hr, (mpfr_ptr)0);
    mpfr_set_str(hx, x.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(hy, y.ToString().c_str(), 10, MPFR_RNDN);
    mpfr_set_str(ht, t.ToString().c_str(), 10, MPFR_RNDN);
    std::vector<std::function<void()>> high = {
        nullptr, nullptr,
        [&] { mpfr_sqrt(hr, hx, MPFR_RNDN); }, [&] { mpfr_exp(hr, hx, MPFR_RNDN); }, [&] { mpfr_log(hr, hx, MPFR_RNDN); },
        [&] { mpfr_log10(hr, hx, MPFR_RNDN); }, [&] { mpfr_pow(hr, hx, hy, MPFR_RNDN); }, [&] { mpfr_sin(hr, ht, MPFR_RNDN); },
        [&] { mpfr_atan(hr, ht, MPFR_RNDN); }};
#endif
    FullDecimal r;
    struct Op
    {
        const char* name;
        std::function<FullDecimal()> fd;
        std::function<void()> mpd;    // empty: libmpdec has none
        std::function<void()> mpfr;   // empty: not built or none
    };
    std::vector<Op> list = {
        {"mul", [&] { return a * b; }, [&] { mpd_qmul(mr.p, ma.p, mb.p, &exact, &st); }, nullptr},
        {"div", [&] { return Divide(a, b, digits, he); }, [&] { mpd_qdiv(mr.p, ma.p, mb.p, &ctx, &st); }, nullptr},
        {"sqrt", [&] { return Sqrt(x, digits, he); }, [&] { mpd_qsqrt(mr.p, mx.p, &ctx, &st); }, nullptr},
        {"exp", [&] { return Exp(x, digits, he); }, [&] { mpd_qexp(mr.p, mx.p, &ctx, &st); }, nullptr},
        {"ln", [&] { return Log(x, digits, he); }, [&] { mpd_qln(mr.p, mx.p, &ctx, &st); }, nullptr},
        {"log10", [&] { return Log10(x, digits, he); }, [&] { mpd_qlog10(mr.p, mx.p, &ctx, &st); }, nullptr},
        {"pow", [&] { return Pow(x, y, digits, he); }, [&] { mpd_qpow(mr.p, mx.p, my.p, &ctx, &st); }, nullptr},
        {"sin", [&] { return Sin(t, digits, he); }, nullptr, nullptr},
        {"atan", [&] { return Atan(t, digits, he); }, nullptr, nullptr},
    };
#if defined(FULLDECIMAL_WITH_MPFR)
    list[0].mpfr = [&] { mpfr_mul(fr, fa, fb, MPFR_RNDN); };
    list[1].mpfr = [&] { mpfr_div(fr, fa, fb, MPFR_RNDN); };
    list[2].mpfr = [&] { mpfr_sqrt(fr, fx, MPFR_RNDN); };
    list[3].mpfr = [&] { mpfr_exp(fr, fx, MPFR_RNDN); };
    list[4].mpfr = [&] { mpfr_log(fr, fx, MPFR_RNDN); };
    list[5].mpfr = [&] { mpfr_log10(fr, fx, MPFR_RNDN); };
    list[6].mpfr = [&] { mpfr_pow(fr, fx, fy, MPFR_RNDN); };
    list[7].mpfr = [&] { mpfr_sin(fr, ft, MPFR_RNDN); };
    list[8].mpfr = [&] { mpfr_atan(fr, ft, MPFR_RNDN); };
#endif
    for (size_t oi = 0; oi < list.size(); oi++)
    {
        auto& op = list[oi];
        if (!Wanted(op.name)) continue;
        // the results first: libmpdec exactly (same digits; mul and div too), MPFR the first D − 2 digits
        std::string fdText = op.fd().ToString();
        if (op.mpd)
        {
            op.mpd();
            Check(op.name, digits, fdText, mr.Text(), (size_t)digits);
        }
#if defined(FULLDECIMAL_WITH_MPFR)
        if (high[oi])
        {
            high[oi]();
            Check(op.name, digits, fdText, MpfrDigits(hr, digits), (size_t)digits);
        }
#endif
        std::vector<std::function<void()>> fs = {[&] { r = op.fd(); sink = (size_t)r.Scale(); }};
        if (op.mpd) fs.push_back(op.mpd);
        if (op.mpfr) fs.push_back(op.mpfr);
        auto ts = Time(fs);
        size_t k = 1;
        double tm = op.mpd ? ts[k++] : 0, tf = op.mpfr ? ts[k++] : 0;
        Row(op.name, digits, ts[0], tm, tf);
    }
    if (Wanted("tostr"))
    {
        std::string s;
        auto ts = Time({[&] { s = a.ToString(); sink = s.size(); }, [&] { char* c = mpd_to_sci(ma.p, 1); sink = c[0]; mpd_free(c); }});
        Row("tostr", digits, ts[0], ts[1], 0);
    }
    if (Wanted("parse"))
    {
        std::string text = a.ToString();
        auto ts = Time({[&] { r = FullDecimal::Parse(text); sink = (size_t)r.Scale(); }, [&] { mpd_qset_string(mr.p, text.c_str(), &exact, &st); }});
        Row("parse", digits, ts[0], ts[1], 0);
    }
#if defined(FULLDECIMAL_WITH_MPFR)
    mpfr_clears(fa, fb, fx, fy, ft, fr, hx, hy, ht, hr, (mpfr_ptr)0);
#endif
}

}  // namespace

int main(int argc, char** argv)
{
    std::vector<int> sizes = {19, 100, 1000, 10000};
    int cpu = -1;
    for (int i = 1; i < argc; i++)
    {
        std::string arg = argv[i];
        if (arg == "--digits" && i + 1 < argc)
        {
            sizes.clear();
            std::stringstream ss(argv[++i]);
            for (std::string part; std::getline(ss, part, ',');) sizes.push_back(std::atoi(part.c_str()));
        }
        else if (arg == "--cpu" && i + 1 < argc) cpu = std::atoi(argv[++i]);
        else if (arg == "--quick") { batchTarget = 1e6; rounds = 3; }
        else if (arg == "--ops" && i + 1 < argc) ops = std::string(",") + argv[++i] + ",";
        else if (arg == "--csv" && i + 1 < argc) csv = std::fopen(argv[++i], "w");
        else { std::printf("usage: %s [--digits 19,100,...] [--ops exp,ln,...] [--cpu K] [--quick] [--csv file]\n", argv[0]); return 2; }
    }
    if (cpu < 0) cpu = fullnumerics::Tuning::StrongCore();
#if defined(_WIN32)
    SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS);
    if (cpu >= 0) SetThreadAffinityMask(GetCurrentThread(), 1ull << cpu);
#endif
    mpd_maxcontext(&exact);
    exact.traps = 0;
    mpd_maxcontext(&ctx);
    ctx.traps = 0;
    ctx.round = MPD_ROUND_HALF_EVEN;
    if (csv) std::fprintf(csv, "op,digits,fulldecimal_ns,mpdec_ns,mpfr_ns\n");
#if defined(FULLDECIMAL_WITH_MPFR)
    std::printf("# FullDecimal C++ %d.%d.%d; libmpdec %s; MPFR %s (GMP %s); core %d\n", FULLDECIMAL_VERSION_MAJOR, FULLDECIMAL_VERSION_MINOR, FULLDECIMAL_VERSION_PATCH, mpd_version(), mpfr_get_version(), gmp_version, cpu);
#else
    std::printf("# FullDecimal C++ %d.%d.%d; libmpdec %s; MPFR not built (FULLDECIMAL_WITH_MPFR); core %d\n", FULLDECIMAL_VERSION_MAJOR, FULLDECIMAL_VERSION_MINOR, FULLDECIMAL_VERSION_PATCH, mpd_version(), cpu);
#endif
    std::printf("| op     | digits | FullDecimal |   libmpdec | mpd/FD |       MPFR | MPFR/FD |\n");
    std::printf("|---|---|---|---|---|---|---|\n");
    for (int d : sizes) RunDigits(d);
    if (csv) std::fclose(csv);
    if (failures) std::printf("# %ld MISMATCHES\n", failures);
    return failures ? 1 : 0;
}
