// The C++ vector harness (stage 2, docs/FULLDECIMAL_DESIGN.md §7): reads FullDecimal/vectors/*.txt
// and recomputes every case with libmpdec from C++ - an independent second path besides the Python
// generator (another libmpdec build, the rules of §2.5 / §3 written again here). From stage 4 the
// same reader checks C++ FullDecimal; libmpdec stays as the cross-check.
//
// Line: "<op> <operands...> [params...] <result...>", numbers "<signed mantissa>e<exponent>"
// (exponent = -scale, no sign on zero), modes by FullDecimal's names, "!DivideByZero" for the
// exception. See FullDecimal/tools/README.md.
//
// usage: fulldecimal_vectors_mpdec [vectors directory]   (default: ../vectors next to the sources)
// libmpdec: a test dependency only (BSD); outputs compared, never its code.
extern "C" {
#include <mpdecimal.h>
}

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <map>
#include <sstream>
#include <string>
#include <vector>

namespace {

mpd_context_t exact;   // unbounded precision, traps off

struct Mpd
{
    mpd_t* p = mpd_qnew();
    Mpd() = default;
    Mpd(const Mpd&) = delete;
    Mpd& operator=(const Mpd&) = delete;
    ~Mpd() { mpd_del(p); }
};

bool Parse(Mpd& x, const std::string& s)
{
    uint32_t st = 0;
    mpd_qset_string_exact(x.p, s.c_str(), &st);
    return (st & MPD_Errors) == 0;
}

int Mode(const std::string& m)
{
    if (m == "HalfEven") return MPD_ROUND_HALF_EVEN;
    if (m == "HalfUp") return MPD_ROUND_HALF_UP;
    if (m == "HalfDown") return MPD_ROUND_HALF_DOWN;
    if (m == "Down") return MPD_ROUND_DOWN;
    if (m == "Up") return MPD_ROUND_UP;
    if (m == "Floor") return MPD_ROUND_FLOOR;
    if (m == "Ceiling") return MPD_ROUND_CEILING;
    return -1;
}

mpd_context_t Ctx(long long prec, int mode)
{
    mpd_context_t c = exact;
    c.prec = prec;
    c.round = mode;
    return c;
}

long long Digits(const mpd_t* x) { return mpd_iszero(x) ? 0 : x->digits; }

long long checks, failures, skipped;
std::map<std::string, long long> skippedByOp;

void Fail(const std::string& where, const std::string& line, const std::string& got)
{
    failures++;
    if (failures <= 20) std::printf("%s: %.200s\n  got %.200s\n", where.c_str(), line.c_str(), got.c_str());
}

std::string Show(const mpd_t* x)
{
    char* s = mpd_to_sci(x, 0);
    std::string r = s;
    mpd_free(s);
    return r;
}

// the result against the expected token: same digits and exponent; no sign on zero (D7)
void Expect(const std::string& where, const std::string& line, Mpd& got, const std::string& expected)
{
    checks++;
    if (mpd_iszero(got.p)) mpd_set_positive(got.p);
    Mpd e;
    if (!Parse(e, expected) || mpd_cmp_total(got.p, e.p) != 0) Fail(where, line, Show(got.p));
}

void ExpectText(const std::string& where, const std::string& line, const std::string& got, const std::string& expected)
{
    checks++;
    if (got != expected) Fail(where, line, got);
}

void Skip(const std::string& what)
{
    skipped++;
    skippedByOp[what]++;
}

void Case(const std::string& line, const std::vector<std::string>& f)
{
    const std::string& op = f[0];
    uint32_t st = 0;
    Mpd a, b, r, q;
    auto zeroDivisor = [&](const Mpd& d) { return mpd_iszero(d.p); };

    if (op == "add" || op == "sub" || op == "mul")
    {
        Parse(a, f[1]); Parse(b, f[2]);
        if (op == "add") mpd_qadd(r.p, a.p, b.p, &exact, &st);
        else if (op == "sub") mpd_qsub(r.p, a.p, b.p, &exact, &st);
        else mpd_qmul(r.p, a.p, b.p, &exact, &st);
        Expect(op, line, r, f[3]);
    }
    else if (op == "cmp")
    {
        Parse(a, f[1]); Parse(b, f[2]);
        ExpectText(op, line, std::to_string(mpd_qcmp(a.p, b.p, &st)), f[3]);
    }
    else if (op == "div")   // the default path: prec = max(19, integer digits of the quotient), A1
    {
        Parse(a, f[1]); Parse(b, f[2]);
        if (zeroDivisor(b)) { ExpectText(op, line, "!DivideByZero", f[3]); return; }
        Mpd aa, ab;
        mpd_qabs(aa.p, a.p, &exact, &st);
        mpd_qabs(ab.p, b.p, &exact, &st);
        mpd_qdivint(q.p, aa.p, ab.p, &exact, &st);
        mpd_context_t c = Ctx(std::max(19LL, Digits(q.p)), MPD_ROUND_HALF_EVEN);
        st = 0;
        mpd_qdiv(r.p, a.p, b.p, &c, &st);
        // inexact with a positive exponent: a carry to 10^k, i.e. the quotient rounded to an
        // integer: re-expressed at exponent 0 (never round left of the point)
        if ((st & MPD_Inexact) && r.p->exp > 0) { uint32_t s2 = 0; mpd_qrescale(r.p, r.p, 0, &exact, &s2); }
        Expect(op, line, r, f[3]);
    }
    else if (op == "divd")   // the explicit path: exactly `digits`
    {
        Parse(a, f[1]); Parse(b, f[2]);
        if (zeroDivisor(b)) { ExpectText(op, line, "!DivideByZero", f[5]); return; }
        mpd_context_t c = Ctx(std::stoll(f[3]), Mode(f[4]));
        mpd_qdiv(r.p, a.p, b.p, &c, &st);
        Expect(op, line, r, f[5]);
    }
    else if (op == "round")   // Round(x, decimals, mode): scale = decimals
    {
        Parse(a, f[1]);
        mpd_context_t c = Ctx(exact.prec, Mode(f[3]));
        mpd_qrescale(r.p, a.p, -std::stoll(f[2]), &c, &st);
        Expect(op, line, r, f[4]);
    }
    else if (op == "roundsig")   // to `digits` significant digits, mode
    {
        Parse(a, f[1]);
        mpd_context_t c = Ctx(std::stoll(f[2]), Mode(f[3]));
        mpd_qplus(r.p, a.p, &c, &st);
        Expect(op, line, r, f[4]);
    }
    else if (op == "rem" || op == "divrem")   // the exact integer quotient, truncated
    {
        Parse(a, f[1]); Parse(b, f[2]);
        if (zeroDivisor(b))
        {
            ExpectText(op, line, "!DivideByZero", f[3]);
            return;
        }
        mpd_qdivmod(q.p, r.p, a.p, b.p, &exact, &st);
        if (op == "rem") Expect(op, line, r, f[3]);
        else
        {
            Expect(op + " quotient", line, q, f[3]);
            Expect(op + " remainder", line, r, f[4]);
        }
    }
    else if (op == "sqrt" || op == "exp" || op == "ln" || op == "log10")   // libmpdec's functions: HalfEven only
    {
        if (f[3] != "HalfEven") { Skip(op + " " + f[3]); return; }
        Parse(a, f[1]);
        mpd_context_t c = Ctx(std::stoll(f[2]), MPD_ROUND_HALF_EVEN);
        if (op == "sqrt") mpd_qsqrt(r.p, a.p, &c, &st);
        else if (op == "exp") mpd_qexp(r.p, a.p, &c, &st);
        else if (op == "ln") mpd_qln(r.p, a.p, &c, &st);
        else
        {
            // decimal's exact powers of ten: the integer at exponent 0, rounded to the precision
            mpd_qlog10(r.p, a.p, &c, &st);
        }
        Expect(op, line, r, f[4]);
    }
    else if (op == "root")   // libmpdec has the square root only (half-even, the explicit path)
    {
        if (f[2] != "2" || f[3] == "0" || f[4] != "HalfEven") { Skip(op + " other than an explicit HalfEven square root"); return; }
        Parse(a, f[1]);
        mpd_context_t c = Ctx(std::stoll(f[3]), MPD_ROUND_HALF_EVEN);
        mpd_qsqrt(r.p, a.p, &c, &st);
        Expect(op, line, r, f[5]);
    }
    else if (op == "pow")   // integral exponent >= 0: exact (digits 0) or rounded once by the mode
    {
        long long n = std::stoll(f[2]);
        if (n < 0) { Skip(op + " with a negative exponent"); return; }
        Parse(a, f[1]); Parse(b, f[2]);
        // a zero base: libmpdec gives 0 with exponent 0 (0.000 ** 1 too); FullDecimal keeps
        // n * scale, as repeated multiplication and Java's BigDecimal.pow (design §25)
        if (mpd_iszero(a.p)) { Skip(op + " of zero"); return; }
        mpd_context_t c = f[3] == "0" ? exact : Ctx(std::stoll(f[3]), Mode(f[4]));
        if (n == 0) { ExpectText(op, line, "1e0", f[5]); return; }
        mpd_qpow(r.p, a.p, b.p, &c, &st);
        Expect(op, line, r, f[5]);
    }
    else Skip(op);
}

}  // namespace

