#include <fullnumerics/BurnikelZiegler.h>
#include <fullnumerics/FullInt.h>
#include <fullnumerics/Karatsuba.h>
#include <fullnumerics/NewtonDivision.h>
#include <fullnumerics/Tuning.h>

#include <algorithm>
#include <charconv>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <thread>
#include <sstream>
#include <vector>

#if FULLINT_X64 || FULLINT_X86
#if defined(_MSC_VER)
#include <intrin.h>
#else
#include <cpuid.h>
#endif
#endif
#if defined(__APPLE__)
#include <sys/sysctl.h>
#endif
#if defined(_WIN32)
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#elif defined(__linux__)
#include <sched.h>
#endif

namespace fullnumerics {

// ---- the settings snapshot (Settings.h) -------------------------------------------------------

namespace {

constexpr SettingsSnapshot MakeDefaults(CpuKind k) noexcept
{
    SettingsSnapshot s{};
    s.Kara = Karatsuba::DefaultThreshold(k);
    s.Toom3 = Karatsuba::DefaultToom3Threshold(k);
    s.Toom4 = Karatsuba::DefaultToom4Threshold(k);
    s.Toom6 = Karatsuba::DefaultToom6Threshold(k);
    s.Toom8 = Karatsuba::DefaultToom8Threshold(k);
    s.Ntt = Karatsuba::DefaultNttThreshold(k);
    s.NttBalanced = Karatsuba::DefaultNttBalancedFrom(k);
    s.NttTftWorth = Karatsuba::DefaultNttTftWorthFrom(k);
    s.SqrNtt = Karatsuba::DefaultSqrNttFrom(k);
    s.SqrNttTft = Karatsuba::DefaultSqrNttTftFrom(k);
    s.SqrNttBalanced = Karatsuba::DefaultSqrNttBalancedFrom(k);
    s.NttWrap = Karatsuba::DefaultNttWrapFrom(k);
    s.NttTft = Karatsuba::DefaultNttTft(k);
    s.NttTftBlocks = Karatsuba::DefaultNttTftBlocks(k);
    s.Fft = Karatsuba::DefaultFftThreshold(k);
    s.Sqr = Karatsuba::DefaultSqrThreshold(k);
    s.MulLo = Karatsuba::DefaultMulLoThreshold(k);
    s.SqrToom3 = Karatsuba::DefaultSqrToom3Threshold(k);
    s.SqrToom4 = Karatsuba::DefaultSqrToom4Threshold(k);
    s.SqrToom6 = Karatsuba::DefaultSqrToom6Threshold(k);
    s.MulLoFull = Karatsuba::DefaultMulLoFullFrom(k);
    s.MulHiFull = Karatsuba::DefaultMulHiFullFrom(k);
    s.Bz = BurnikelZiegler::DefaultThreshold(k);
    s.BzQuotient = BurnikelZiegler::DefaultQuotientFrom(k);
    s.BzSplit = BurnikelZiegler::DefaultQuotientSplitFrom(k);
    s.Newton = NewtonDivision::DefaultThreshold(k);
    s.NewtonLong = NewtonDivision::DefaultLongQuotientThreshold(k);
    s.Cyclic = NewtonDivision::DefaultCyclicFrom(k);
    s.CyclicFull = NewtonDivision::DefaultCyclicFullFrom(k);
    s.HighHalvesBelow = NewtonDivision::DefaultHighHalvesBelow(k);
    s.WrapLow = NewtonDivision::DefaultWrapLowPercent(k);
    s.Share = NewtonDivision::DefaultShareFrom(k);
    s.LongSplit = NewtonDivision::DefaultLongSplit(k);
    s.InverseBase = NewtonDivision::DefaultInverseBase(k);
    s.Split = NewtonDivision::DefaultSplit(k);
    s.Split3Below = NewtonDivision::DefaultSplit3Below(k);
    s.Split3Above = NewtonDivision::DefaultSplit3Above(k);
    s.SplitFrom = NewtonDivision::DefaultSplitFrom(k);
    s.ToStr = DecimalConversion::DefaultToStringThreshold(k);
    s.Parse = DecimalConversion::DefaultParseThreshold(k);
    s.Prepared = DecimalConversion::DefaultPreparedFrom(k);
    s.Fraction = DecimalConversion::DefaultFractionFrom(k);
    return s;
}

constinit std::mutex snapshotLock;

}  // namespace

constinit const SettingsSnapshot SettingsSnapshot::Fallback = MakeDefaults(CpuKind{});

SettingsSnapshot SettingsSnapshot::Defaults(CpuKind k) noexcept { return MakeDefaults(k); }

void SettingsSnapshot::Lock() noexcept { snapshotLock.lock(); }
void SettingsSnapshot::Unlock() noexcept { snapshotLock.unlock(); }

// a new object each time: a reader holding the old one keeps it (never freed: a few hundred bytes a change)
void SettingsSnapshot::PublishLocked(const SettingsSnapshot& s) { current.store(new SettingsSnapshot(s), std::memory_order_release); }

void SettingsSnapshot::Publish(const SettingsSnapshot& s)
{
    std::lock_guard<std::mutex> lock(snapshotLock);
    PublishLocked(s);
}

namespace {

// the upper bound, "from this size": never reached in practice (2^24 words: 1 GiB numbers), and
// products of it stay in range (size_t on x86: QuotientByKernel's from·5; C#: 2·threshold in an int)
constexpr int Never = 1 << 24;

constexpr int KernelMax = (int)std::size(KernelChoice::Names) - 2;   // the names end with nullptr

const Tuning::Setting settings[] = {   // (constant-initialized; not constinit: MSVC refuses the member pointers there)
    // the kernel versions first: the thresholds below are measured on them
    { "kmul", &KernelChoice::Mul, 0, KernelMax, "Mult, Sqr, MulLo kernels: auto, baseline, adx (BMI2 + ADX)", KernelChoice::Names },
    { "klogic", &KernelChoice::Logic, 0, KernelMax, "And / Or / Xor, Shl / Shr, Compare kernels: auto, baseline, avx2 (x64), sse2 (x86)", KernelChoice::Names },
    { "kdiv", &KernelChoice::Div, 0, KernelMax, "the long divisions' kernels: auto, baseline, recip, adx (x64: recip on mulx from 16 words), lean (ARM64)", KernelChoice::Names },
    { "ktodec", &KernelChoice::ToDec, 0, KernelMax, "ToString's kernel: auto, baseline, recip", KernelChoice::Names },
    { "kara", nullptr, 2, Never, "Karatsuba from this many words (the shorter operand)", nullptr, &SettingsSnapshot::Kara },
    { "toom3", nullptr, 3, Never, "Toom-3 from this many words", nullptr, &SettingsSnapshot::Toom3 },
    { "toom4", nullptr, 4, Never, "Toom-4 from this many words", nullptr, &SettingsSnapshot::Toom4 },
    { "toom6", nullptr, 6, Never, "Toom-6 from this many words", nullptr, &SettingsSnapshot::Toom6 },
    { "toom8", nullptr, 8, Never, "Toom-8 from this many words", nullptr, &SettingsSnapshot::Toom8 },
    { "ntt", nullptr, 8, Never, "the NTT product from this many words", nullptr, &SettingsSnapshot::Ntt },
    { "nttbalanced", nullptr, 0, Never, "balanced products: the NTT from ntt only when it fills its transform, from this many words always (0: as the others)", nullptr, &SettingsSnapshot::NttBalanced },
    { "ntttftworth", nullptr, 0, Never, "balanced products below nttbalanced: the truncated transform counts from this many words", nullptr, &SettingsSnapshot::NttTftWorth },
    { "sqrntt", nullptr, 0, Never, "squares (with nttbalanced): the NTT from this many words on a transform filled to 5/6 (0: as the products)", nullptr, &SettingsSnapshot::SqrNtt },
    { "sqrntttft", nullptr, 0, Never, "squares below sqrnttbalanced: the truncated transform counts from this many words (0: never)", nullptr, &SettingsSnapshot::SqrNttTft },
    { "sqrnttbalanced", nullptr, 0, Never, "squares (with sqrntt): the NTT always from this many words", nullptr, &SettingsSnapshot::SqrNttBalanced },
    { "nttwrap", nullptr, 0, Never, "a balanced product just above a power of two m (from this many words of product): the cyclic product on m and the low part (0: off)", nullptr, &SettingsSnapshot::NttWrap },
    { "ntttft", nullptr, 0, Never, "the truncated transform from this many digits of product (0: off)", nullptr, &SettingsSnapshot::NttTft },
    { "ntttftblocks", nullptr, 8, 16, "the truncated transform's blocks: 8 (eighths) or 16 (sixteenths)", nullptr, &SettingsSnapshot::NttTftBlocks },
    { "fft", nullptr, 8, Never, "the FFT product from this many words", nullptr, &SettingsSnapshot::Fft },
    { "sqr", nullptr, 4, Never, "a Karatsuba square level from this many words (below: the square kernel)", nullptr, &SettingsSnapshot::Sqr },
    { "mullo", nullptr, 4, Never, "the short (low half) product splits from this many words", nullptr, &SettingsSnapshot::MulLo },
    { "sqrtoom3", nullptr, 0, Never, "squares' own Toom-3 from this many words (0: as the products)", nullptr, &SettingsSnapshot::SqrToom3 },
    { "sqrtoom4", nullptr, 0, Never, "squares' own Toom-4 from this many words (0: as the products)", nullptr, &SettingsSnapshot::SqrToom4 },
    { "sqrtoom6", nullptr, 0, Never, "squares' own Toom-6 from this many words (0: as the products)", nullptr, &SettingsSnapshot::SqrToom6 },
    { "mullofull", nullptr, 0, Never, "MultiplyLow by the full product from this many words (0: never)", nullptr, &SettingsSnapshot::MulLoFull },
    { "mulhifull", nullptr, 0, Never, "MultiplyHigh by the full product from this many words (0: never)", nullptr, &SettingsSnapshot::MulHiFull },
    { "bz", nullptr, 2, Never, "Burnikel-Ziegler blocks below this many words go to the kernel division", nullptr, &SettingsSnapshot::Bz },
    { "bzquotient", nullptr, 4, Never, "a / b by the Burnikel-Ziegler quotient from this many divisor words", nullptr, &SettingsSnapshot::BzQuotient },
    { "bzsplit", nullptr, 2, Never, "the Burnikel-Ziegler quotient splits from this many quotient words", nullptr, &SettingsSnapshot::BzSplit },
    { "newton", nullptr, 8, Never, "Newton division from this many words of divisor and quotient", nullptr, &SettingsSnapshot::Newton },
    { "newtonlong", nullptr, 8, Never, "Newton division from this many divisor words for a long quotient", nullptr, &SettingsSnapshot::NewtonLong },
    { "cyclic", nullptr, 8, Never, "products modulo b^m - 1 through the cyclic transforms from this many words", nullptr, &SettingsSnapshot::Cyclic },
    { "cyclicfull", nullptr, 0, Never, "Newton: the reciprocal's D·Ih cyclic below cyclic, from this many words, where it fills the transform to 7/8 (0: never)", nullptr, &SettingsSnapshot::CyclicFull },
    { "highhalvesbelow", nullptr, 0, Never, "Newton (ARM64): a block's quotient estimate and the reciprocal's Ih·e by MultiplyHigh below this many words (0: never)", nullptr, &SettingsSnapshot::HighHalvesBelow },
    { "wraplow", nullptr, 0, 50, "Newton: a block's product on a cyclic length below n when the low part is at most this percent of n (0: never)", nullptr, &SettingsSnapshot::WrapLow },
    { "share", nullptr, 0, Never, "Newton: from this many full quotient blocks the shared factors' transforms made once (0: never)", nullptr, &SettingsSnapshot::Share },
    { "longsplit", nullptr, 1, 4, "Newton: a long quotient's blocks of n / longsplit words", nullptr, &SettingsSnapshot::LongSplit },
    { "inversebase", nullptr, 2, Never, "Newton reciprocals of at most this many words are one division", nullptr, &SettingsSnapshot::InverseBase },
    { "split", nullptr, 0, 3, "Newton quotient blocks per divisor length (0: automatic)", nullptr, &SettingsSnapshot::Split },
    { "split3below", nullptr, 0, Never, "the automatic split: three blocks below this many divisor words (0: never)", nullptr, &SettingsSnapshot::Split3Below },
    { "split3above", nullptr, 0, Never, "the automatic split: three blocks where the divisor is above a power of two by at most this percent of it (0: never)", nullptr, &SettingsSnapshot::Split3Above },
    { "splitfrom", nullptr, 0, Never, "the automatic split halves the blocks from this many divisor words", nullptr, &SettingsSnapshot::SplitFrom },
    { "tostring", nullptr, 2, Never, "ToString: below this many words the kernel", nullptr, &SettingsSnapshot::ToStr },
    { "parse", nullptr, 20, Never, "Parse: below this many digits the kernel", nullptr, &SettingsSnapshot::Parse },
    { "prepared", nullptr, 2, Never, "ToString divides by prepared reciprocals of the powers from this many words", nullptr, &SettingsSnapshot::Prepared },
    { "fraction", nullptr, 1, Never, "ToString leaves by the fraction method from this many words", nullptr, &SettingsSnapshot::Fraction },
};

const Tuning::Setting* Find(std::string_view name)
{
    for (const auto& s : settings)
        if (name == s.Name) return &s;
    return nullptr;
}

// "" when the value can be set, else why not: out of range, or a kernel version this CPU cannot run
std::string Check(const Tuning::Setting& s, int v)
{
    if (v < s.Min || v > s.Max)
        return "out of range " + Tuning::Format(s, s.Min) + ".." + Tuning::Format(s, s.Max);
    if (s.Names == nullptr || v == KernelChoice::Auto) return "";
    int options[4];
    int n = KernelChoice::Options(s.Group, options);
    if (n == 0) return "";   // no versions here (the setting changes nothing)
    std::string here;
    for (int i = 0; i < n; i++)
    {
        if (options[i] == v) return "";
        here += std::string(", ") + s.Names[options[i]];
    }
    return std::string("'") + s.Names[v] + "' is not available on this CPU (here: auto" + here + ")";
}

// a number, or a kernel version's name
bool ParseValue(const Tuning::Setting& s, std::string_view text, int& v)
{
    if (s.Names != nullptr)
        for (int i = 0; s.Names[i] != nullptr; i++)
            if (text == s.Names[i])
            {
                v = i;
                return true;
            }
    auto [end, ec] = std::from_chars(text.data(), text.data() + text.size(), v);
    return ec == std::errc() && end == text.data() + text.size();
}

std::string_view Trim(std::string_view s)
{
    while (!s.empty() && (s.front() == ' ' || s.front() == '\t' || s.front() == '\r')) s.remove_prefix(1);
    while (!s.empty() && (s.back() == ' ' || s.back() == '\t' || s.back() == '\r')) s.remove_suffix(1);
    return s;
}

// one space between words, none at the ends (the brand strings pad with spaces)
std::string Normalize(std::string_view s)
{
    std::string r;
    for (char c : s)
    {
        if (c == '\0') break;
        bool space = c == ' ' || c == '\t' || c == '\r' || c == '\n';
        if (space) { if (!r.empty() && r.back() != ' ') r += ' '; }
        else r += c;
    }
    if (!r.empty() && r.back() == ' ') r.pop_back();
    return r;
}

std::string DetectCpuId()
{
#if FULLINT_X64 || FULLINT_X86
    unsigned regs[12] = {};
#if defined(_MSC_VER)
    int info[4];
    __cpuid(info, (int)0x80000000);
    if ((unsigned)info[0] < 0x80000004u) return "unknown";
    for (int i = 0; i < 3; i++)
    {
        __cpuid(info, (int)(0x80000002u + i));
        std::memcpy(regs + 4 * i, info, sizeof info);
    }
#else
    if (__get_cpuid_max(0x80000000u, nullptr) < 0x80000004u) return "unknown";
    for (unsigned i = 0; i < 3; i++)
        __get_cpuid(0x80000002u + i, &regs[4 * i], &regs[4 * i + 1], &regs[4 * i + 2], &regs[4 * i + 3]);
#endif
    char brand[49] = {};
    std::memcpy(brand, regs, 48);
    std::string id = Normalize(brand);
    return id.empty() ? "unknown" : id;
#elif defined(__APPLE__)
    char brand[256] = {};
    size_t size = sizeof brand - 1;
    if (sysctlbyname("machdep.cpu.brand_string", brand, &size, nullptr, 0) != 0) return "unknown";
    std::string id = Normalize(brand);
    return id.empty() ? "unknown" : id;
#elif defined(__linux__)
    // the distinct implementer:part pairs of the cores, in the order of first appearance
    std::FILE* f = std::fopen("/proc/cpuinfo", "r");
    if (f == nullptr) return "unknown";
    std::vector<std::string> parts;
    char line[256];
    unsigned implementer = 0;
    while (std::fgets(line, sizeof line, f))
    {
        unsigned v;
        if (std::sscanf(line, "CPU implementer : %x", &v) == 1) implementer = v;
        else if (std::sscanf(line, "CPU part : %x", &v) == 1)
        {
            char p[32];
            std::snprintf(p, sizeof p, "%02x:%03x", implementer, v);
            bool seen = false;
            for (auto& s : parts) seen |= s == p;
            if (!seen) parts.emplace_back(p);
        }
    }
    std::fclose(f);
    if (parts.empty()) return "unknown";
    std::string id = "ARM ";
    for (size_t i = 0; i < parts.size(); i++) id += (i ? "," : "") + parts[i];
    return id;
#else
    return "unknown";
#endif
}

// a profile split into its parts: the cpu value, and per section its "name = value" pairs
struct Parsed
{
    std::string cpu;
    std::vector<std::pair<std::string, std::vector<std::pair<std::string, std::string>>>> sections;
};

bool Fail(std::string* error, std::string message)
{
    if (error) *error = std::move(message);
    return false;
}

bool Parse(std::string_view text, Parsed& p, std::string* error)
{
    int lineNo = 0;
    int section = -1;
    while (!text.empty())
    {
        size_t eol = text.find('\n');
        std::string_view line = text.substr(0, eol);
        text = eol == std::string_view::npos ? std::string_view() : text.substr(eol + 1);
        lineNo++;
        if (size_t hash = line.find('#'); hash != std::string_view::npos) line = line.substr(0, hash);
        line = Trim(line);
        if (line.empty()) continue;
        if (line.front() == '[')
        {
            if (line.back() != ']') return Fail(error, "line " + std::to_string(lineNo) + ": a section without ']'");
            p.sections.push_back({ std::string(Trim(line.substr(1, line.size() - 2))), {} });
            section = (int)p.sections.size() - 1;
            continue;
        }
        size_t eq = line.find('=');
        if (eq == std::string_view::npos) return Fail(error, "line " + std::to_string(lineNo) + ": no '='");
        std::string key(Trim(line.substr(0, eq)));
        std::string value(Trim(line.substr(eq + 1)));
        if (section < 0)
        {
            if (key == "cpu") p.cpu = Normalize(value);   // other top-level keys: informational
        }
        else p.sections[section].second.push_back({ key, value });
    }
    return true;
}

bool SameCpu(const std::string& profileCpu, std::string* error)
{
    const std::string& here = Tuning::CpuId();
    if (profileCpu.empty() || profileCpu == "unknown" || here == "unknown" || profileCpu == here) return true;
    return Fail(error, "the profile is for '" + profileCpu + "', this CPU is '" + here + "'");
}

std::string SectionText()
{
    std::string s = std::string("[") + Tuning::Section() + "]\n";
    s += std::string("version = ") + Tuning::LibraryVersion() + "\n";   // another version's section is tuned again (EnsureProfile)
    for (const auto& st : settings) s += std::string(st.Name) + " = " + Tuning::Format(st, st.Value()) + "\n";
    return s;
}

// the family by cpuid: AMD's family / model numbers (the brand string misleads: a Ryzen 7 7730U is a Zen 3)
const char* DetectFamily()
{
#if FULLINT_X64 || FULLINT_X86
    unsigned a = 0, b = 0, c = 0, d = 0;
#if defined(_MSC_VER)
    int info[4];
    __cpuid(info, 0);
    b = (unsigned)info[1], c = (unsigned)info[2], d = (unsigned)info[3];
    __cpuid(info, 1);
    a = (unsigned)info[0];
#else
    if (!__get_cpuid(0, &a, &b, &c, &d)) return "";
    unsigned vb = b, vc = c, vd = d;
    __get_cpuid(1, &a, &b, &c, &d);
    b = vb, c = vc, d = vd;
#endif
    char vendor[13] = {};
    std::memcpy(vendor, &b, 4);
    std::memcpy(vendor + 4, &d, 4);
    std::memcpy(vendor + 8, &c, 4);
    unsigned family = (a >> 8) & 0xF, model = (a >> 4) & 0xF;
    if (family == 0xF) family += (a >> 20) & 0xFF;
    if (family == 0xF || family == 0x6) model |= ((a >> 16) & 0xF) << 4;
    if (std::strcmp(vendor, "AuthenticAMD") == 0)
    {
        if (family == 0x17) return model >= 0x30 ? "zen2" : "zen1";
        if (family == 0x19)
            return (model >= 0x10 && model <= 0x1F) || (model >= 0x60 && model <= 0x7F) || (model >= 0xA0 && model <= 0xAF) ? "zen4" : "zen3";
        if (family == 0x1A) return "zen5";
        return "";
    }
    if (std::strcmp(vendor, "GenuineIntel") == 0) return "intel";
#endif
    return "";
}

// Values of a CPU family over the architecture's defaults, from fullint_tune on several machines
// of it (docs/TUNING.md). Applied at start-up, before FULLINT_PROFILE.
struct FamilyValues
{
    const char* family;
    const char* section;
    const char* text;   // "name = value" lines
};
constinit const FamilyValues familyValues[] = {
    { "", "", "" },   // (the table's end; no family has values of its own yet)
};

bool ApplyFamilyValues()
{
    const char* family = Tuning::Family();
    if (*family == '\0') return false;
    for (const auto& f : familyValues)
        if (std::strcmp(f.family, family) == 0 && std::strcmp(f.section, Tuning::Section()) == 0)
            return Tuning::LoadText(std::string("[") + f.section + "]\n" + f.text);
    return false;
}

// a function's static, made when first reached (a vector / string cannot be constinit with GCC 11's library or MSVC's Debug one)
std::string& EnvErrorText() { static std::string s; return s; }
constinit bool environmentTuned = false;
std::shared_future<bool> environmentTuning;

// FULLINT_PROFILE at start-up. Defined after the headers above: their inline thresholds (some
// with dynamic initializers, Cpu::ArmNarrow()) are defined before this variable in this
// translation unit, so they are initialized before it, and the profile is not overwritten.
// auto[:path]: the tuner runs here, before main - no other thread computes yet. Everything it uses
// is ready by now: the thresholds (above), the settings table (constant), the CPU's detection and
// the kernels' tables (function statics / built on demand); TuningRun.cpp has no dynamic globals.
bool ApplyEnvironmentProfile()
{
    // this CPU's defaults replace the conservative ones the library ran on until now
    SettingsSnapshot::Publish(SettingsSnapshot::Defaults(CpuKind::Detect()));
    ApplyFamilyValues();   // then the family's: the profile wins over them
#pragma warning(suppress : 4996)   // getenv: once
    const char* value = std::getenv("FULLINT_PROFILE");
    if (value == nullptr || *value == '\0') return false;
    std::string_view v = value;
    std::string error;
    const bool background = v == "background" || v.starts_with("background:");
    if (background || v == "auto" || v.starts_with("auto:"))
    {
        const std::string mode = background ? "background" : "auto";
        std::string path = v.size() > mode.size() + 1 ? std::string(v.substr(mode.size() + 1)) : Tuning::DefaultProfilePath();
        if (path.empty())
        {
            EnvErrorText() = mode + ": no place for the profile (no LOCALAPPDATA / HOME): give " + mode + ":<path>";
            return false;
        }
        std::error_code ec;
        std::filesystem::path dir = std::filesystem::path(path).parent_path();
        if (!dir.empty()) std::filesystem::create_directories(dir, ec);   // (a failure shows as the save's)
        Tuning::TuneOptions options;
        options.LargeCheck = false;   // the before / after report: nobody reads it here
        if (background)
        {
            // (the failure's line; the progress lines go nowhere)
            options.Log = [path](const std::string& line) {
                if (line.starts_with("tuning in the background failed") || line.starts_with(path)) EnvErrorText() = line;
            };
            environmentTuning = Tuning::EnsureProfileInBackground(path, options).share();
            return true;
        }
        if (Tuning::EnsureProfile(path, options, &environmentTuned, &error)) return true;
        EnvErrorText() = path + ": " + error;
        return false;
    }
    if (Tuning::Load(value, &error)) return true;
    EnvErrorText() = std::string(value) + ": " + error;
    return false;
}

const bool environmentApplied = ApplyEnvironmentProfile();

}  // namespace

std::span<const Tuning::Setting> Tuning::Settings() { return settings; }

bool Tuning::Set(std::string_view name, int value)
{
    const Setting* s = Find(name);
    if (s == nullptr || !Check(*s, value).empty()) return false;
    s->SetValue(value);
    return true;
}

bool Tuning::SetText(std::string_view name, std::string_view value, std::string* error)
{
    const Setting* s = Find(name);
    if (s == nullptr) return Fail(error, "no such setting: '" + std::string(name) + "'");
    int v = 0;
    if (!ParseValue(*s, Trim(value), v)) return Fail(error, std::string(name) + ": not a number or a version's name: '" + std::string(value) + "'");
    std::string why = Check(*s, v);
    if (!why.empty()) return Fail(error, std::string(name) + " = " + std::string(value) + ": " + why);
    s->SetValue(v);
    return true;
}

std::string Tuning::Format(const Setting& s, int value)
{
    if (s.Names != nullptr && value >= 0 && value <= KernelMax) return s.Names[value];
    return std::to_string(value);
}

bool Tuning::Get(std::string_view name, int& value)
{
    const Setting* s = Find(name);
    if (s == nullptr) return false;
    value = s->Value();
    return true;
}

int Tuning::StrongCore()
{
    // the cores this thread may run on, each with the OS's rank of its class (higher: stronger)
    std::vector<int> cores;
    std::vector<long long> rank;
#if defined(_WIN32)
    GROUP_AFFINITY group{};
    if (!GetThreadGroupAffinity(GetCurrentThread(), &group) || group.Mask == 0) return -1;
    long long efficiency[64] = {};
    DWORD bytes = 0;
    GetLogicalProcessorInformationEx(RelationProcessorCore, nullptr, &bytes);
    std::vector<char> buffer(bytes);
    if (bytes != 0 && GetLogicalProcessorInformationEx(RelationProcessorCore,
            reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data()), &bytes))
        for (DWORD at = 0; at < bytes;)
        {
            auto* info = reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data() + at);
            for (WORD g = 0; g < info->Processor.GroupCount; g++)
                if (info->Processor.GroupMask[g].Group == group.Group)
                    for (int i = 0; i < 64; i++)
                        if ((info->Processor.GroupMask[g].Mask >> i) & 1) efficiency[i] = info->Processor.EfficiencyClass;
            at += info->Size;
        }
    for (int i = 0; i < 64; i++)
        if ((group.Mask >> i) & 1)
        {
            cores.push_back(i);
            rank.push_back(efficiency[i]);
        }
