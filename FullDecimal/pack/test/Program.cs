using System;
using System.Reflection;
using FullNumerics;

// The installed FullDecimal package works with the FullInt it brings: a few results of every part.
int failures = 0;
void Expect(string got, string expected)
{
    if (got != expected) { Console.WriteLine($"FAIL: {got}, expected {expected}"); failures++; }
}

try
{
    FullDecimal a = FullDecimal.Parse("1.50"), b = FullDecimal.Parse("0.25");
    Expect((a + b).ToString(), "1.75");
    Expect((a * b).ToString(), "0.3750");
    Expect((FullDecimal.One / 3).ToString(), "0.3333333333333333333");
    Expect(FullDecimal.Divide(2, 3, 5, RoundingMode.Down).ToString(), "0.66666");
    Expect(FullDecimal.Round(FullDecimal.Parse("2.675"), 2).ToString(), "2.68");
    Expect(((FullDecimal)0.1).ToString(), "0.1");
    Expect(((decimal)FullDecimal.Parse("1.25")).ToString(System.Globalization.CultureInfo.InvariantCulture), "1.25");
    Expect((FullDecimal.Parse("123456789012345678901234567890.5") * 2).ToString(), "246913578024691357802469135781.0");
    Expect((FullDecimal.Parse("1E+40") / FullDecimal.Parse("3E+20")).ToString(), "33333333333333333333");
}
catch (Exception e) when (e is MissingMethodException || e is TypeLoadException || e is System.IO.FileNotFoundException)
{
    // the FullInt from nuget.org lacks what this FullDecimal calls: its dependency version is too old
    Console.WriteLine($"FAIL: {e.GetType().Name}: {e.Message}");
    failures++;
}

static string Version(Type t) => t.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
Console.WriteLine($"FullDecimal {Version(typeof(FullDecimal))} on FullInt {Version(typeof(FullInt))}, {Environment.Version}: {(failures == 0 ? "ok" : "FAILED")}");
return failures == 0 ? 0 : 1;
