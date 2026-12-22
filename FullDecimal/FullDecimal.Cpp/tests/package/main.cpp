// The installed package works: a few results of every part (exits 1 on a wrong one).
#include <fullnumerics/FullDecimal.h>
#include <fullnumerics/FullDecimalVersion.h>

#include <cstdio>
#include <string>

using fullnumerics::FullDecimal;

static int g_failures = 0;
static void Expect(const std::string& got, const char* expected)
{
    if (got != expected) { std::printf("FAIL: %s, expected %s\n", got.c_str(), expected); g_failures++; }
}

int main()
{
    FullDecimal a = FullDecimal::Parse("1.50"), b = FullDecimal::Parse("0.25");
    Expect((a + b).ToString(), "1.75");
    Expect((a * b).ToString(), "0.3750");
    Expect((FullDecimal(1) / FullDecimal(3)).ToString(), "0.3333333333333333333");
    Expect(fullnumerics::Divide(FullDecimal(2), FullDecimal(3), 5, fullnumerics::RoundingMode::Down).ToString(), "0.66666");
    Expect(fullnumerics::Round(FullDecimal::Parse("2.675"), 2).ToString(), "2.68");
    Expect(FullDecimal::FromDouble(0.1).ToString(), "0.1");
    Expect((FullDecimal::Parse("123456789012345678901234567890.5") * FullDecimal::Parse("2")).ToString(), "246913578024691357802469135781.0");
    std::printf("FullDecimal %d.%d.%d on FullInt %d.%d.%d: %s\n", FULLDECIMAL_VERSION_MAJOR, FULLDECIMAL_VERSION_MINOR, FULLDECIMAL_VERSION_PATCH,
                FULLINT_VERSION_MAJOR, FULLINT_VERSION_MINOR, FULLINT_VERSION_PATCH, g_failures == 0 ? "ok" : "FAILED");
    return g_failures == 0 ? 0 : 1;
}