#elif defined(__linux__)
    cpu_set_t set;
    if (sched_getaffinity(0, sizeof set, &set) != 0) return -1;
    auto read = [](int cpu, const char* file) -> long long {
        char path[96];
        std::snprintf(path, sizeof path, "/sys/devices/system/cpu/cpu%d/%s", cpu, file);
        std::FILE* f = std::fopen(path, "r");
        if (f == nullptr) return -1;
        long long v = -1;
        if (std::fscanf(f, "%lld", &v) != 1) v = -1;
        std::fclose(f);
        return v;
    };
    for (int i = 0; i < CPU_SETSIZE; i++)
        if (CPU_ISSET(i, &set))
        {
            long long r = read(i, "cpu_capacity");   // ARM's big.LITTLE: the scheduler's own rank
            if (r < 0) r = read(i, "cpufreq/cpuinfo_max_freq");   // elsewhere: the top clock
            cores.push_back(i);
            rank.push_back(r);
        }
#else
    return -1;   // (macOS: no affinity API - the scheduler puts a busy thread on a performance core)
#endif
    if (cores.empty()) return -1;
    long long best = rank[0];
    for (long long r : rank) best = std::max(best, r);
    int pick = -1;
    for (size_t i = 0; i < cores.size(); i++)
        if (rank[i] == best)
        {
            if (cores[i] == 2) return 2;   // the strongest class all alike: core 2, as before
            pick = cores[i];               // otherwise the last of them (core 0 takes the interrupts)
        }
    return pick;
}

