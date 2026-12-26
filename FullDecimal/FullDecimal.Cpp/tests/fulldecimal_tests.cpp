// C++ FullDecimal tests: the golden vectors of stages 4 and 6 (add, sub, mul, cmp, round, roundsig,
// rem, divrem), 7 (div, divd), 9a (sqrt, root, pow) and 9b (exp, ln, log10, log2, logb, powf); every number token
// also through both ways in and the text round trip, equal cmp pairs also by the hash) and the
// cases of the C# CoreTests (text form, parse rejects, the hash, zero, the scale range).
#include <fullnumerics/FullDecimal.h>

#include <bit>
#include <chrono>
#include <charconv>
#include <cmath>
#include <cstdio>
#include <random>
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
namespace fullnumerics::detail {
FullInt PiFixedChudnovsky(int64_t bits);
FullInt PiFixedMachin(int64_t bits);
FullDecimal ExpByPath(const FullDecimal& x, int32_t digits, fullnumerics::RoundingMode mode, int burst);
FullDecimal LogByPath(const FullDecimal& x, int32_t digits, fullnumerics::RoundingMode mode, int newton);
void SetTrigPath(int path);
void SetGuardOff(bool off);
}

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

static void RunFile(const std::string& op, const std::function<void(const std::vector<std::string>&, const std::string&)>& check, int numbers = 2)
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
        for (int i = 1; i <= numbers; i++) CheckToken(f[i], line);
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

static fullnumerics::RoundingMode Mode(const std::string& name)
{
    using fullnumerics::RoundingMode;
    static const char* names[] = {"HalfEven", "HalfUp", "HalfDown", "Down", "Up", "Floor", "Ceiling"};
    for (int i = 0; i < 7; i++)
        if (name == names[i]) return (RoundingMode)i;
    throw std::invalid_argument("mode " + name);
}

static void Vectors6()
{
    using fullnumerics::RoundingMode;
    RunFile("round", [](auto& f, auto& line)
    {
        FullDecimal x = Num(f[1]);
        int32_t decimals = std::stoi(f[2]);
        RoundingMode mode = Mode(f[3]);
        Expect("round", Show(fullnumerics::Round(x, decimals, mode)), f[4], line);
        if (decimals == 0 && mode == RoundingMode::Down) Expect("Truncate", Show(fullnumerics::Truncate(x)), f[4], line);
        if (decimals == 0 && mode == RoundingMode::Floor) Expect("Floor", Show(fullnumerics::Floor(x)), f[4], line);
        if (decimals == 0 && mode == RoundingMode::Ceiling) Expect("Ceiling", Show(fullnumerics::Ceiling(x)), f[4], line);
    }, 1);
    RunFile("roundsig", [](auto& f, auto& line)
    {
        Expect("roundsig", Show(fullnumerics::RoundToPrecision(Num(f[1]), std::stoi(f[2]), Mode(f[3]))), f[4], line);
    }, 1);
    RunFile("rem", [](auto& f, auto& line)
    {
        std::string got;
        try { got = Show(Num(f[1]) % Num(f[2])); } catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("%", got, f[3], line);
    });
    RunFile("divrem", [](auto& f, auto& line)
    {
        std::string got;
        try
        {
            FullDecimal r;
            FullDecimal q = fullnumerics::DivRem(Num(f[1]), Num(f[2]), r);
            got = Show(q) + " " + Show(r);
        }
        catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("DivRem", got, f[3] == "!DivideByZero" ? f[3] : f[3] + " " + f[4], line);
    });
}

static void Vectors7()
{
    RunFile("div", [](auto& f, auto& line)
    {
        std::string got;
        try { got = Show(Num(f[1]) / Num(f[2])); } catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("/", got, f[3], line);
    });
    RunFile("divd", [](auto& f, auto& line)
    {
        std::string got;
        try { got = Show(fullnumerics::Divide(Num(f[1]), Num(f[2]), std::stoi(f[3]), Mode(f[4]))); }
        catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("Divide(digits)", got, f[5], line);
    });
}

static FullDecimal RandomValue(std::mt19937_64& rnd, int maxDigits, int minScale, int maxScale)
{
    std::string digits(1, (char)('1' + rnd() % 9));
    int n = (int)(rnd() % (uint64_t)maxDigits);
    for (int j = 0; j < n; j++) digits += (char)('0' + rnd() % 10);
    FullDecimal x(FullInt::Parse(digits), minScale + (int32_t)(rnd() % (uint64_t)(maxScale - minScale + 1)));
    return rnd() % 2 ? -x : x;
}

