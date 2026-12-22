// C++ FullDecimal tests: the golden vectors of stage 4 (add, sub, mul, cmp; every number token
// also through both ways in and the text round trip, equal cmp pairs also by the hash) and the
// cases of the C# CoreTests (text form, parse rejects, the hash, zero, the scale range).
#include <fullnumerics/FullDecimal.h>

#include <cstdio>
#include <fstream>
#include <functional>
#include <sstream>
#include <string>
#include <vector>

#ifndef FULLDECIMAL_VECTORS_DIR
#error "FULLDECIMAL_VECTORS_DIR: the FullDecimal/vectors directory"
#endif

using fullnumerics::FullDecimal;
using fullnumerics::FullInt;

static long g_checks = 0, g_failures = 0;

static std::string Short(const std::string& s) { return s.size() <= 160 ? s : s.substr(0, 160) + "..."; }

static void Expect(const char* what, const std::string& got, const std::string& expected, const std::string& where)
{
    g_checks++;
    if (got == expected) return;
    g_failures++;
    if (g_failures <= 30) std::printf("FAIL %s: %s: got %s, expected %s\n", what, Short(where).c_str(), Short(got).c_str(), Short(expected).c_str());
}

static void Check(bool ok, const std::string& where) { Expect("check", ok ? "true" : "false", "true", where); }

template <class Ex, class F>
static void Throws(F f, const std::string& where)
{
    try { f(); }
    catch (const Ex&) { g_checks++; return; }
    catch (...) {}
    Expect("throws", "no / other", "the exception", where);
}

// "<signed mantissa>e<exponent>", exponent = -scale
static FullDecimal Num(const std::string& token)
{
    size_t e = token.find('e');
    FullInt m = FullInt::Parse(token.substr(0, e));
    int64_t exponent = std::stoll(token.substr(e + 1));
    return FullDecimal(std::move(m), (int32_t)-exponent);
}

static std::string Show(const FullDecimal& x) { return x.Mantissa().ToString() + "e" + std::to_string(-(int64_t)x.Scale()); }

static void CheckToken(const std::string& token, const std::string& line)
{
    FullDecimal a = Num(token);
    Expect("Parse(token)", Show(FullDecimal::Parse(token)), token, line);
    Expect("Parse(ToString)", Show(FullDecimal::Parse(a.ToString())), token, line);
}

static void RunFile(const std::string& op, const std::function<void(const std::vector<std::string>&, const std::string&)>& check)
{
    std::ifstream in(std::string(FULLDECIMAL_VECTORS_DIR) + "/" + op + ".txt");
    if (!in) { Expect("open", "missing", op + ".txt", op); return; }
    long before = g_checks, failedBefore = g_failures;
    std::string line;
    while (std::getline(in, line))
    {
        if (line.empty() || line[0] == '#') continue;
        std::istringstream ss(line);
        std::vector<std::string> f;
        for (std::string t; ss >> t;) f.push_back(t);
        if (f.empty() || f[0] != op) continue;
        CheckToken(f[1], line);
        CheckToken(f[2], line);
        try { check(f, line); }
        catch (const std::overflow_error&) { Expect(op.c_str(), "!Overflow", f.back(), line); }
        catch (const std::domain_error&) { Expect(op.c_str(), "!DivideByZero", f.back(), line); }
    }
    std::printf("%s: %ld checks, %ld failures\n", op.c_str(), g_checks - before, g_failures - failedBefore);
}