namespace {

// the calling thread on one core at high priority while it lives; the affinity and priority back after
struct PinnedThread
{
#if defined(_WIN32)
    DWORD_PTR oldMask = 0;
    int oldPriority = THREAD_PRIORITY_NORMAL;
    explicit PinnedThread(int core, bool highPriority = true)
    {
        oldPriority = GetThreadPriority(GetCurrentThread());
        if (highPriority) SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_HIGHEST);
        if (core >= 0 && core < 64) oldMask = SetThreadAffinityMask(GetCurrentThread(), DWORD_PTR(1) << core);
    }
    ~PinnedThread()
    {
        if (oldMask != 0) SetThreadAffinityMask(GetCurrentThread(), oldMask);
        SetThreadPriority(GetCurrentThread(), oldPriority);
    }
#elif defined(__linux__)
    cpu_set_t old;
    bool pinned = false;
    explicit PinnedThread(int core, bool = true)   // (the priority: raising it needs privileges - left as it is)
    {
        if (core < 0 || core >= CPU_SETSIZE || sched_getaffinity(0, sizeof old, &old) != 0) return;
        cpu_set_t one;
        CPU_ZERO(&one);
        CPU_SET(core, &one);
        pinned = sched_setaffinity(0, sizeof one, &one) == 0;
    }
    ~PinnedThread()
    {
        if (pinned) sched_setaffinity(0, sizeof old, &old);
    }
#else
    explicit PinnedThread(int, bool = true) {}
#endif
};

}  // namespace