static void Division()
{
    using fullnumerics::RoundingMode;
    std::mt19937_64 rnd(7);
    const FullDecimal one = 1, oneZero = FullDecimal::Parse("1.0");
    for (int i = 0; i < 20000; i++)
    {
        FullDecimal x = fullnumerics::Round(RandomValue(rnd, 60, -5, 0), 0);
        Check(Show(x / one) == Show(x) && x / oneZero == x, "x / 1 " + x.ToString());
        FullDecimal y = RandomValue(rnd, 19, 0, 10);
        Check(Show(y / one) == Show(y), "y / 1 " + y.ToString());
    }
    const RoundingMode modes[] = {RoundingMode::HalfEven, RoundingMode::HalfUp, RoundingMode::HalfDown, RoundingMode::Down,
                                  RoundingMode::Up, RoundingMode::Floor, RoundingMode::Ceiling};
    for (int i = 0; i < 30000; i++)
    {
        FullDecimal a = RandomValue(rnd, 30, -20, 30), b = RandomValue(rnd, 30, -20, 30);
        if (i % 3 == 0) b = RandomValue(rnd, 12, 200, 400);
        if (i % 7 == 0) a = FullDecimal(MultiplyByPow10(FullInt(1), (int)(rnd() % 30)), (int32_t)(rnd() % 10) - 5);
        int32_t digits = 1 + (int32_t)(rnd() % 39);
        RoundingMode mode = modes[rnd() % 7];
        Expect("Add", Show(fullnumerics::Add(a, b, digits, mode)), Show(fullnumerics::RoundToPrecision(a + b, digits, mode)), a.ToString() + " + " + b.ToString());
        Expect("Subtract", Show(fullnumerics::Subtract(a, b, digits, mode)), Show(fullnumerics::RoundToPrecision(a - b, digits, mode)), a.ToString() + " - " + b.ToString());
        Expect("Multiply", Show(fullnumerics::Multiply(a, b, digits, mode)), Show(fullnumerics::RoundToPrecision(a * b, digits, mode)), a.ToString() + " * " + b.ToString());
    }
    Expect("far add", fullnumerics::Add(FullDecimal::Parse("1E+1000000"), FullDecimal::Parse("1E-1000000"), 10, RoundingMode::Up).ToString(), "1.000000001E+1000000", "far add");
    Expect("far sub", fullnumerics::Subtract(FullDecimal::Parse("1E+1000000"), FullDecimal::Parse("1E-1000000"), 10, RoundingMode::Down).ToString(), "9.999999999E+999999", "far sub");
    Throws<std::overflow_error>([] { (void)(FullDecimal::Parse("1E+1073741760") + FullDecimal(1)); }, "resource +");
    Throws<std::overflow_error>([] { (void)(FullDecimal::Parse("1E+1073741760") / FullDecimal(3)); }, "resource /");
    Throws<std::overflow_error>([] { (void)fullnumerics::Round(FullDecimal(1), FullDecimal::MaxScale); }, "resource Round");
    Throws<std::overflow_error>([] { (void)static_cast<FullInt>(FullDecimal::Parse("1E+1000000000")); }, "resource FullInt");
    Throws<std::overflow_error>([] { (void)fullnumerics::Divide(FullDecimal(1), FullDecimal(3), 1000000001); }, "resource digits");
    Expect("bounded", fullnumerics::Divide(FullDecimal::Parse("1E+1073741760"), FullDecimal(3), 2).ToString(), "3.3E+1073741759", "Divide 2 digits");
    Expect("1/3", (FullDecimal(1) / FullDecimal(3)).ToString(), "0.3333333333333333333", "1/3");
    Expect("6.0/2", (FullDecimal::Parse("6.0") / FullDecimal(2)).ToString(), "3.0", "6.0/2");
    Expect("1000/3 2", fullnumerics::Divide(FullDecimal(1000), FullDecimal(3), 2).ToString(), "3.3E+2", "1000/3");
    Throws<std::domain_error>([] { (void)(FullDecimal(1) / FullDecimal(0)); }, "/ 0");
}

static std::string D(double d)
{
    char buf[64];
    auto r = std::to_chars(buf, buf + sizeof buf, d);
    return std::string(buf, r.ptr);
}