static void Vectors()
{
    RunFile("add", [](auto& f, auto& line) { Expect("add", Show(Num(f[1]) + Num(f[2])), f[3], line); });
    RunFile("sub", [](auto& f, auto& line) { Expect("sub", Show(Num(f[1]) - Num(f[2])), f[3], line); });
    RunFile("mul", [](auto& f, auto& line) { Expect("mul", Show(Num(f[1]) * Num(f[2])), f[3], line); });
    RunFile("add", [](auto& f, auto& line)
    {
        // the in-place forms, the result one of the operands
        FullDecimal a = Num(f[1]), b = Num(f[2]);
        fullnumerics::Add(a, a, b);
        Expect("Add(a, a, b)", Show(a), f[3], line);
        a = Num(f[1]);
        fullnumerics::Add(b, a, b);
        Expect("Add(b, a, b)", Show(b), f[3], line);
    });
    RunFile("cmp", [](auto& f, auto& line)
    {
        FullDecimal a = Num(f[1]), b = Num(f[2]);
        int c = FullDecimal::Compare(a, b);
        Expect("cmp", std::to_string(c), f[3], line);
        Expect("-cmp", std::to_string(-FullDecimal::Compare(b, a)), f[3], line);
        Expect("==", (a == b) ? "1" : "0", f[3] == "0" ? "1" : "0", line);
        if (c == 0) Expect("hash", std::to_string(std::hash<FullDecimal>{}(b)), std::to_string(std::hash<FullDecimal>{}(a)), line);
    });
}