bool Tuning::EnsureProfile(const std::string& path, bool* tuned, std::string* error)
{
    return EnsureProfile(path, TuneOptions(), tuned, error);
}

#ifndef FULLINT_VERSION_STRING
#define FULLINT_VERSION_STRING "unknown"   // (built without the CMake project)
#endif

const char* Tuning::LibraryVersion() noexcept { return FULLINT_VERSION_STRING; }

namespace {
// written before versions were: tuned again
bool OfThisVersion(const std::vector<std::pair<std::string, std::string>>& values)
{
    for (const auto& [key, value] : values)
        if (key == "version") return value == Tuning::LibraryVersion();
    return false;
}
}  // namespace

// the profile at path loaded when it is this CPU's with this build's section (1); otherwise 0 -
// replace: it is another CPU's (to be written anew) - or -1: unreadable or broken (error)
int Tuning::LoadIfThisCpu(const std::string& path, bool& replace, std::string* error)
{
    replace = false;
    std::string old;
    {
        std::ifstream f(path, std::ios::binary);
        if (!f) return 0;
        std::stringstream ss;
        ss << f.rdbuf();
        old = ss.str();
    }
    if (old.empty()) return 0;
    Parsed p;
    std::string why;
    if (!Parse(old, p, &why)) return Fail(error, path + ": " + why), -1;
    if (!SameCpu(p.cpu, nullptr))
    {
        replace = true;
        return 0;
    }
    for (const auto& section : p.sections)
        if (section.first == Section() && OfThisVersion(section.second))   // another version's: tuned again
        {
            if (LoadText(old, &why)) return 1;
            return Fail(error, path + ": " + why), -1;
        }
    return 0;
}