static void Conversions()
{
    std::mt19937_64 rnd(622);
    const FullDecimal half = FullDecimal::Parse("0.5");
    // midpoints between neighbouring doubles tie to even; just off them the nearer one
    for (int i = 0; i < 20000; i++)
    {
        uint64_t bits = rnd() & 0x7FFFFFFFFFFFFFFFull;
        if (i % 4 == 0) bits &= (1ull << 30) - 1;
        if (i % 4 == 1) bits = 0x7FEFFFFFFFFFFFFFull - (rnd() % 1000);
        double a = std::bit_cast<double>(bits);
        if (!std::isfinite(a)) continue;
        double b = std::bit_cast<double>(bits + 1);
        if (!std::isfinite(b)) continue;
        FullDecimal ea = FullDecimal::FromDoubleExact(a), eb = FullDecimal::FromDoubleExact(b);
        Check((double)ea == a && (double)eb == b, "exact " + D(a));
        FullDecimal mid = (ea + eb) * half;
        double even = (bits & 1) == 0 ? a : b;
        Check((double)mid == even, "midpoint " + D(a));
        Check((double)(-mid) == -even, "negative midpoint " + D(a));
        FullDecimal tiny(1, std::max(ea.Scale(), eb.Scale()) + 5);
        Check((double)(mid + tiny) == b && (double)(mid - tiny) == a, "off midpoint " + D(a));
        Check((double)FullDecimal::FromDouble(a) == a, "shortest round trip " + D(a));
    }
    for (int i = 0; i < 20000; i++)
    {
        uint32_t bits = (uint32_t)(rnd() % 0x7F7FFFFFu);
        if (i % 4 == 0) bits &= (1u << 23) - 1;
        float a = std::bit_cast<float>(bits), b = std::bit_cast<float>(bits + 1);
        FullDecimal ea = FullDecimal::FromDoubleExact(a), eb = FullDecimal::FromDoubleExact(b);
        FullDecimal mid = (ea + eb) * half;
        Check((float)mid == ((bits & 1) == 0 ? a : b), "float midpoint");
        FullDecimal tiny(1, std::max(ea.Scale(), eb.Scale()) + 5);
        Check((float)(mid + tiny) == b && (float)(mid - tiny) == a && (float)ea == a, "float off midpoint");
        Check((float)FullDecimal::FromFloat(a) == a, "float shortest round trip");
    }
    // against the correctly rounded parser of the standard library, on the text of the value
    for (int i = 0; i < 50000; i++)
    {
        std::string digits(1, (char)('1' + rnd() % 9));
        int n = (int)(rnd() % 45);
        for (int j = 0; j < n; j++) digits += (char)('0' + rnd() % 10);
        int32_t scale = (int32_t)(rnd() % 4 == 0 ? (int)(rnd() % 60) - 30 : rnd() % 4 == 1 ? 280 + (int)(rnd() % 100)
                                 : rnd() % 4 == 2 ? -(250 + (int)(rnd() % 80)) : 1050 + (int)(rnd() % 70));
        FullDecimal x(FullInt::Parse(digits), scale);
        std::string text = x.ToString();
        double d = 0;
        float fl = 0;
        auto r1 = std::from_chars(text.data(), text.data() + text.size(), d);
        auto r2 = std::from_chars(text.data(), text.data() + text.size(), fl);
        if (r1.ec == std::errc::result_out_of_range) d = text.find("E-") != std::string::npos ? 0.0 : HUGE_VAL;
        if (r2.ec == std::errc::result_out_of_range) fl = text.find("E-") != std::string::npos ? 0.0f : HUGE_VALF;
        Check((double)x == d, "double " + text);
        Check((float)x == fl, "float " + text);
    }
    Expect("0.1", FullDecimal::FromDouble(0.1).ToString(), "0.1", "FromDouble");
    Expect("0.1f", FullDecimal::FromFloat(0.1f).ToString(), "0.1", "FromFloat");
    Expect("exact 0.1", FullDecimal::FromDoubleExact(0.1).ToString(), "0.1000000000000000055511151231257827021181583404541015625", "FromDoubleExact");
    Expect("1e20", FullDecimal::FromDouble(1e20).ToString(), "1E+20", "FromDouble 1e20");
    Expect("2^70", FullDecimal::FromDouble(std::ldexp(1.0, 70)).ToString(), "1.1805916207174113E+21", "FromDouble 2^70");
    Expect("1e16", FullDecimal::FromDouble(1e16).ToString(), "10000000000000000", "FromDouble 1e16");
    Expect("100", FullDecimal::FromDouble(100.0).ToString(), "100", "FromDouble 100");
    Expect("123456789f", FullDecimal::FromFloat(123456789.0f).ToString(), "123456790", "FromFloat");
    Expect("1e9f", FullDecimal::FromFloat(1e9f).ToString(), "1E+9", "FromFloat 1e9");
    Expect("1/3f", FullDecimal::FromFloat(1.0f / 3).ToString(), "0.33333334", "FromFloat 1/3");
    Check((double)FullDecimal::Parse("1e400") == HUGE_VAL && (double)FullDecimal::Parse("1e-400") == 0.0, "range ends");
    Throws<std::overflow_error>([] { FullDecimal::FromDouble(NAN); }, "NaN");
    // to the integers, truncated
    Check((int64_t)FullDecimal::Parse("-1.99") == -1 && (int64_t)FullDecimal::Parse("1E+3") == 1000, "to int64");
    Check((int)FullDecimal::Parse("9e-1073741760") == 0, "tiny to int");
    Throws<std::overflow_error>([] { (void)(uint8_t)FullDecimal::Parse("256.5"); }, "to uint8");
    Expect("FullInt", static_cast<FullInt>(FullDecimal::Parse("-123456789012345678901234567890.9")).ToString(), "-123456789012345678901234567890", "to FullInt");
    // far scales stay cheap
    Expect("far %", Show(FullDecimal::Parse("1e-1073741760") % FullDecimal(3)), "1e-1073741760", "far %");
    Expect("far ceiling", Show(fullnumerics::Ceiling(FullDecimal::Parse("1e-1073741760"))), "1e0", "far ceiling");
    Expect("round -2", fullnumerics::Round(FullDecimal::Parse("1234"), -2).ToString(), "1.2E+3", "Round(1234, -2)");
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

static void Vectors9a()
{
    RunFile("sqrt", [](auto& f, auto& line)
    {
        FullDecimal x = Num(f[1]);
        int digits = std::stoi(f[2]);
        Expect("Sqrt(digits)", Show(fullnumerics::Sqrt(x, digits, Mode(f[3]))), f[4], line);
        Expect("RootN(2, digits)", Show(fullnumerics::RootN(x, 2, digits, Mode(f[3]))), f[4], line);
    }, 1);
    RunFile("root", [](auto& f, auto& line)
    {
        FullDecimal x = Num(f[1]);
        int n = std::stoi(f[2]), digits = std::stoi(f[3]);
        if (digits == 0)
        {
            Expect("RootN", Show(fullnumerics::RootN(x, n)), f[5], line);
            if (n == 2) Expect("Sqrt", Show(fullnumerics::Sqrt(x)), f[5], line);
            if (n == 3) Expect("Cbrt", Show(fullnumerics::Cbrt(x)), f[5], line);
            return;
        }
        Expect("RootN(digits)", Show(fullnumerics::RootN(x, n, digits, Mode(f[4]))), f[5], line);
        if (n == 3) Expect("Cbrt(digits)", Show(fullnumerics::Cbrt(x, digits, Mode(f[4]))), f[5], line);
    }, 1);
    RunFile("pow", [](auto& f, auto& line)
    {
        FullDecimal x = Num(f[1]);
        int n = std::stoi(f[2]), digits = std::stoi(f[3]);
        std::string got;
        try { got = Show(digits == 0 ? fullnumerics::Pow(x, n) : fullnumerics::Pow(x, n, digits, Mode(f[4]))); }
        catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("Pow", got, f[5], line);
    }, 1);
}

static void Roots()
{
    std::mt19937_64 rnd(9001);
    for (int i = 0; i < 3000; i++)
    {
        FullDecimal x = RandomValue(rnd, i < 2000 ? 25 : 120, -20, 59);
        Check(fullnumerics::Sqrt(x * x) == Abs(x), "Sqrt(x*x) " + x.ToString());
        Check(fullnumerics::Cbrt(x * x * x) == x, "Cbrt(x^3) " + x.ToString());
        Check(fullnumerics::RootN(fullnumerics::Pow(x, 4), 4) == Abs(x), "RootN(x^4, 4) " + x.ToString());
        Check(fullnumerics::RootN(x, 1) == x, "RootN(x, 1) " + x.ToString());
    }
    Expect("Sqrt(2)", fullnumerics::Sqrt(FullDecimal(2)).ToString(), "1.414213562373095049", "Sqrt(2)");
    Expect("Cbrt(-8)", fullnumerics::Cbrt(FullDecimal(-8)).ToString(), "-2", "Cbrt(-8)");
    Expect("Sqrt(2.2500)", fullnumerics::Sqrt(FullDecimal::Parse("2.2500")).ToString(), "1.50", "Sqrt(2.2500)");
    Expect("Sqrt(100E+998)", fullnumerics::Sqrt(FullDecimal(FullInt(100), -998)).ToString(), "1.0E+500", "Sqrt(100E+998)");
    FullDecimal huge(FullInt(9), -(FullDecimal::MaxScale - 2));
    Expect("Sqrt(huge)", fullnumerics::Sqrt(huge).ToString(), "3E+536870879", "Sqrt(9E+(MaxScale-2))");
    Check(fullnumerics::Sqrt(FullDecimal(FullInt(2), -1000)).Precision() == 501, "Sqrt(2E+1000): all integer digits");
    Expect("Pow(1.50, 2)", fullnumerics::Pow(FullDecimal::Parse("1.50"), 2).ToString(), "2.2500", "Pow");
    Expect("Pow(2, -2)", fullnumerics::Pow(FullDecimal(2), -2).ToString(), "0.25", "Pow");
    Expect("Pow(3, -1, 2, Ceiling)", fullnumerics::Pow(FullDecimal(3), -1, 2, fullnumerics::RoundingMode::Ceiling).ToString(), "0.34", "Pow");
    Check(fullnumerics::Pow(FullDecimal(-1), INT32_MAX) == FullDecimal(-1) && fullnumerics::Pow(FullDecimal(1), INT32_MIN) == FullDecimal(1), "Pow(+-1)");
    Throws<std::out_of_range>([] { fullnumerics::Sqrt(FullDecimal(-1)); }, "Sqrt(-1)");
    Throws<std::out_of_range>([] { fullnumerics::RootN(FullDecimal(-16), 4); }, "RootN(-16, 4)");
    Throws<std::out_of_range>([] { fullnumerics::RootN(FullDecimal(16), 0); }, "RootN(16, 0)");
    Throws<std::out_of_range>([] { fullnumerics::Sqrt(FullDecimal(2), 0); }, "Sqrt(2, 0)");
    Throws<std::domain_error>([] { fullnumerics::Pow(FullDecimal(), -1); }, "Pow(0, -1)");
    Throws<std::overflow_error>([] { fullnumerics::Pow(FullDecimal(2), INT32_MAX); }, "Pow(2, max)");
    Throws<std::overflow_error>([] { fullnumerics::Sqrt(FullDecimal(FullInt(2), -(FullDecimal::MaxScale - 2))); }, "Sqrt(2E+huge)");
    std::mt19937_64 rp(9002);
    for (int i = 0; i < 400; i++)
    {
        FullDecimal x = RandomValue(rp, 12, -20, 59);
        int n = (int)(rp() % 25);
        FullDecimal p = 1;
        for (int k = 0; k < n; k++) p *= x;
        Expect("Pow", Show(fullnumerics::Pow(x, n)), Show(p), "Pow " + x.ToString());
        if (n > 0) Check(fullnumerics::Pow(x, -n) == fullnumerics::Divide(FullDecimal(1), p), "Pow negative " + x.ToString());
    }
}

static void Vectors9b()
{
    using fullnumerics::RoundingMode;
    auto one = [](const std::string& op, auto f)
    {
        RunFile(op, [&](auto& v, auto& line)
        {
            Expect(op.c_str(), Show(f(Num(v[1]), std::stoi(v[2]), Mode(v[3]))), v[4], line);
        }, 1);
    };
    one("exp", [](const FullDecimal& x, int d, RoundingMode m) { return fullnumerics::Exp(x, d, m); });
    one("ln", [](const FullDecimal& x, int d, RoundingMode m) { return fullnumerics::Log(x, d, m); });
    one("log10", [](const FullDecimal& x, int d, RoundingMode m) { return fullnumerics::Log10(x, d, m); });
    one("log2", [](const FullDecimal& x, int d, RoundingMode m) { return fullnumerics::Log2(x, d, m); });
    RunFile("logb", [](auto& f, auto& line)
    {
        Expect("logb", Show(fullnumerics::Log(Num(f[1]), Num(f[2]), std::stoi(f[3]), Mode(f[4]))), f[5], line);
    });
    RunFile("powf", [](auto& f, auto& line)
    {
        FullDecimal x = Num(f[1]), y = Num(f[2]);
        int d = std::stoi(f[3]);
        std::string got;
        try { got = Show(d == 0 ? fullnumerics::Pow(x, y) : fullnumerics::Pow(x, y, d, Mode(f[4]))); }
        catch (const std::domain_error&) { got = "!DivideByZero"; }
        Expect("powf", got, f[5], line);
    });
}

static void Functions()
{
    using fullnumerics::RoundingMode;
    auto D = [](const char* s) { return FullDecimal::Parse(s); };
    Expect("Exp(1)", fullnumerics::Exp(FullDecimal(1)).ToString(), "2.718281828459045235", "Exp(1)");
    Expect("Log(2)", fullnumerics::Log(FullDecimal(2)).ToString(), "0.6931471805599453094", "Log(2)");
    Expect("Exp(100)", fullnumerics::Exp(FullDecimal(100)).ToString(), "2.688117141816135448E+43", "Exp(100)");
    Expect("Log10(0.001)", fullnumerics::Log10(D("0.001")).ToString(), "-3", "Log10");
    Expect("Log10(1E+300, 1)", fullnumerics::Log10(FullDecimal(FullInt(1), -300), 1).ToString(), "3E+2", "Log10");
    Expect("Log2(0.125)", fullnumerics::Log2(D("0.125")).ToString(), "-3", "Log2");
    Expect("Log(8, 4)", fullnumerics::Log(FullDecimal(8), FullDecimal(4)).ToString(), "1.5", "Log(8, 4)");
    Expect("Pow(4, 0.5)", fullnumerics::Pow(FullDecimal(4), D("0.5")).ToString(), "2", "Pow");
    Expect("Pow(4.00, 0.5)", fullnumerics::Pow(D("4.00"), D("0.5")).ToString(), "2.0", "Pow");
    Expect("Pow(2, 0.5)", fullnumerics::Pow(FullDecimal(2), D("0.5")).ToString(), "1.414213562373095049", "Pow");
    Expect("Exp(1e-1000, 5, Up)", fullnumerics::Exp(FullDecimal(FullInt(1), 1000), 5, RoundingMode::Up).ToString(), "1.0001", "Exp tiny");
    Expect("Exp(-1e-1000, 5, Down)", fullnumerics::Exp(FullDecimal(FullInt(-1), 1000), 5, RoundingMode::Down).ToString(), "0.99999", "Exp tiny");
    Expect("Log(1E-MaxScale)", fullnumerics::Log(FullDecimal(FullInt(1), FullDecimal::MaxScale)).ToString(), "-2472381770.301190282", "Log tiny");
    FullDecimal near = FullDecimal(1) + FullDecimal(FullInt(1), 1000);
    Expect("Log(1 + 1e-1000, Down)", fullnumerics::Log(near, 19, RoundingMode::Down).ToString(), "9.999999999999999999E-1001", "Log near 1");
    Check(fullnumerics::Exp(FullDecimal(2000000000)).Scale() == -868588945, "Exp(2e9)");
    Throws<std::out_of_range>([] { fullnumerics::Log(FullDecimal()); }, "Log(0)");
    Throws<std::out_of_range>([] { fullnumerics::Log(FullDecimal(5), FullDecimal(1)); }, "Log base 1");
    Throws<std::out_of_range>([] { fullnumerics::Pow(FullDecimal(-8), FullDecimal::Parse("0.5")); }, "Pow(-8, 0.5)");
    Throws<std::domain_error>([] { fullnumerics::Pow(FullDecimal(), FullDecimal::Parse("-0.5")); }, "Pow(0, -0.5)");
    Throws<std::overflow_error>([] { fullnumerics::Exp(FullDecimal(3000000000LL)); }, "Exp(3e9)");
    Throws<std::overflow_error>([] { fullnumerics::Exp(FullDecimal(FullInt(1), -10)); }, "Exp(1e10)");
    // stages 9c, 9d
    FullDecimal t(FullInt(1), 1000);
    Expect("Sin(1e-1000, 5, Down)", fullnumerics::Sin(t, 5, RoundingMode::Down).ToString(), "9.9999E-1001", "Sin tiny");
    Expect("Cos(1e-1000, 5, Down)", fullnumerics::Cos(t, 5, RoundingMode::Down).ToString(), "0.99999", "Cos tiny");
    Expect("Tanh(-1000, 19, Ceiling)", fullnumerics::Tanh(FullDecimal(-1000), 19, RoundingMode::Ceiling).ToString(), "-0.9999999999999999999", "Tanh");
    Expect("Sin(1E+22)", fullnumerics::Sin(FullDecimal(FullInt(1), -22)).ToString(), "-0.8522008497671888018", "Sin huge");
    Expect("Acos(-1)", fullnumerics::Acos(FullDecimal(-1)).ToString(), "3.141592653589793238", "Acos(-1)");
    Expect("Pi(31, Down)", fullnumerics::Pi(31, RoundingMode::Down).ToString(), "3.141592653589793238462643383279", "Pi");
    Throws<std::out_of_range>([] { fullnumerics::Asin(FullDecimal::Parse("1.0000001")); }, "Asin > 1");
    Throws<std::out_of_range>([] { fullnumerics::Atanh(FullDecimal(1)); }, "Atanh(1)");
    Throws<std::out_of_range>([] { fullnumerics::Acosh(FullDecimal::Parse("0.5")); }, "Acosh < 1");
    Throws<std::overflow_error>([] { fullnumerics::Sinh(FullDecimal(FullInt(1), -10)); }, "Sinh(1e10)");
    // stage 10: ++ / -- keep the scale
    FullDecimal inc = FullDecimal::Parse("1.50");
    ++inc;
    FullDecimal was = inc--;
    Expect("++", was.ToString(), "2.50", "++");
    Expect("--", (--inc).ToString(), "0.50", "--");
}

static void Vectors9c()
{
    std::ifstream in(std::string(FULLDECIMAL_VECTORS_DIR) + "/trig.txt");
    if (!in) { Expect("open", "missing", "trig.txt", "trig"); return; }
    long before = g_checks, failedBefore = g_failures;
    std::string line;
    while (std::getline(in, line))
    {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line.empty() || line[0] == '#') continue;
        std::vector<std::string> f;
        std::istringstream ss(line);
        for (std::string t; ss >> t;) f.push_back(t);
        const std::string& name = f[0];
        size_t na = name == "atan2" ? 2 : name == "pi" || name == "e" ? 0 : 1;
        std::vector<FullDecimal> a;
        for (size_t i = 0; i < na; i++) a.push_back(Num(f[1 + i]));
        int d = std::stoi(f[1 + na]);
        auto m = Mode(f[2 + na]);
        FullDecimal r;
        if (name == "sin") r = fullnumerics::Sin(a[0], d, m);
        else if (name == "cos") r = fullnumerics::Cos(a[0], d, m);
        else if (name == "tan") r = fullnumerics::Tan(a[0], d, m);
        else if (name == "asin") r = fullnumerics::Asin(a[0], d, m);
        else if (name == "acos") r = fullnumerics::Acos(a[0], d, m);
        else if (name == "atan") r = fullnumerics::Atan(a[0], d, m);
        else if (name == "sinh") r = fullnumerics::Sinh(a[0], d, m);
        else if (name == "cosh") r = fullnumerics::Cosh(a[0], d, m);
        else if (name == "tanh") r = fullnumerics::Tanh(a[0], d, m);
        else if (name == "asinh") r = fullnumerics::Asinh(a[0], d, m);
        else if (name == "acosh") r = fullnumerics::Acosh(a[0], d, m);
        else if (name == "atanh") r = fullnumerics::Atanh(a[0], d, m);
        else if (name == "atan2") r = fullnumerics::Atan2(a[0], a[1], d, m);
        else if (name == "pi") r = fullnumerics::Pi(d, m);
        else r = fullnumerics::E(d, m);
        Expect(name.c_str(), Show(r), f[3 + na], line);
    }
    std::printf("trig: %ld checks, %ld failures\n", g_checks - before, g_failures - failedBefore);
}

