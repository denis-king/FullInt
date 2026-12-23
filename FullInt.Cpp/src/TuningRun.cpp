// Tuning::Tune: the kernel versions and the thresholds measured on this CPU (C#: FullIntTuning.Tune,
// the same method).
//
// The kernel versions first (kmul, klogic, kdiv, ktodec: every threshold is measured on them): the
// versions this CPU runs are the candidates, at fixed sizes; a group stays auto when auto's version
// wins.
// For each setting, in the order they depend on each other: candidates around its current value
// (x 1/4 .. 4, a step of sqrt 2), the operation it decides timed at sizes around them - every
// candidate at every size, interleaved, each a batch of >= 2 ms, the minimum over the rounds.
// A candidate's score: the geometric mean over the sizes of its time / the best time at that
// size. The best score wins, unless the current value is within 1.5% of it; then the winner and
// the current value are timed again, the two alone with twice the rounds, and the change stays only
// when it still wins by 1.5% (noise does not move a setting).
#include <fullnumerics/BurnikelZiegler.h>
#include <fullnumerics/FullInt.h>
#include <fullnumerics/Karatsuba.h>
#include <fullnumerics/NewtonDivision.h>
#include <fullnumerics/Tuning.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <memory>
#include <random>

namespace fullnumerics {

namespace {

using Op = std::function<void()>;

// the tuner's snapshot: the operations it times read it (thresholds tried here, never published
// until the end); one thread writes and reads it
struct Box
{
    SettingsSnapshot cfg;
};

// set at exit while a tuning runs in the background (Tuning.cpp): the tuner stops at the next batch
struct Stopped {};
void CheckStop()
{
    if (Tuning::StopRequested()) throw Stopped{};
}

double BatchNs(const Op& f, long long iters)
{
    auto t0 = std::chrono::steady_clock::now();
    for (long long i = 0; i < iters; i++) f();
    return std::chrono::duration<double, std::nano>(std::chrono::steady_clock::now() - t0).count() / (double)iters;
}

long long ItersFor(const Op& f, double targetNs)
{
    f();   // warm: caches, the first allocation
    // a batch long enough for the clock (Windows: 100 ns ticks; a 16-word And is ~10 ns - one or two
    // calls read 0 and the batch size came out infinite)
    long long n = 1;
    double per = BatchNs(f, n);
    while (per * (double)n < 20000 && n < (1LL << 30))
    {
        n *= 2;
        per = BatchNs(f, n);
    }
    return std::max(1LL, (long long)(targetNs / std::max(per, 0.1)));
}

struct Rng
{
    std::mt19937_64 g{ 20261203 };
    uint64_t operator()() { return g(); }
};

FullInt RandomWords(Rng& rng, size_t n)
{
    std::vector<uint64_t> w(n);
    for (auto& x : w) x = rng();
    w[n - 1] |= 1ull << 63;   // exactly n words
    return FullInt::FromWords(w, WordOrder::LeastSignificantFirst);
}

std::string RandomDigits(Rng& rng, size_t n)
{
    std::string s(n, '0');
    for (auto& c : s) c = (char)('0' + rng() % 10);
    s[0] = (char)('1' + rng() % 9);
    return s;
}

struct Task
{
    const char* name;
    std::function<Op(int n)> make;                                   // the operation at size n
    std::function<std::vector<int>(const std::vector<int>&)> sizes;  // from the candidates (null: them and 2·the largest)
};

// a change must win by more than this (time ratio 1 / Margin)
constexpr double Margin = 1.015;

// time[c][k]: the setting at values[c], ops[k]; each a batch of >= batchNs, the minimum over the
// rounds, the values interleaved in a different order each round
// a threshold in the tuner's snapshot, a kernel version in the dispatch (every thread's)
std::vector<std::vector<double>> Measure(Box& box, const Tuning::Setting& s, const std::vector<int>& values,
                                         const std::vector<Op>& ops, int rounds, double batchNs)
{
    std::vector<std::vector<double>> time(values.size(), std::vector<double>(ops.size(), 1e300));
    const int keep = s.Field ? 0 : s.Value();
    const SettingsSnapshot base = box.cfg;
    std::vector<SettingsSnapshot> cfgs(values.size(), base);
    if (s.Field)
        for (size_t c = 0; c < values.size(); c++) cfgs[c].*s.Field = values[c];
    auto use = [&](size_t c) { if (s.Field) box.cfg = cfgs[c]; else s.SetValue(values[c]); };
    for (size_t k = 0; k < ops.size(); k++)
    {
        std::vector<long long> iters(values.size());
        for (size_t c = 0; c < values.size(); c++)
        {
            CheckStop();
            use(c);
            iters[c] = ItersFor(ops[k], batchNs);
        }
        for (int round = 0; round < rounds; round++)
            for (size_t i = 0; i < values.size(); i++)
            {
                CheckStop();
                size_t c = (i + (size_t)round) % values.size();
                use(c);
                time[c][k] = std::min(time[c][k], BatchNs(ops[k], iters[c]));
            }
    }
    if (!s.Field) s.SetValue(keep);
    box.cfg = base;
    return time;
}

std::vector<int> Candidates(int x, int min, bool quick)
{
    static const double full[] = { 0.25, 0.354, 0.5, 0.707, 1, 1.414, 2, 2.83, 4 };
    static const double fast[] = { 0.25, 0.5, 1, 2, 4 };
    std::vector<int> c;
    for (double f : quick ? std::span<const double>(fast) : std::span<const double>(full))
    {
        int v = (int)std::lround(x * f);
        if (v > 16 && f != 1) v = (v + 2) / 4 * 4;   // round numbers, the current value exact
        if (v >= min) c.push_back(v);
    }
    std::sort(c.begin(), c.end());
    c.erase(std::unique(c.begin(), c.end()), c.end());
    return c;
}

std::string Fmt(const char* fmt, double a, double b = 0)
{
    char buf[128];
    std::snprintf(buf, sizeof buf, fmt, a, b);
    return buf;
}

// the results with the current settings, to check the tuned ones against
struct Fingerprint
{
    std::vector<FullInt> values;
    std::vector<std::string> texts;
    bool operator==(const Fingerprint&) const = default;
};

Fingerprint Compute(const std::vector<std::pair<FullInt, FullInt>>& pairs, const SettingsSnapshot& cfg)
{
    Fingerprint f;
    for (const auto& [a, b] : pairs)
    {
        FullInt ab = detail::FullIntEngine::mult(a, b, cfg), x = ab + a;
        f.values.push_back(ab);
        f.values.push_back(detail::FullIntEngine::mult(a, a, cfg));
        f.values.push_back(detail::FullIntEngine::div(x, b, cfg));
        f.values.push_back(detail::FullIntEngine::mod(x, b, cfg));
        f.values.push_back(detail::FullIntEngine::div(a, b, cfg));
        std::string t = detail::FullIntEngine::ToDecString(ab, &cfg);
        f.texts.push_back(t);
        f.values.push_back(detail::FullIntEngine::ToFullInt(t, &cfg));
    }
    return f;
}

}  // namespace

bool Tuning::Tune(const TuneOptions& options, std::string* error)
{
    return TuneOn(options, false, error);
}

// The thresholds are tried in the tuner's own snapshot (box: the operations it times take it
// explicitly), the shared settings untouched until the end, when the tuned ones are published at
// once. background: the kernel versions left as they are (they switch the dispatch of every
// thread: only the foreground Tune tries them).
bool Tuning::TuneOn(const TuneOptions& options, bool background, std::string* error)
{
    try
    {
        return TuneBody(options, background, error);
    }
    catch (const Stopped&)
    {
        if (error) *error = "stopped (the program exits)";
        return false;
    }
}

bool Tuning::TuneBody(const TuneOptions& options, bool background, std::string* error)
{
    auto log = [&](const std::string& s) { if (options.Log) options.Log(s); };
    const bool quick = options.Quick;
    const double batchNs = quick ? 0.7e6 : 2e6;
    const int rounds = quick ? 3 : 5;
    Rng rng;

    std::vector<int> saved;
    for (const auto& s : Settings()) saved.push_back(s.Value());

    std::vector<std::pair<FullInt, FullInt>> checkPairs;
    for (int n : { 3, 37, 300, 1500, 7000, 20000 })
        checkPairs.push_back({ RandomWords(rng, (size_t)n * 2), RandomWords(rng, (size_t)n) });
    auto box = std::make_shared<Box>(Box{ SettingsSnapshot::Current() });
    const Fingerprint before = Compute(checkPairs, box->cfg);

    std::vector<uint64_t> probe(2);
    uint64_t one = 1;
    const bool ntt = Karatsuba::NttMultiply(CSpan(&one, 1), CSpan(&one, 1), probe);

    // the operations
    auto mul = [&](int n) -> Op {
        auto a = std::make_shared<FullInt>(RandomWords(rng, n)), b = std::make_shared<FullInt>(RandomWords(rng, n));
        auto r = std::make_shared<FullInt>();
        return [a, b, r, box] { detail::FullIntEngine::multInto(*r, *a, *b, box->cfg); };
    };
    auto sqr = [&](int n) -> Op {
        auto a = std::make_shared<FullInt>(RandomWords(rng, n));
        auto r = std::make_shared<FullInt>();
        return [a, r, box] { detail::FullIntEngine::multInto(*r, *a, *a, box->cfg); };
    };
    auto mullo = [&](int n) -> Op {
        auto a = std::make_shared<std::vector<uint64_t>>(n), b = std::make_shared<std::vector<uint64_t>>(n);
        auto r = std::make_shared<std::vector<uint64_t>>(n);
        for (auto& x : *a) x = rng();
        for (auto& x : *b) x = rng();
        return [a, b, r, box] { Karatsuba::MultiplyLow(*a, *b, *r, box->cfg); };
    };
    // a % b and a / b, a of k·n words, b of n
    auto rem = [&](int n, int k) -> Op {
        auto a = std::make_shared<FullInt>(RandomWords(rng, (size_t)n * k)), b = std::make_shared<FullInt>(RandomWords(rng, n));
        auto r = std::make_shared<FullInt>();
        return [a, b, r, box] { *r = detail::FullIntEngine::mod(*a, *b, box->cfg); };
    };
    auto quo = [&](int n) -> Op {
        auto a = std::make_shared<FullInt>(RandomWords(rng, (size_t)n * 2)), b = std::make_shared<FullInt>(RandomWords(rng, n));
        auto r = std::make_shared<FullInt>();
        return [a, b, r, box] { *r = detail::FullIntEngine::div(*a, *b, box->cfg); };
    };
    auto toString = [&](int n) -> Op {
        auto a = std::make_shared<FullInt>(RandomWords(rng, n));
        auto s = std::make_shared<std::string>();
        return [a, s, box] { *s = detail::FullIntEngine::ToDecString(*a, &box->cfg); };
    };
    auto parse = [&](int digits) -> Op {
        auto t = std::make_shared<std::string>(RandomDigits(rng, digits));
        auto r = std::make_shared<FullInt>();
        return [t, r, box] { *r = detail::FullIntEngine::ToFullInt(*t, &box->cfg); };
    };
    // (f a vector: an initializer_list's array lives only to the end of the full expression - kept
    // in the lambda it dangled, GCC and Clang reused its memory and the sizes came out garbage)
    auto scaled = [](int from, std::vector<double> f) {
        return [from, f = std::move(f)](const std::vector<int>&) {
            std::vector<int> s;
            for (double x : f) s.push_back((int)std::lround(from * x));
            return s;
        };
    };

    auto fixed = [](std::vector<int> s) { return [s = std::move(s)](const std::vector<int>&) { return s; }; };
    auto products = [&](int n) -> Op {   // kmul: products, squares, short products
        Op m = mul(n), s = sqr(n), l = mullo(n);
        return [m, s, l] { m(); s(); l(); };
    };
    auto logic = [&](int n) -> Op {      // klogic; Compare of equal values: the whole length
        auto a = std::make_shared<FullInt>(RandomWords(rng, n)), b = std::make_shared<FullInt>(RandomWords(rng, n));
        auto c = std::make_shared<FullInt>(*a), r = std::make_shared<FullInt>();
        return [a, b, c, r] {
            And(*r, *a, *b);
            Xor(*r, *a, *b);
            ShiftLeft(*r, *a, 7);
            volatile bool k = *a < *c;
            (void)k;
        };
    };
    auto divisions = [&](int n) -> Op {  // kdiv: a % b and a / b (2n / n), the division by a word of 16n
        Op r1 = rem(n, 2), q = quo(n);
        auto w = std::make_shared<FullInt>(RandomWords(rng, (size_t)n * 16)), d = std::make_shared<FullInt>(RandomWords(rng, 1));
        auto r = std::make_shared<FullInt>();
        return [r1, q, w, d, r] { r1(); q(); Remainder(*r, *w, *d); };
    };

    std::vector<Task> tasks = {
        { "kmul", products, fixed({ 2, 4, 8, 16, 32, 64, 256 }) },
        { "klogic", logic, fixed({ 4, 16, 64, 256, 1024 }) },
        { "kdiv", divisions, fixed({ 2, 3, 4, 8, 16, 32, 64 }) },
        { "ktodec", toString, fixed({ 2, 4, 8, 16, 32, 64 }) },
        { "kara", mul, nullptr },
        { "sqr", sqr, nullptr },
        { "toom3", mul, nullptr },
        { "toom4", mul, nullptr },
        { "toom6", mul, nullptr },
        { "toom8", mul, nullptr },
        { "mullo", mullo, nullptr },
        { "bz", [&](int n) { return rem(n, 2); }, nullptr },
        { "bzquotient", quo, nullptr },
        { "bzsplit", quo, [box, &scaled](const std::vector<int>& c) { return scaled(box->cfg.BzQuotient, { 1.0, 1.5, 2.0, 3.0, 4.0 })(c); } },
        { "tostring", toString, nullptr },
        { "fraction", toString, nullptr },
        { "prepared", toString, [](const std::vector<int>& c) {
              std::vector<int> s;
              for (int x : c) s.push_back(2 * x);   // ToString of n words divides by powers of about n / 2
              s.push_back(8 * c.back());
              return s;
          } },
        { "parse", parse, nullptr },
    };
    // with the NTT the FFT serves only beyond its lengths; without it (x86 without AVX2) its sizes
    // take minutes (from 131072 words): only when named
    bool fftNamed = std::find(options.Only.begin(), options.Only.end(), "fft") != options.Only.end();
    auto atToom8 = std::find_if(tasks.begin(), tasks.end(), [](const Task& t) { return std::string_view(t.name) == "toom8"; });   // (before it, as it was)
    if (ntt) tasks.insert(atToom8, Task{ "ntt", mul, nullptr });
    else if (fftNamed) tasks.insert(atToom8, Task{ "fft", mul, nullptr });
    // the balanced products' and the squares' own NTT rules (ARM64: nttbalanced > 0), after the
    // NTT's threshold; the wrap on products just above a power of two (n x n, 2n = 1.125·m)
    if (ntt && box->cfg.NttBalanced > 0)
    {
        auto at = std::find_if(tasks.begin(), tasks.end(), [](const Task& t) { return std::string_view(t.name) == "ntt"; }) + 1;
        // the truncated transform between the powers of two (at a candidate itself 2^a fills it)
        auto between = [](const std::vector<int>& c) {
            std::vector<int> s;
            for (int x : c) s.push_back(x * 19 / 16);
            s.push_back(c.back() * 19 / 8);
            return s;
        };
        std::vector<Task> rules = {
            Task{ "ntttftworth", mul, between },
            Task{ "nttbalanced", mul, nullptr },
        };
        if (box->cfg.SqrNtt > 0)
        {
            rules.push_back(Task{ "sqrntt", sqr, nullptr });
            if (box->cfg.SqrNttTft > 0) rules.push_back(Task{ "sqrntttft", sqr, between });
            rules.push_back(Task{ "sqrnttbalanced", sqr, nullptr });
        }
        if (box->cfg.NttWrap > 0)
            rules.push_back(Task{ "nttwrap", mul, [](const std::vector<int>& c) {
                                      std::vector<int> s;
                                      for (int m : c) s.push_back(m * 9 / 16);   // the product 1.125·m words
                                      s.push_back(c.back() * 9 / 8);
                                      return s;
                                  } });
        tasks.insert(at, rules.begin(), rules.end());
    }
    // Newton after Burnikel-Ziegler (it falls back to it), before the decimal conversions (they
    // divide); the cyclic products only inside Newton's sizes
    auto at = std::find_if(tasks.begin(), tasks.end(), [](const Task& t) { return std::string_view(t.name) == "tostring"; });
    tasks.insert(at, {
        Task{ "newton", [&](int n) { return rem(n, 2); }, nullptr },
        Task{ "newtonlong", [&](int n) { return rem(n, 4); }, nullptr },
        Task{ "cyclic", [&](int n) { return rem(n, 2); }, [&](const std::vector<int>&) {
                  int t = std::min(box->cfg.Newton, box->cfg.NewtonLong);
                  return std::vector<int>{ t, t * 3 / 2, t * 2, t * 3, t * 4 };
              } },
    });

    log(std::string("CPU: ") + CpuId() + ", family '" + Family() + "', " + Section() + (quick ? ", quick" : ""));
    for (const Task& task : tasks)
    {
        if (!options.Only.empty() && std::find(options.Only.begin(), options.Only.end(), task.name) == options.Only.end())
            continue;
        const Setting* s = nullptr;
        for (const auto& x : Settings())
            if (std::string_view(x.Name) == task.name) s = &x;
        // a kernel group: the versions this CPU runs (the current one: auto resolved); nothing to
        // choose with fewer than two. A threshold: candidates around its value
        const bool kernel = s->Names != nullptr;
        if (kernel && background) continue;   // (the dispatch of every thread)
        const int was = s->Field ? box->cfg.*s->Field : s->Value();
        const int current = kernel ? KernelChoice::Resolved(s->Group) : was;
        std::vector<int> cands;
        if (kernel)
        {
            int options[4];
            int n = KernelChoice::Options(s->Group, options);
            if (n < 2) continue;
            cands.assign(options, options + n);
        }
        else
        {
            // off on this CPU (at "never", 1 << 24: Toom-8 on x64 / x86): its candidates would be
            // products of millions of words - hours; tuned only when named
            if (s->Max >= (1 << 24) && was >= s->Max && options.Only.empty())
            {
                log(std::string(task.name) + ": off, not tuned");
                continue;
            }
            cands = Candidates(current, s->Min, quick);
        }
        std::vector<int> sizes;
        if (task.sizes) sizes = task.sizes(cands);
        else
        {
            sizes = cands;
            sizes.push_back(2 * cands.back());
        }
        std::sort(sizes.begin(), sizes.end());
        sizes.erase(std::unique(sizes.begin(), sizes.end()), sizes.end());
        {
            std::string line = std::string(task.name) + ": sizes";   // before the measuring: where it is
            for (int n : sizes) line += " " + std::to_string(n);
            log(line);
        }

        std::vector<Op> ops;
        for (int n : sizes) ops.push_back(task.make(n));
        auto time = Measure(*box, *s, cands, ops, rounds, batchNs);
        std::vector<double> score(cands.size(), 0);
        for (size_t k = 0; k < sizes.size(); k++)
        {
            double best = 1e300;
            for (size_t c = 0; c < cands.size(); c++) best = std::min(best, time[c][k]);
            for (size_t c = 0; c < cands.size(); c++) score[c] += std::log(time[c][k] / best);
        }
        size_t bestC = 0, currentC = 0;
        for (size_t c = 0; c < cands.size(); c++)
        {
            score[c] = std::exp(score[c] / (double)sizes.size());
            if (score[c] < score[bestC]) bestC = c;
            if (cands[c] == current) currentC = c;
        }
        int chosen = score[currentC] <= score[bestC] * Margin ? current : cands[bestC];

        // the confirmation: the two alone, more rounds (with many candidates each size's best is
        // the luckiest of them, and on a flat stretch the luck decides)
        double confirmed = 1;
        if (chosen != current)
        {
            auto pair = Measure(*box, *s, { current, chosen }, ops, 2 * rounds + 1, batchNs);
            double sum = 0;
            for (size_t k = 0; k < sizes.size(); k++) sum += std::log(pair[1][k] / pair[0][k]);
            confirmed = std::exp(sum / (double)sizes.size());
            if (confirmed * Margin > 1) chosen = current;
        }
        if (kernel) s->SetValue(chosen == current ? was : chosen);   // auto stays auto when its version wins
        else box->cfg.*s->Field = chosen;

        std::string line;
        for (size_t c = 0; c < cands.size(); c++)
        {
            char head[64];
            std::snprintf(head, sizeof head, "  %8s  %6.3f ", Tuning::Format(*s, cands[c]).c_str(), score[c]);
            line = head;
            for (size_t k = 0; k < sizes.size(); k++)
            {
                double best = 1e300;
                for (size_t x = 0; x < cands.size(); x++) best = std::min(best, time[x][k]);
                line += Fmt(" %5.2f", time[c][k] / best);
            }
            if (cands[c] == current) line += "  (was)";
            if (cands[c] == chosen) line += "  <-";
            log(line);
        }
        std::string verdict = chosen == current ? " kept" : " -> " + Tuning::Format(*s, chosen);
        if (confirmed != 1) verdict += Fmt(" (confirmed: %.3f of its time)", confirmed) + (chosen == current ? " - not enough" : "");
        log(std::string(task.name) + ": " + Tuning::Format(*s, current) + (kernel && was == KernelChoice::Auto ? " (auto)" : "") + verdict);
    }

    // the large sizes, beyond the windows above: the old values against the new
    if (options.LargeCheck)
    {
        auto values = [&] { std::vector<int> v; for (const auto& s : Settings()) v.push_back(s.Field ? box->cfg.*s.Field : s.Value()); return v; };
        const SettingsSnapshot base = box->cfg;
        auto apply = [&](const std::vector<int>& v)
        {
            SettingsSnapshot c = base;
            size_t i = 0;
            for (const auto& s : Settings())
            {
                if (s.Field) c.*s.Field = v[i];
                else s.SetValue(v[i]);
                i++;
            }
            box->cfg = c;
        };
        std::vector<int> tuned = values();
        if (tuned != saved)
        {
            struct Cell { std::string name; Op op; long long iters = 1; };
            std::vector<Cell> cells;
            for (int n : quick ? std::vector<int>{ 16384 } : std::vector<int>{ 16384, 65536 })
            {
                cells.push_back({ "mul " + std::to_string(n), mul(n) });
                cells.push_back({ "a % b " + std::to_string(n), rem(n, 2) });
                cells.push_back({ "a / b " + std::to_string(n), quo(n) });
                cells.push_back({ "ToString " + std::to_string(n), toString(n) });
                cells.push_back({ "Parse " + std::to_string(n * 19), parse(n * 19) });
            }
            // time[c][k] of the configurations c over the cells k, interleaved
            auto timeOf = [&](const std::vector<std::vector<int>>& configs, const std::vector<size_t>& which) {
                std::vector<std::vector<double>> t(configs.size(), std::vector<double>(which.size(), 1e300));
                for (size_t k = 0; k < which.size(); k++)
                    for (int round = 0; round < rounds; round++)
                        for (size_t i = 0; i < configs.size(); i++)
                        {
                            CheckStop();
                            size_t c = (i + (size_t)round) % configs.size();
                            apply(configs[c]);
                            t[c][k] = std::min(t[c][k], BatchNs(cells[which[k]].op, cells[which[k]].iters));
                        }
                return t;
            };
            std::vector<size_t> all(cells.size());
            for (size_t k = 0; k < all.size(); k++) { all[k] = k; cells[k].iters = ItersFor(cells[k].op, batchNs); }
            auto t = timeOf({ saved, tuned }, all);
            std::vector<size_t> lost;
            std::string line = "large sizes, new / old:";
            for (size_t k = 0; k < all.size(); k++)
            {
                double r = t[1][k] / t[0][k];
                line += " " + cells[k].name + Fmt(" %.3f;", r);
                if (r > 1.03) lost.push_back(k);
            }
            log(line);
            // put back the changed settings one by one, the last tuned first
            for (size_t i = tasks.size(); i-- > 0 && !lost.empty();)
            {
                size_t idx = 0;
                for (const auto& s : Settings())
                {
                    if (std::string_view(s.Name) == tasks[i].name) break;
                    idx++;
                }
                if (idx >= tuned.size() || tuned[idx] == saved[idx]) continue;
                std::vector<int> back = tuned;
                back[idx] = saved[idx];
                auto p = timeOf({ tuned, back }, lost);
                double sum = 0;
                for (size_t k = 0; k < lost.size(); k++) sum += std::log(p[1][k] / p[0][k]);
                double g = std::exp(sum / (double)lost.size());
                bool keep = g * Margin < 1;
                log(std::string(tasks[i].name) + " put back to " + Tuning::Format(Settings()[idx], saved[idx]) + Fmt(": %.3f of the time there", g) + (keep ? " - kept back" : ""));
                if (keep)
                {
                    tuned = back;
                    auto again = timeOf({ saved, tuned }, lost);
                    std::vector<size_t> still;
                    for (size_t k = 0; k < lost.size(); k++)
                        if (again[1][k] / again[0][k] > 1.03) still.push_back(lost[k]);
                    lost = still;
                }
            }
            if (!lost.empty())
            {
                line = "large sizes still slower:";
                for (size_t k : lost) line += " " + cells[k].name;
                log(line);
            }
            apply(tuned);
        }
    }

    if (!(Compute(checkPairs, box->cfg) == before))
    {
        size_t i = 0;
        for (const auto& s : Settings())   // the kernel versions back; the thresholds were never published
        {
            if (!s.Field) s.SetValue(saved[i]);
            i++;
        }
        if (error) *error = "the results with the tuned settings differ from the previous ones: a bug - the settings restored";
        return false;
    }
    // the tuned thresholds published at once, over whatever else changed meanwhile
    const SettingsSnapshot tuned = box->cfg;
    SettingsSnapshot::Set([&](SettingsSnapshot& c) {
        for (const auto& s : Settings())
            if (s.Field) c.*s.Field = tuned.*s.Field;
    });
    return true;
}

}  // namespace fullnumerics