// the tuned values into the profile at path: another CPU's replaced, otherwise the own section
bool Tuning::SaveTuned(const std::string& path, bool replace, std::string* error)
{
    if (!replace) return Save(path, error);
    std::ofstream f(path, std::ios::binary | std::ios::trunc);
    if (f) f << ToText();
    if (!f) return Fail(error, path + ": cannot write the file");
    return true;
}

bool Tuning::EnsureProfile(const std::string& path, const TuneOptions& options, bool* tuned, std::string* error)
{
    if (tuned) *tuned = false;
    bool replace = false;
    int loaded = LoadIfThisCpu(path, replace, error);
    if (loaded != 0) return loaded > 0;
    {
        PinnedThread pin(StrongCore());
        if (!Tune(options, error)) return false;
    }
    if (tuned) *tuned = true;
    return SaveTuned(path, replace, error);
}

namespace {

std::atomic<bool> stopRequested{ false };
constinit std::mutex backgroundLock;
std::vector<std::thread>* backgroundThreads = nullptr;   // never freed: joined at exit

// at exit (registered with the first background tuning, after the library's statics: run before
// their destructors): the tunings stop at their next batch and are waited for
void StopBackgroundAtExit()
{
    stopRequested = true;
    std::lock_guard<std::mutex> guard(backgroundLock);
    for (auto& t : *backgroundThreads)
        if (t.joinable()) t.join();
}

}  // namespace