// the scenarios of the audit of 2026-12-23 (design §29.2, C# AuditScenarioTests): each answers fast
// or throws std::overflow_error before allocating
template <class F>
static std::string Timed(const char* what, F f)
{
    auto t0 = std::chrono::steady_clock::now();
    std::string r;
    try { r = f().ToString(); }
    catch (const std::overflow_error&) { r = "!Overflow"; }
    auto ms = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - t0).count();
    Check(ms < 5000, std::string(what) + " took " + std::to_string(ms) + " ms");
    return r;
}

// I11: a floating-point exponent does not compile (it used to become an int); an int64_t one still does
template <class T> concept PowWithDouble = requires(T x) { fullnumerics::Pow(x, 0.5); };
template <class T> concept PowWithDoubleDigits = requires(T x) { fullnumerics::Pow(x, 0.5f, 5); };
template <class T> concept PowWithInt64 = requires(T x) { fullnumerics::Pow(x, int64_t{2}); };
static_assert(!PowWithDouble<FullDecimal> && !PowWithDoubleDigits<FullDecimal> && PowWithInt64<FullDecimal>);

static void AuditScenarios()
{
    using fullnumerics::RoundingMode;
    auto P = [](const char* t) { return FullDecimal::Parse(t); };
    FullDecimal one(1), three(3);
    std::string halfPi = "1.570796326794896619";
    // B1
    Expect("Pow(1, 1/3)", Timed("B1a", [&] { return fullnumerics::Pow(one, one / three); }), "1", "B1");
    Expect("Pow(1, 0.33..)", Timed("B1b", [&] { return fullnumerics::Pow(one, P("0.333333333333333333")); }), "1", "B1");
    Expect("Pow(1.00, 0.5)", Timed("B1c", [&] { return fullnumerics::Pow(P("1.00"), P("0.5")); }), "1.0", "B1");
    Expect("Pow(1, 1E+1e9)", Timed("B1d", [&] { return fullnumerics::Pow(one, P("1E+1000000000")); }), "1", "B1");
    Expect("Pow(-1, odd)", Timed("B1e", [&] { return fullnumerics::Pow(FullDecimal(-1), P("12345678901234567891")); }), "-1", "B1");
    // B2
    Expect("Atan2 huge", Timed("B2a", [&] { return fullnumerics::Atan2(P("1E+1000000000"), one); }), halfPi, "B2");
    Expect("Atan2 tiny", Timed("B2b", [&] { return fullnumerics::Atan2(P("1E-30000000"), one); }), "1.000000000000000000E-30000000", "B2");
    Expect("Atan2 tiny Down", Timed("B2c", [&] { return fullnumerics::Atan2(P("1E-30000000"), one, 19, RoundingMode::Down); }), "9.999999999999999999E-30000001", "B2");
    Expect("Atan2 -1 / big", Timed("B2d", [&] { return fullnumerics::Atan2(FullDecimal(-1), P("1E+1000000")); }), "-1.000000000000000000E-1000000", "B2");
    Expect("Atan2 1 / -big", Timed("B2e", [&] { return fullnumerics::Atan2(one, P("-1E+1000000")); }), "3.141592653589793238", "B2");
    Expect("Atan2 limits", Timed("B2f", [&] { return fullnumerics::Atan2(P("-1E-1073741760"), P("-1E+1073741760")); }), "-3.141592653589793238", "B2");
    Expect("Atan huge", Timed("B2g", [&] { return fullnumerics::Atan(P("1E+1000000000")); }), halfPi, "B2");
    Expect("Atan2 moderate", fullnumerics::Atan2(P("3E+30"), P("1E-10")).ToString(), fullnumerics::Atan(P("3E+40")).ToString(), "B2");
    // M8: Acosh of a huge argument without x - 1 built exactly
    Expect("Acosh huge", Timed("M8a", [&] { return fullnumerics::Acosh(P("1E+100000000")); }), "230258509.9925517490", "M8");
    // I1, I2
    Expect("Pow(100, 500000.5, 19)", Timed("I1a", [&] { return fullnumerics::Pow(FullDecimal(100), P("500000.5"), 19, RoundingMode::HalfEven); }), "1.000000000000000000E+1000001", "I1");
    Expect("Pow(100, -500000.5)", Timed("I1b", [&] { return fullnumerics::Pow(FullDecimal(100), P("-500000.5")); }), "1E-1000001", "I1");
    Expect("Pow(1E+1000000, 0.5)", Timed("I1c", [&] { return fullnumerics::Pow(P("1E+1000000"), P("0.5")); }), "1E+500000", "I1");
    Expect("Log(1E+400000, 100)", Timed("I2a", [&] { return fullnumerics::Log(P("1E+400000"), FullDecimal(100)); }), "200000", "I2");
    Expect("Log(1E+1e9, 100)", Timed("I2b", [&] { return fullnumerics::Log(P("1E+1000000000"), FullDecimal(100)); }), "500000000", "I2");
    Expect("Log(0.0625, 4)", fullnumerics::Log(P("0.0625"), FullDecimal(4)).ToString(), "-2", "I2");
    // I3
    Expect("Pow(10000, huge.5)", Timed("I3a", [&] { return fullnumerics::Pow(FullDecimal(10000), P("1600000000000000000.5")); }), "!Overflow", "I3");
    Expect("Pow(2, 1E+1000000, 5)", Timed("I3b", [&] { return fullnumerics::Pow(FullDecimal(2), P("1E+1000000"), 5, RoundingMode::HalfEven); }), "!Overflow", "I3");
    Expect("Pow(2, 1E+700000000, 5)", Timed("I3c", [&] { return fullnumerics::Pow(FullDecimal(2), P("1E+700000000"), 5, RoundingMode::HalfEven); }), "!Overflow", "I3");
    Expect("Pow(2, 1E-100000)", Timed("I3d", [&] { return fullnumerics::Pow(FullDecimal(2), P("1E-100000")); }), fullnumerics::Exp(P("1E-100000")).ToString(), "I3");
    Expect("Pow(2, -1E-100000) Down", Timed("I3e", [&] { return fullnumerics::Pow(FullDecimal(2), P("-1E-100000"), 19, RoundingMode::Down); }), "0.9999999999999999999", "I3");
    // I4
    Expect("Sin at MaxScale", Timed("I4a", [&] { return fullnumerics::Sin(P("123E-1073741760"), 2, RoundingMode::HalfEven); }), "1.2E-1073741758", "I4");
    Expect("Tan at MaxScale", Timed("I4b", [&] { return fullnumerics::Tan(P("123E-1073741760"), 2, RoundingMode::Up); }), "1.3E-1073741758", "I4");
    Expect("Sin(1E+650000000)", Timed("I4c", [&] { return fullnumerics::Sin(P("1E+650000000")); }), "!Overflow", "I4");
    // I7
    Throws<std::overflow_error>([&] { (void)static_cast<int>(P("1E+10000000")); }, "I7 int");
    Throws<std::overflow_error>([&] { (void)static_cast<uint64_t>(P("1E+1000000000")); }, "I7 uint64");
    Check(static_cast<int>(P("5.9")) == 5, "I7 5.9");
    // I12
    Expect("1E+1000000 / 1", Timed("I12", [&] { return P("1E+1000000") / one; }), "1E+1000000", "I12");
    Expect("long / 1", Timed("I10a", [&] { return P("1.23456789012345678901234567890E+1000000000") / one; }), "1.23456789012345678901234567890E+1000000000", "I10");
    Expect("1E+1e9 / 1", Timed("I10b", [&] { return P("1E+1000000000") / one; }), "1E+1000000000", "I10");
    Expect("1E+1e9 / 3", Timed("I10c", [&] { return P("1E+1000000000") / three; }), "!Overflow", "I10");
    // M9: a function's digits above its limit, its own message
    try { (void)fullnumerics::Exp(one, 600000000); Check(false, "M9 no throw"); }
    catch (const std::overflow_error& ex) { Check(std::string(ex.what()).find("functions' limit of 500000000") != std::string::npos, "M9 message"); }
    // I9: equal values, equal hashes across scales (10 · Inv10 = 1 mod p)
    Check(std::hash<FullDecimal>{}(P("1.5")) == std::hash<FullDecimal>{}(P("1.5000000000")), "I9 hash");
    // M2
    Expect("Add far zero", Timed("M2", [&] { return fullnumerics::Add(P("1E+600000000"), P("0E-600000000"), 10, RoundingMode::HalfEven); }), "1.000000000E+600000000", "M2");
    Expect("Add 1.5 0.00", fullnumerics::Add(P("1.5"), P("0.00"), 10, RoundingMode::HalfEven).ToString(), "1.50", "M2");
    // M8
    Expect("RootN(2, 5e7)", Timed("M8a", [&] { return fullnumerics::RootN(FullDecimal(2), 50000000); }), fullnumerics::Pow(FullDecimal(2), P("0.00000002")).ToString(), "M8");
    Expect("RootN exact", Timed("M8b", [&] { return fullnumerics::RootN(fullnumerics::Pow(FullDecimal(2), 100000), 100000, 5, RoundingMode::HalfEven); }), "2", "M8");
}