int main(int argc, char** argv)
{
    namespace fs = std::filesystem;
    fs::path dir = argc > 1 ? fs::path(argv[1]) : fs::path(FULLDECIMAL_VECTORS_DIR);
    if (!fs::is_directory(dir)) { std::printf("no vectors in %s\n", dir.string().c_str()); return 2; }
    mpd_maxcontext(&exact);
    exact.traps = 0;

    std::vector<fs::path> files;
    for (auto& e : fs::directory_iterator(dir))
        if (e.path().extension() == ".txt") files.push_back(e.path());
    std::sort(files.begin(), files.end());

    for (auto& path : files)
    {
        std::ifstream in(path);
        std::string line;
        while (std::getline(in, line))
        {
            if (!line.empty() && line.back() == '\r') line.pop_back();
            if (line.empty() || line[0] == '#') continue;
            std::vector<std::string> f;
            std::istringstream ss(line);
            for (std::string t; ss >> t;) f.push_back(t);
            Case(line, f);
        }
    }
    std::printf("# libmpdec %s\nvector checks: %lld, failures: %lld, skipped: %lld\n", mpd_version(), checks, failures, skipped);
    for (auto& [k, v] : skippedByOp) std::printf("  skipped %s: %lld (libmpdec's functions round half-even only)\n", k.c_str(), v);
    return failures == 0 ? 0 : 1;
}