bool Tuning::StopRequested() noexcept { return stopRequested.load(std::memory_order_relaxed); }

std::future<bool> Tuning::TuneInBackground() { return TuneInBackground(TuneOptions()); }

std::future<bool> Tuning::TuneInBackground(const TuneOptions& options, const std::string& savePath)
{
    auto done = std::make_shared<std::promise<bool>>();
    std::future<bool> result = done->get_future();
    std::lock_guard<std::mutex> guard(backgroundLock);
    if (!backgroundThreads)
    {
        backgroundThreads = new std::vector<std::thread>();
        std::atexit(StopBackgroundAtExit);
    }
    backgroundThreads->emplace_back([options, savePath, done] {
        bool ok = false;
        std::string error;
        try
        {
            {
                PinnedThread pin(StrongCore(), false);
                ok = TuneOn(options, true, &error);
            }
            if (ok && !savePath.empty()) ok = Save(savePath, &error);
        }
        catch (const std::exception& e)
        {
            error = e.what();
        }
        if (!ok && options.Log) options.Log("tuning in the background failed: " + error);
        done->set_value(ok);
    });
    return result;
}

std::future<bool> Tuning::EnsureProfileInBackground(const std::string& path) { return EnsureProfileInBackground(path, TuneOptions()); }

std::future<bool> Tuning::EnsureProfileInBackground(const std::string& path, const TuneOptions& options)
{
    bool replace = false;
    std::string error;
    int loaded = LoadIfThisCpu(path, replace, &error);
    if (loaded != 0)
    {
        if (loaded < 0 && options.Log) options.Log(error);
        std::promise<bool> none;
        none.set_value(false);
        return none.get_future();
    }
    if (!replace) return TuneInBackground(options, path);
    // another CPU's profile: written anew after the tuning
    TuneOptions o = options;
    auto wrapped = std::make_shared<std::promise<bool>>();
    std::future<bool> result = wrapped->get_future();
    auto inner = std::make_shared<std::shared_future<bool>>(TuneInBackground(o).share());
    std::lock_guard<std::mutex> guard(backgroundLock);
    backgroundThreads->emplace_back([inner, wrapped, path, log = options.Log] {
        bool ok = inner->get();
        std::string why;
        if (ok && !SaveTuned(path, true, &why))
        {
            ok = false;
            if (log) log(why);
        }
        wrapped->set_value(ok);
    });
    return result;
}