// stage 11e: Add / Subtract (equal scales) and Multiply write into result's buffer: a fresh result,
// one that held a longer value, and result aliasing a, b or both, against the mantissas' arithmetic
static void InPlace()
{
    std::mt19937_64 rnd(11005);
    auto expect = [](const FullInt& m, int64_t scale) { return m.ToString() + "e" + std::to_string(-scale); };
    for (int i = 0; i < 3000; i++)
    {
        FullDecimal a = RandomValue(rnd, i % 3 == 0 ? 80 : 40, -30, 30), b = RandomValue(rnd, i % 5 == 0 ? 80 : 40, -30, 30);
        if (i % 7 == 0) b = -a;                                                    // the sum is zero
        FullDecimal bs(b.Mantissa(), a.Scale());                                   // b at a's scale
        std::string w = a.ToString() + " " + b.ToString();
        std::string add = expect(a.Mantissa() + bs.Mantissa(), a.Scale()), sub = expect(a.Mantissa() - bs.Mantissa(), a.Scale());
        std::string mul = expect(a.Mantissa() * b.Mantissa(), (int64_t)a.Scale() + b.Scale());
        std::string sqr = expect(a.Mantissa() * a.Mantissa(), 2 * (int64_t)a.Scale()), dbl = expect(a.Mantissa() + a.Mantissa(), a.Scale());
        FullDecimal stale = RandomValue(rnd, 300, -5, 5);
        for (int k = 0; k < 2; k++)
        {
            FullDecimal r = k ? stale : FullDecimal();
            Add(r, a, bs);       Expect("Add into", Show(r), add, w);
            r = k ? stale : FullDecimal();
            Subtract(r, a, bs);  Expect("Subtract into", Show(r), sub, w);
            r = k ? stale : FullDecimal();
            Multiply(r, a, b);   Expect("Multiply into", Show(r), mul, w);
        }
        FullDecimal x = a; x += bs;              Expect("+= (result is a)", Show(x), add, w);
        x = a; x -= bs;                          Expect("-= (result is a)", Show(x), sub, w);
        x = a; x *= b;                           Expect("*= (result is a)", Show(x), mul, w);
        x = bs; Add(x, a, x);                    Expect("Add (result is b)", Show(x), add, w);
        x = bs; Subtract(x, a, x);               Expect("Subtract (result is b)", Show(x), sub, w);
        x = b; Multiply(x, a, x);                Expect("Multiply (result is b)", Show(x), mul, w);
        x = a; x *= x;                           Expect("x *= x", Show(x), sqr, w);
        x = a; x += x;                           Expect("x += x", Show(x), dbl, w);
        x = a; x -= x;                           Expect("x -= x", Show(x), expect(FullInt(), a.Scale()), w);
        Expect("operator* scale", std::to_string((a * b).Scale()), std::to_string((int64_t)a.Scale() + b.Scale()), w);
    }
    // the scale check before any write: an aliased result keeps its value when the scale overflows
    FullDecimal big(FullInt(7), FullDecimal::MaxScale - 1);
    Throws<std::overflow_error>([&] { big *= big; }, "*= scale overflow");
    Expect("*= scale overflow keeps", Show(big), "7e" + std::to_string(-(int64_t)(FullDecimal::MaxScale - 1)), "big");
}