static void Core()
{
    // the text form (the C# CoreTests.TextForm cases)
    struct T { const char* text; const char* ms; const char* back; };
    const T cases[] = {
        {"1.50", "150e-2", "1.50"}, {"-0.003", "-3e-3", "-0.003"}, {"0.00", "0e-2", "0.00"},
        {"12", "12e0", "12"}, {"1E+3", "1e3", "1E+3"}, {"1.20E+4", "120e2", "1.20E+4"},
        {"150e-2", "150e-2", "1.50"}, {"+.5", "5e-1", "0.5"}, {"5.", "5e0", "5"},
        {"  -7  ", "-7e0", "-7"}, {"0e5", "0e5", "0E+5"}, {"1e-30", "1e-30", "1E-30"},
        {"1e-28", "1e-28", "0.0000000000000000000000000001"}, {"15e-31", "15e-31", "1.5E-30"},
        {"0e-28", "0e-28", "0.0000000000000000000000000000"}, {"0e-29", "0e-29", "0E-29"},
        {"123456789012345678901234567890123e-60", "123456789012345678901234567890123e-60", "0.000000000000000000000000000123456789012345678901234567890123"},
        {"-1e-1073741760", "-1e-1073741760", "-1E-1073741760"},
        {"007.10", "710e-2", "7.10"}, {"-1.5E-3", "-15e-4", "-0.0015"}, {"1e+0", "1e0", "1"},
        {"79228162514264337593543950336", "79228162514264337593543950336e0", "79228162514264337593543950336"},
        {"-123456789012345678901234567890.12345", "-12345678901234567890123456789012345e-5", "-123456789012345678901234567890.12345"},
        {"1E+1073741760", "1e1073741760", "1E+1073741760"},
    };
    for (const T& t : cases)
    {
        FullDecimal x = FullDecimal::Parse(t.text);
        Expect("text", Show(x), t.ms, t.text);
        Expect("back", x.ToString(), t.back, t.text);
        Expect("round trip", Show(FullDecimal::Parse(x.ToString())), t.ms, t.text);
    }
    for (const char* bad : {"", " ", "-", "+", ".", "1e", "e5", "1.2.3", "1e+", "--1", "1 2", "0x10", "1,5", "NaN", "Infinity", "1e5.0"})
    {
        FullDecimal r = 5;
        Check(!FullDecimal::TryParse(bad, r) && r.IsZero(), std::string("reject ") + bad);
        Throws<std::invalid_argument>([&] { FullDecimal::Parse(bad); }, std::string("Parse ") + bad);
    }
    for (const char* over : {"1E+2147483648", "1e-1073741761", "1e1073741761", "1e99999999999999999999999", "0.5e-1073741760"})
    {
        FullDecimal r;
        Check(!FullDecimal::TryParse(over, r), std::string("overflow ") + over);
        Throws<std::overflow_error>([&] { FullDecimal::Parse(over); }, std::string("Parse ") + over);
    }

    // zero has no sign, keeps its scale
    FullDecimal z = FullDecimal::Parse("1.50") - FullDecimal::Parse("1.5");
    Expect("zero", z.ToString(), "0.00", "1.50 - 1.5");
    Expect("-zero", (-z).ToString(), "0.00", "-(0.00)");
    Check(!(-z).IsNegative() && (-z).Sign() == 0, "-zero sign");
    Expect("zero product", (FullDecimal::Parse("-0.0") * FullDecimal::Parse("0.00")).ToString(), "0.000", "-0.0 * 0.00");
    Check(FullDecimal() == FullDecimal::Parse("0.000") && FullDecimal().ToString() == "0", "default zero");

    // the scale range
    const int32_t M = FullDecimal::MaxScale;
    Throws<std::overflow_error>([&] { FullDecimal(1, M + 1); }, "scale M+1");
    Throws<std::overflow_error>([&] { FullDecimal(1, -M - 1); }, "scale -M-1");
    Throws<std::overflow_error>([&] { FullDecimal(1, M) * FullDecimal(1, 1); }, "product scale");
    Expect("far zero", Show(FullDecimal(0, -M) + FullDecimal(5, -M)), Show(FullDecimal(5, -M)), "0E+M + 5E+M");

    // the hash: equal values, any scale
    const std::vector<std::vector<const char*>> equal = {
        {"1.5", "1.50", "1.500000000000000000000000000000000000000000000000"},
        {"1", "1.0000000000000000000000000000000000000000000000000000", "1e0", "10e-1"},
        {"-1", "-1.0000000000000000000000000000000000000000000000000000"},
        {"100", "1E+2", "10E+1", "100.000"},
        {"79228162514264337593543950336", "7.9228162514264337593543950336E+28", "79228162514264337593543950336.000"},
        {"-123456789012345678901234567890123456789", "-123456789012345678901234567890123456789.0000000000"},
        {"1e-200", "1.000e-200", "0.1e-199"},
        {"3e300", "30e299", "3000.00e297"},
    };
    for (auto& group : equal)
    {
        FullDecimal first = FullDecimal::Parse(group[0]);
        for (const char* s : group)
        {
            FullDecimal x = FullDecimal::Parse(s);
            Check(x == first, std::string("equal ") + s);
            Check(x.Hash() == first.Hash(), std::string("hash ") + s);
        }
    }

    // accessors
    FullDecimal x = FullDecimal::Parse("-12.300");
    Check(x.Scale() == 3 && x.Sign() == -1 && x.IsNegative() && x.Precision() == 5, "accessors");
    Expect("strip", FullDecimal::Parse("12.300").StripTrailingZeros().ToString(), "12.3", "strip 12.300");
    Expect("strip", FullDecimal::Parse("100").StripTrailingZeros().ToString(), "1E+2", "strip 100");
    Expect("strip", FullDecimal::Parse("0.000").StripTrailingZeros().ToString(), "0", "strip 0.000");
    Expect("strip", FullDecimal::Parse("10000000000000000000000000000000000000000").StripTrailingZeros().ToString(), "1E+40", "strip 1E40");
    Expect("strip", FullDecimal::Parse("-1.23456789012345678901234567890000000000000000").StripTrailingZeros().ToString(),
           "-1.2345678901234567890123456789", "strip long");
    Check(FullDecimal::Compare(FullDecimal::Parse("1e-1073741760"), FullDecimal::Parse("1e1073741760")) == -1, "far compare");
    Check(5 + FullDecimal::Parse("0.5") == FullDecimal::Parse("5.5") && FullDecimal::Parse("2.00") == 2, "mixed");
    Expect("max", Max(FullDecimal::Parse("-1.50"), FullDecimal::Parse("-1.5")).ToString(), "-1.50", "Max");
}

int main()
{
    Core();
    Vectors();
    std::printf("fulldecimal_tests: %ld checks, %ld failures\n", g_checks, g_failures);
    return g_failures == 0 ? 0 : 1;
}