const std::string& Tuning::CpuId()
{
    static const std::string id = DetectCpuId();
    return id;
}

const char* Tuning::Family()
{
    static const char* family = DetectFamily();
    return family;
}

const char* Tuning::Section()
{
#if FULLINT_X64
    return "cpp-x64";
#elif FULLINT_X86
    return "cpp-x86";
#elif FULLINT_ARM64
    return "cpp-arm64";
#elif FULLINT_ARM32
    return "cpp-arm32";
#else
    return "cpp-generic";
#endif
}

bool Tuning::LoadText(std::string_view text, std::string* error)
{
    Parsed p;
    if (!Parse(text, p, error)) return false;
    if (!SameCpu(p.cpu, error)) return false;
    // check everything first: nothing changes unless all of it applies
    std::vector<std::pair<const Setting*, int>> apply;
    for (const auto& [name, values] : p.sections)
    {
        if (name != Section()) continue;
        for (const auto& [key, value] : values)
        {
            const Setting* s = Find(key);
            if (s == nullptr) continue;   // a newer library's setting
            int v = 0;
            if (!ParseValue(*s, value, v))
                return Fail(error, "[" + name + "] " + key + ": " + (s->Names ? "not a version's name: '" : "not a number: '") + value + "'");
            std::string why = Check(*s, v);
            if (!why.empty()) return Fail(error, "[" + name + "] " + key + " = " + value + ": " + why);
            apply.push_back({ s, v });
        }
    }
    for (auto [s, v] : apply) s->SetValue(v);
    return true;
}