int main()
{
    Core();
    Vectors();
    Vectors6();
    Vectors7();
    Conversions();
    Division();
    Vectors9a();
    Roots();
    Vectors9b();
    Functions();
    Vectors9c();
    AuditScenarios();
    InPlace();
    RunFile("double", [](auto& f, auto& line) {
        double d = std::bit_cast<double>(std::stoull(f[1], nullptr, 16));
        Expect("double", Show(FullDecimal::FromDouble(d)), f[2], line);
    }, 0);
    // stage 11: pi by the Chudnovsky series against the former Machin-like series (both within 2 units)
    for (int64_t bits : {1, 2, 3, 10, 64, 100, 512, 1000, 4096, 10000, 33219, 65536, 100003})
    {
        FullInt d = fullnumerics::detail::PiFixedChudnovsky(bits) - fullnumerics::detail::PiFixedMachin(bits);
        Check(Abs(d) <= FullInt(4), "pi chudnovsky " + std::to_string(bits));
    }
    // stage 11b: exp by the bit-burst method against Taylor, digit for digit, every mode
    {
        const char* args[] = {"1.2345678901234567890123", "-1.2345678901234567890123", "0.7", "-0.0001234", "100.5", "-57.25",
                              "1E-30", "0.5", "2.302585092994045684017991454684", "-2.302585092994045684017991454684", "1", "-1"};
        int mi = 0;
        for (int digits : {30, 400, 2000, 4000})
            for (const char* a : args)
            {
                FullDecimal x = FullDecimal::Parse(a);
                auto mode = (fullnumerics::RoundingMode)(mi++ % 7);
                FullDecimal t = fullnumerics::detail::ExpByPath(x, digits, mode, 0), b = fullnumerics::detail::ExpByPath(x, digits, mode, 1);
                Expect("exp bit-burst", Show(b), Show(t), std::string(a) + " to " + std::to_string(digits));
            }
    }
    // stage 11b: ln by Newton on the bit-burst exp against the atanh series, digit for digit
    {
        const char* args[] = {"1.2345678901234567890123", "0.7", "1.0001234", "0.9999", "100.5", "1E-30", "0.5", "2",
                              "1.999", "123456.789", "1E+300", "2.718281828459045235360287471352662497757"};
        int mi = 3;
        for (int digits : {30, 400, 2000, 4000})
            for (const char* a : args)
            {
                FullDecimal x = FullDecimal::Parse(a);
                auto mode = (fullnumerics::RoundingMode)(mi++ % 7);
                FullDecimal t = fullnumerics::detail::LogByPath(x, digits, mode, 0), b = fullnumerics::detail::LogByPath(x, digits, mode, 1);
                Expect("ln newton", Show(b), Show(t), std::string(a) + " to " + std::to_string(digits));
            }
    }
    // stage 11b: sin / cos / tan and atan by the bit-burst paths against the series, digit for digit
    {
        const char* args[] = {"1.2345678901234567890123", "-0.7", "0.0001234", "1E-30", "0.5", "-1", "0.999", "3.14159",
                              "-1.5707963267948966192313216916397514420985", "100.5", "123456.789"};
        using F = FullDecimal (*)(const FullDecimal&, int32_t, fullnumerics::RoundingMode);
        struct Fn { const char* name; F f; bool unit; };
        Fn fns[] = {
            {"sin", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Sin(x, d, m); }, false},
            {"cos", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Cos(x, d, m); }, false},
            {"tan", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Tan(x, d, m); }, false},
            {"atan", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Atan(x, d, m); }, false},
            {"asin", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Asin(x, d, m); }, true},
            {"atan2", [](const FullDecimal& x, int32_t d, fullnumerics::RoundingMode m) { return fullnumerics::Atan2(x, FullDecimal::Parse("-0.3"), d, m); }, false},
        };
        int mi = 5;
        for (int digits : {30, 400, 2000})
            for (const Fn& fn : fns)
                for (const char* a : args)
                {
                    FullDecimal x = FullDecimal::Parse(a);
                    if (fn.unit && Abs(x) > FullDecimal(1)) continue;
                    auto mode = (fullnumerics::RoundingMode)(mi++ % 7);
                    fullnumerics::detail::SetTrigPath(1);
                    FullDecimal t = fn.f(x, digits, mode);
                    fullnumerics::detail::SetTrigPath(2);
                    FullDecimal b = fn.f(x, digits, mode);
                    fullnumerics::detail::SetTrigPath(0);
                    Expect("trig bit-burst", Show(b), Show(t), std::string(fn.name) + "(" + a + ") to " + std::to_string(digits));
                }
    }
    // stage 11c: the division and the square root by two guard digits against the remainder paths,
    // long operands, exact results and ties (the guard digits 00 and 50) included
    {
        auto both = [](const char* name, auto f, const std::string& what) {
            fullnumerics::detail::SetGuardOff(true);
            FullDecimal t = f();
            fullnumerics::detail::SetGuardOff(false);
            FullDecimal b = f();
            Expect(name, Show(b), Show(t), what);
        };
        uint64_t seed = 1105;
        auto next = [&] { seed = seed * 6364136223846793005ull + 1442695040888963407ull; return seed >> 11; };
        auto digitsOf = [&](int n) { std::string s; s += (char)('1' + next() % 9); for (int i = 1; i < n; i++) s += (char)('0' + next() % 10); return s; };
        for (int i = 0; i < 70; i++)
        {
            int D = 600 + (int)(next() % 1500);
            auto mode = (fullnumerics::RoundingMode)(next() % 7);
            FullDecimal a = FullDecimal::Parse(digitsOf(10 + (int)(next() % 2000)) + "E-" + std::to_string(next() % 900));
            FullDecimal b = FullDecimal::Parse(digitsOf(1 + (int)(next() % 1500)) + "E-" + std::to_string(next() % 900));
            std::string what = std::to_string(i) + " to " + std::to_string(D);
            both("div guard", [&] { return Divide(a, b, D, mode); }, what);
            both("div guard/exact", [&] { return Divide(a * b, b, D, mode); }, what);
            both("sqrt guard", [&] { return Sqrt(a, D, mode); }, what);
            both("sqrt guard/exact", [&] { return Sqrt(a * a, D, mode); }, what);
            // a root with D + 1 digits ending in 5: the tie
            FullDecimal h = FullDecimal::Parse(digitsOf(D) + "5E-" + std::to_string(D));
            both("sqrt guard/tie", [&] { return Sqrt(h * h, D, mode); }, what);
            // a quotient with D + 1 digits ending in 5
            FullDecimal c = FullDecimal::Parse(digitsOf(D) + "5");
            FullDecimal b2 = FullDecimal::Parse(digitsOf(5 + (int)(next() % 300)));
            both("div guard/tie", [&] { return Divide(c * b2, b2, D, mode); }, what);
        }
    }
    // Q17: the binary form, fixed bytes in bytes.txt, read back too
    RunFile("bytes", [](auto& f, auto& line) {
        auto x = Num(f[1]);
        static const char* hexd = "0123456789abcdef";
        std::string hex;
        for (uint8_t b : x.ToBytes()) { hex += hexd[b >> 4]; hex += hexd[b & 15]; }
        Expect("bytes", hex, f[2], line);
        std::vector<uint8_t> raw(f[2].size() / 2);
        for (size_t i = 0; i < raw.size(); i++) raw[i] = (uint8_t)std::stoul(std::string(f[2].substr(2 * i, 2)), nullptr, 16);
        Expect("bytes/read", Show(FullDecimal::FromBytes(raw)), std::string(f[1]), line);
        size_t n = 0;
        std::vector<uint8_t> small(raw.size() - 1);
        Check(!x.TryWriteBytes(small, n) && n == 0, "bytes/short");
    }, 1);
    {
        auto bad = [](std::vector<uint8_t> b, bool overflow) {
            try { FullDecimal::FromBytes(b); Check(false, "bytes/invalid"); }
            catch (const std::overflow_error&) { Check(overflow, "bytes/invalid kind"); }
            catch (const std::invalid_argument&) { Check(!overflow, "bytes/invalid kind"); }
        };
        bad({}, false);
        bad({0x04}, false);
        bad({0x80, 0x80}, false);
        bad({0xff, 0xff, 0xff, 0xff, 0xff, 0x01, 0x00}, false);
        bad({0xfe, 0xff, 0xff, 0xff, 0x0f, 0x01}, true);
    }
    std::printf("fulldecimal_tests: %ld checks, %ld failures\n", g_checks, g_failures);
    return g_failures == 0 ? 0 : 1;
}