bool Tuning::Load(const std::string& path, std::string* error)
{
    std::ifstream f(path, std::ios::binary);
    if (!f) return Fail(error, "cannot open the file");
    std::stringstream ss;
    ss << f.rdbuf();
    return LoadText(ss.str(), error);
}

// the cpu line, and the family for the reader (Load skips other top-level keys)
static std::string IdLines()
{
    std::string s = "cpu = " + Tuning::CpuId() + "\n";
    if (*Tuning::Family() != '\0') s += std::string("family = ") + Tuning::Family() + "\n";
    return s;
}

std::string Tuning::ToText()
{
    return "# FullInt tuning profile\n" + IdLines() + "\n" + SectionText();
}

bool Tuning::Save(const std::string& path, std::string* error)
{
    // keep the other sections of an existing profile of this CPU, verbatim
    std::string old;
    {
        std::ifstream f(path, std::ios::binary);
        if (f)
        {
            std::stringstream ss;
            ss << f.rdbuf();
            old = ss.str();
        }
    }
    std::string out;
    if (!old.empty())
    {
        Parsed p;
        if (!Parse(old, p, error)) return false;
        if (!SameCpu(p.cpu, error)) return false;
        // copy line by line, dropping the cpu line and the own section (rewritten below)
        std::string_view text = old;
        bool inOwn = false, inSection = false;
        std::string head, rest;
        while (!text.empty())
        {
            size_t eol = text.find('\n');
            std::string_view raw = text.substr(0, eol);
            text = eol == std::string_view::npos ? std::string_view() : text.substr(eol + 1);
            std::string_view line = Trim(raw.substr(0, raw.find('#')));
            if (!line.empty() && line.front() == '[')
            {
                inSection = true;
                inOwn = Trim(line.substr(1, line.size() - 2)) == Section();
            }
            if (inOwn) continue;
            if (!inSection)
            {
                size_t eq = line.find('=');
                if (eq != std::string_view::npos && (Trim(line.substr(0, eq)) == "cpu" || Trim(line.substr(0, eq)) == "family")) continue;
                head += std::string(Trim(raw)) + "\n";
            }
            else rest += std::string(raw) + "\n";
        }
        while (!head.empty() && head.size() >= 2 && head[head.size() - 2] == '\n') head.pop_back();   // one trailing newline
        if (head.empty()) head = "# FullInt tuning profile\n";
        while (!rest.empty() && rest.size() >= 2 && rest[rest.size() - 1] == '\n' && rest[rest.size() - 2] == '\n') rest.pop_back();
        out = head + IdLines() + "\n" + rest + (rest.empty() ? "" : "\n") + SectionText();
    }
    else out = ToText();
    std::ofstream f(path, std::ios::binary | std::ios::trunc);
    if (!f) return Fail(error, "cannot write the file");
    f << out;
    f.close();
    if (!f) return Fail(error, "cannot write the file");
    return true;
}

const std::string& Tuning::EnvironmentError()
{
    (void)environmentApplied;
    return EnvErrorText();
}

std::shared_future<bool> Tuning::EnvironmentTuning()
{
    return environmentTuning;
}

bool Tuning::EnvironmentTuned()
{
    (void)environmentApplied;
    return environmentTuned;
}

std::string Tuning::DefaultProfilePath()
{
    auto env = [](const char* name) -> std::string {
#pragma warning(suppress : 4996)   // getenv
        const char* v = std::getenv(name);
        return v != nullptr ? v : "";
    };
#ifdef _WIN32
    std::string local = env("LOCALAPPDATA");
    return local.empty() ? "" : local + "\\FullInt\\fullint.profile";
#elif defined(__APPLE__)
    std::string home = env("HOME");
    return home.empty() ? "" : home + "/Library/Caches/FullInt/fullint.profile";
#else
    std::string cache = env("XDG_CACHE_HOME");
    if (!cache.empty()) return cache + "/fullint/fullint.profile";
    std::string home = env("HOME");
    return home.empty() ? "" : home + "/.cache/fullint/fullint.profile";
#endif
}

}  // namespace fullnumerics
