#!/usr/bin/env python3
"""FullDecimal golden-vector generator (stage 2).

Writes deterministic vector files into FullDecimal/vectors/. Every case is produced by a reference
(Python's `decimal` module, i.e. libmpdec; exact integer arithmetic on gmpy2 where `decimal` cannot)
and verified by an independent naive implementation of the design's rules on Python integers (a port
of the stage 1a prototype's Reference.cs (removed at stage 11, in git history), extended to the other operations and modes). Any disagreement
stops the run with exit code 1: nothing is dropped silently.

Usage:  python gen_vectors.py [--out DIR] [--check]
        --check  generate and verify, but compare with the files on disk instead of writing them

The rules are those of docs/FULLDECIMAL_DESIGN.md (sections 2.5, 3.1-3.3). See README.md.
Clean room: the references are used by their outputs only; no library code is copied.
"""

import argparse
import decimal
import os
import random
import sys
from decimal import Decimal, Context

import gmpy2

VERSION = "1"
SEED = 20261221
SCALE_LIMIT = 2**30 - 64          # every operand and result scale stays within +-SCALE_LIMIT
DEFAULT_DIGITS = 19               # the default precision: one word (design 3.1, O2)

sys.set_int_max_str_digits(0)

MODES = [
    ("HalfEven", decimal.ROUND_HALF_EVEN),
    ("HalfUp", decimal.ROUND_HALF_UP),
    ("HalfDown", decimal.ROUND_HALF_DOWN),
    ("Down", decimal.ROUND_DOWN),
    ("Up", decimal.ROUND_UP),
    ("Floor", decimal.ROUND_FLOOR),
    ("Ceiling", decimal.ROUND_CEILING),
]
MODE_NAMES = [m for m, _ in MODES]
PY_MODE = dict(MODES)
DBZ = "!DivideByZero"

disagreements = []


class Mismatch(Exception):
    pass


# --------------------------------------------------------------------------------------------
# values: (m, s) = integer mantissa m times 10^(-s); text form "<m>e<-s>"
# --------------------------------------------------------------------------------------------

def nd(x):
    """Decimal digit count of |x|; 0 for 0 (as Reference.cs)."""
    return 0 if x == 0 else len(str(abs(x)))


def fmt(v):
    if isinstance(v, str):
        return v
    m, s = v
    return f"{m}e{-s}"


def to_dec(v):
    m, s = v
    return Decimal(f"{m}e{-s}")


def from_dec(d):
    t = d.as_tuple()
    if not isinstance(t.exponent, int):
        raise Mismatch(f"special value from decimal: {d!r}")
    m = int("".join(map(str, t.digits))) if t.digits else 0
    if t.sign and m != 0:
        m = -m                       # -0 maps to 0 with the same scale (D7)
    return (m, -t.exponent)


def check_scale(v):
    if isinstance(v, tuple) and abs(v[1]) > SCALE_LIMIT:
        raise Mismatch(f"scale out of range: {fmt(v)}")


def ctx(prec, mode=decimal.ROUND_HALF_EVEN):
    return Context(prec=prec, rounding=mode, Emax=decimal.MAX_EMAX, Emin=decimal.MIN_EMIN,
                   capitals=1, clamp=0, flags=[], traps=[])


def exact_ctx(mode=decimal.ROUND_HALF_EVEN):
    return ctx(decimal.MAX_PREC, mode)


# any accidental use of the thread's default context must be exact or fail loudly
decimal.setcontext(Context(prec=decimal.MAX_PREC, Emax=decimal.MAX_EMAX, Emin=decimal.MIN_EMIN,
                           traps=[decimal.InvalidOperation, decimal.Inexact, decimal.Rounded,
                                  decimal.Overflow, decimal.Underflow, decimal.DivisionByZero]))


def require_exact(c, what):
    for f in (decimal.Inexact, decimal.Rounded, decimal.InvalidOperation, decimal.DivisionByZero,
              decimal.Overflow, decimal.Underflow, decimal.Clamped):
        if c.flags[f]:
            raise Mismatch(f"{what}: unexpected {f.__name__}")


def require_valid(c, what):
    for f in (decimal.InvalidOperation, decimal.DivisionByZero, decimal.Overflow,
              decimal.Underflow, decimal.Clamped):
        if c.flags[f]:
            raise Mismatch(f"{what}: unexpected {f.__name__}")


# --------------------------------------------------------------------------------------------
# rounding on magnitudes (the naive reference)
# --------------------------------------------------------------------------------------------

def round_q(q, half_cmp, inexact, mode, neg):
    """q = truncated magnitude; half_cmp = sign(discarded - half unit); returns the rounded magnitude."""
    if not inexact:
        return q
    if mode == "Down":
        return q
    if mode == "Up":
        return q + 1
    if mode == "Floor":
        return q + 1 if neg else q
    if mode == "Ceiling":
        return q if neg else q + 1
    if mode == "HalfUp":
        return q + 1 if half_cmp >= 0 else q
    if mode == "HalfDown":
        return q + 1 if half_cmp > 0 else q
    if mode == "HalfEven":
        return q + 1 if half_cmp > 0 or (half_cmp == 0 and q % 2 == 1) else q
    raise ValueError(mode)


def sgn(x):
    return (x > 0) - (x < 0)


def cut_digits(c, k, mode, neg, sticky=False):
    """Drop k >= 1 low digits of magnitude c with the mode; sticky = a nonzero tail below them."""
    p = 10**k
    q, rem = divmod(c, p)
    h = sgn(2 * rem - p)
    if h == 0 and sticky:
        h = 1
    return round_q(q, h, rem != 0 or sticky, mode, neg)


# --------------------------------------------------------------------------------------------
# the naive reference (independent of `decimal`)
# --------------------------------------------------------------------------------------------

def ref_add(a, b):
    s = max(a[1], b[1])
    return (a[0] * 10**(s - a[1]) + b[0] * 10**(s - b[1]), s)


def ref_sub(a, b):
    return ref_add(a, (-b[0], b[1]))


def ref_mul(a, b):
    return (a[0] * b[0], a[1] + b[1])


def ref_cmp(a, b):
    """By sign, then the adjusted exponent (digits - scale), only then aligned (D5)."""
    sa, sb = sgn(a[0]), sgn(b[0])
    if sa != sb:
        return sgn(sa - sb)
    if sa == 0:
        return 0
    ea, eb = nd(a[0]) - a[1], nd(b[0]) - b[1]
    if ea != eb:
        return sa * sgn(ea - eb)
    return sgn(ref_sub(a, b)[0])


def ref_div(a, b):
    """Default-path division: a line-by-line port of Reference.Div (Reference.cs)."""
    P = DEFAULT_DIGITS
    if b[0] == 0:
        return DBZ
    ideal = a[1] - b[1]
    if a[0] == 0:
        return (0, ideal)
    neg = (a[0] < 0) != (b[0] < 0)
    n, d = abs(a[0]), abs(b[0])

    e = 0
    c, r = divmod(n, d)
    while r != 0 and (nd(c) < P or ideal + e < 0):
        e += 1
        c, r = divmod(n * 10**e, d)
    s = ideal + e

    dc = nd(c)
    target = max(P, max(0, dc - s))
    if dc > target:
        cut = dc - target
        c = cut_digits(c, cut, "HalfEven", neg, sticky=(r != 0))
        s -= cut
    elif r != 0:
        c = round_q(c, sgn(2 * r - d), True, "HalfEven", neg)
    if nd(c) > target and s > 0:      # a carry to 10^target; never left of the point
        c //= 10
        s -= 1

    if r == 0 and dc <= target:
        while s > ideal and c != 0 and c % 10 == 0:
            c //= 10
            s -= 1
    return (-c if neg else c, s)


def ref_divd(a, b, digits, mode):
    """Explicit path: exactly `digits` significant digits, any mode; exact results take the scale
    closest to the ideal one that fits `digits`."""
    if b[0] == 0:
        return DBZ
    ideal = a[1] - b[1]
    if a[0] == 0:
        return (0, ideal)
    neg = (a[0] < 0) != (b[0] < 0)
    n, d = abs(a[0]), abs(b[0])

    def q_at(e):
        return divmod(n * 10**e, d) if e >= 0 else divmod(n, d * 10**(-e))

    e = digits - (nd(n) - nd(d)) - 1
    while True:
        c, r = q_at(e)
        if nd(c) > digits:
            e -= 1
        elif nd(c) < digits and r != 0:
            e += 1
        else:
            break
    s = ideal + e
    if r == 0:
        while s < ideal and nd(c) < digits:       # exact: raise toward the ideal scale
            c *= 10
            s += 1
        while s > ideal and c % 10 == 0:          # exact: lower toward the ideal scale
            c //= 10
            s -= 1
    else:
        dd = d if e >= 0 else d * 10**(-e)
        c = round_q(c, sgn(2 * r - dd), True, mode, neg)
        if nd(c) > digits:                         # a carry to 10^digits
            c //= 10
            s -= 1
    return (-c if neg else c, s)


def ref_round(x, decimals, mode):
    m, s = x
    if decimals >= s:
        return (m * 10**(decimals - s), decimals)
    neg = m < 0
    c = cut_digits(abs(m), s - decimals, mode, neg)
    return (-c if neg else c, decimals)


def ref_roundsig(x, digits, mode):
    m, s = x
    k = nd(m) - digits
    if k <= 0:
        return x
    neg = m < 0
    c = cut_digits(abs(m), k, mode, neg)
    if nd(c) > digits:
        c //= 10
        k += 1
    return (-c if neg else c, s - k)


def ref_divrem(a, b):
    if b[0] == 0:
        return DBZ
    s = max(a[1], b[1])
    A, B = abs(a[0]) * 10**(s - a[1]), abs(b[0]) * 10**(s - b[1])
    q, r = divmod(A, B)
    if (a[0] < 0) != (b[0] < 0):
        q = -q
    if a[0] < 0:
        r = -r
    return ((q, 0), (r, s))


def isqrt_ref(x, digits, mode):
    """Square root to exactly `digits` digits in any mode, by exact integer arithmetic (gmpy2 isqrt).
    Exact roots take the scale closest to ceil(scale/2) that fits `digits`."""
    m, s = x
    if m < 0:
        raise ValueError("negative")
    ideal = -((-s) // 2)            # ceil(s / 2): the exponent floor(exp / 2)
    if m == 0:
        return (0, ideal)

    def root_at(t):
        j = 2 * t - s                # N = m * 10^j
        if j >= 0:
            N = m * 10**j
            R, rem = gmpy2.isqrt_rem(gmpy2.mpz(N))
            R = int(R)
            exact = rem == 0
            half = sgn(4 * N - (2 * R + 1)**2)
        else:
            p = 10**(-j)
            Nf, frac = divmod(m, p)
            R, rem = gmpy2.isqrt_rem(gmpy2.mpz(Nf))
            R = int(R)
            exact = rem == 0 and frac == 0
            half = sgn(4 * m - (2 * R + 1)**2 * p)
        return R, exact, half

    L = nd(m)
    t = digits - (L - s + 1) // 2
    while True:
        R, exact, half = root_at(t)
        if nd(R) > digits:
            t -= 1
        elif nd(R) < digits and not exact:
            t += 1
        else:
            break
    if exact:
        while t < ideal and nd(R) < digits:
            R *= 10
            t += 1
        while t > ideal and R % 10 == 0:
            R //= 10
            t -= 1
    else:
        R = round_q(R, half, True, mode, False)
        if nd(R) > digits:
            R //= 10
            t -= 1
    return (R, t)


def ceil_div(a, b):
    return -((-a) // b)


def strip_zeros(m, s):
    """m * 10^(-s) without the trailing zeros of m (m != 0)."""
    while m % 10 == 0:
        m //= 10
        s -= 1
    return m, s


def iroot_ref(x, n, digits, mode):
    """n-th root by exact integer arithmetic (gmpy2 iroot_rem), any mode; a negative x for an odd n.
    digits > 0: exactly `digits` digits, an exact root at the scale closest to ceil(scale/n) that fits.
    digits 0, the default path: an exact root of any length is exact (at the scale closest to
    ceil(scale/n) within max(19, its digits) digits); otherwise max(19, integer digits of the root)
    digits, HalfEven, a carry never rounds left of the point."""
    m, s = x
    neg = m < 0
    if neg and n % 2 == 0:
        raise ValueError("even root of a negative value")
    am = abs(m)
    ideal = ceil_div(s, n)
    if am == 0:
        return (0, ideal)

    def root_at(t):
        j = n * t - s                # N = |m| * 10^j
        if j >= 0:
            N = am * 10**j
            R, rem = gmpy2.iroot_rem(gmpy2.mpz(N), n)
            R = int(R)
            return R, rem == 0, sgn(2**n * N - (2 * R + 1)**n)
        p = 10**(-j)
        Nf, frac = divmod(am, p)
        R, rem = gmpy2.iroot_rem(gmpy2.mpz(Nf), n)
        R = int(R)
        return R, rem == 0 and frac == 0, sgn(2**n * am - (2 * R + 1)**n * p)

    ar = (nd(am) - 1 - s) // n       # the root's adjusted exponent
    if digits == 0:
        w = max(DEFAULT_DIGITS, ar + 1)
        m0, s0 = strip_zeros(am, s)
        if s0 % n == 0:
            r0, rem = gmpy2.iroot_rem(gmpy2.mpz(m0), n)
            if rem == 0:
                R, t = int(r0), s0 // n
                W = max(w, nd(R))
                while t < ideal and nd(R) < W:
                    R *= 10
                    t += 1
                return (-R if neg else R, t)
        t = w - 1 - ar
        R, exact, half = root_at(t)
        if nd(R) != w or exact:
            raise Mismatch(f"root default {fmt(x)} {n}: {R} at {t}")
        R = round_q(R, half, True, "HalfEven", neg)
        if nd(R) > w and t > 0:
            R //= 10
            t -= 1
        return (-R if neg else R, t)

    t = digits - 1 - ar
    R, exact, half = root_at(t)
    if nd(R) != digits:
        raise Mismatch(f"root {fmt(x)} {n} {digits}: {R} at {t}")
    if exact:
        while t > ideal and R % 10 == 0:
            R //= 10
            t -= 1
    else:
        R = round_q(R, half, True, mode, neg)
        if nd(R) > digits:
            R //= 10
            t -= 1
    return (-R if neg else R, t)


def pow_exact(x, n):
    m, s = x
    if n == 0:
        return (1, 0)
    return (m**n, n * s)


def pow_ref(x, n, digits, mode):
    """Integer power: exact for n >= 0 (rounded as RoundToPrecision with digits), 1 / x^|n| by the
    division rules for n < 0 (the default division with digits 0)."""
    if n >= 0:
        p = pow_exact(x, n)
        return p if digits == 0 else ref_roundsig(p, digits, mode)
    if x[0] == 0:
        return DBZ
    p = pow_exact(x, -n)
    return ref_div((1, 0), p) if digits == 0 else ref_divd((1, 0), p, digits, mode)


# --------------------------------------------------------------------------------------------
# the functions in every mode: MPFR with a Ziv loop on exact rational bounds (stage 9b)
# --------------------------------------------------------------------------------------------

from fractions import Fraction


def to_mpq(v):
    m, s = v
    return gmpy2.mpq(m, 10**s) if s >= 0 else gmpy2.mpq(m * 10**(-s))


def to_frac(v):
    m, s = v
    return Fraction(m, 10**s) if s >= 0 else Fraction(m * 10**(-s))


def pow10q(e):
    return gmpy2.mpq(10**e) if e >= 0 else gmpy2.mpq(1, 10**(-e))


def floor_log10_q(q):
    e = nd(q.numerator) - nd(q.denominator)
    while pow10q(e) > q:
        e -= 1
    while pow10q(e + 1) <= q:
        e += 1
    return e


def round_interval_q(lo, hi, digits, mode):
    """Every point of [lo, hi] rounds alike to `digits` digits (the value is no decimal and no
    midpoint): that rounding, else None."""
    if lo <= 0 <= hi:
        return None
    neg = hi < 0
    if neg:
        lo, hi = -hi, -lo
    t = digits - 1 - floor_log10_q(lo)
    sc = pow10q(t) * 2
    a, b = lo * sc, hi * sc               # exact floors (gmpy2.floor of an mpq is a 53-bit mpfr)
    hl, hh = int(a.numerator // a.denominator), int(b.numerator // b.denominator)
    if hl != hh:
        return None
    q, odd = divmod(hl, 2)
    q = round_q(q, 1 if odd else -1, True, mode, neg)
    if nd(q) > digits:
        q //= 10
        t -= 1
    return (-q if neg else q, t)


def mpfr_correct(name, args, digits, mode):
    """The correctly rounded decimal of a transcendental (or irrational) value by MPFR: the error
    bound covers the inputs' rounding to binary times the function's condition, plus its ulps."""
    bits = int(digits * 3.33) + 64
    for _ in range(14):
        with gmpy2.context(precision=bits, emax=gmpy2.get_emax_max(), emin=gmpy2.get_emin_min()):
            xs = [gmpy2.mpfr(to_mpq(a)) for a in args]
            if name == "exp":
                v = gmpy2.exp(xs[0]); cond = abs(float(xs[0])) + 2
            elif name in ("ln", "log10", "log2"):
                v = {"ln": gmpy2.log, "log10": gmpy2.log10, "log2": gmpy2.log2}[name](xs[0])
                cond = 1 / max(abs(float(gmpy2.log(xs[0]))), 1e-300) + 2
            elif name == "logb":
                lx, lb = gmpy2.log(xs[0]), gmpy2.log(xs[1])
                v = lx / lb
                cond = 1 / max(abs(float(lx)), 1e-300) + 1 / max(abs(float(lb)), 1e-300) + 4
            elif name == "powf":
                v = xs[0] ** xs[1]
                y = abs(float(xs[1]))
                cond = y + y * abs(float(gmpy2.log(xs[0]))) + 4
            elif name in TRIG_COND:
                v, cond = TRIG_COND[name](xs)
            else:
                raise ValueError(name)
            vq = gmpy2.mpq(v)
        cb = int(gmpy2.ceil(gmpy2.log2(gmpy2.mpfr(cond)))) if gmpy2.is_finite(gmpy2.mpfr(cond)) else bits
        if bits - 10 - cb < 8:               # the condition eats the bits: no decision at all
            bits *= 2
            continue
        err = abs(vq) * gmpy2.mpq(1, 2**(bits - 10 - cb))
        r = round_interval_q(vq - err, vq + err, digits, mode)
        if r is not None:
            return r
        bits *= 2
    raise Mismatch(f"mpfr {name} {[fmt(a) for a in args]} {digits} {mode}: undecided")


def strip_to(m, s, min_scale):
    while s > min_scale and m % 10 == 0 and m != 0:
        m //= 10
        s -= 1
    return m, s


def frac_to_decimal(f):
    """A Fraction with denominator 2^a 5^b as (mantissa, scale), else None."""
    d = f.denominator
    a = b = 0
    while d % 2 == 0:
        d //= 2
        a += 1
    while d % 5 == 0:
        d //= 5
        b += 1
    if d != 1:
        return None
    sc = max(a, b)
    return (f.numerator * 10**sc // f.denominator, sc)


def fn_ref(name, x, digits, mode):
    """Exp, Ln, Log10, Log2 (exact cases first: exp(0) = 1, ln(1) = 0, log10(10^k) = k, log2(2^k) = k,
    all at scale 0), else MPFR correctly rounded."""
    X = to_frac(x)
    if name == "exp" and X == 0:
        return (1, 0)
    if name == "ln" and X == 1:
        return (0, 0)
    k = None
    if name == "log10":
        m0, s0 = strip_zeros(x[0], x[1])
        if m0 == 1:
            k = -s0
    if name == "log2" and X.numerator & (X.numerator - 1) == 0 and X.denominator & (X.denominator - 1) == 0:
        k = X.numerator.bit_length() - X.denominator.bit_length()
    if k is not None:                         # exact: rounded only when longer than `digits`
        return (k, 0) if nd(k) <= digits else ref_roundsig((k, 0), digits, mode)
    return mpfr_correct(name, [x], digits, mode)


def _q(a, b):
    """|a / b| in MPFR (a condition may lie far beyond double: sin of 3E+1000 has one near 2^3326);
    infinite when b is 0."""
    if b == 0:
        return gmpy2.inf()
    return abs(a / b)


def _t1(f, d):
    """(f(x), the relative condition |x f'(x) / f(x)| + 2) for one argument."""
    def g(xs):
        x = xs[0]
        v = f(x)
        return v, _q(x * d(x, v), v) + 2
    return g


TRIG_COND = {
    "sin": _t1(gmpy2.sin, lambda x, v: gmpy2.cos(x)),
    "cos": _t1(gmpy2.cos, lambda x, v: gmpy2.sin(x)),
    "tan": _t1(gmpy2.tan, lambda x, v: 1 + v * v),
    "asin": _t1(gmpy2.asin, lambda x, v: 1 / gmpy2.sqrt(1 - x * x) if abs(x) < 1 else gmpy2.mpfr(1e300)),
    "acos": _t1(gmpy2.acos, lambda x, v: 1 / gmpy2.sqrt(1 - x * x) if abs(x) < 1 else gmpy2.mpfr(1e300)),
    "atan": _t1(gmpy2.atan, lambda x, v: 1 / (1 + x * x)),
    "sinh": _t1(gmpy2.sinh, lambda x, v: gmpy2.cosh(x)),
    "cosh": _t1(gmpy2.cosh, lambda x, v: gmpy2.sinh(x)),
    "tanh": _t1(gmpy2.tanh, lambda x, v: 1 - v * v),
    "asinh": _t1(gmpy2.asinh, lambda x, v: 1 / gmpy2.sqrt(1 + x * x)),
    "acosh": _t1(gmpy2.acosh, lambda x, v: 1 / gmpy2.sqrt(x * x - 1) if x > 1 else gmpy2.mpfr(1e300)),
    "atanh": _t1(gmpy2.atanh, lambda x, v: 1 / (1 - x * x)),
    "atan2": lambda xs: (lambda v: (v, 2 * _q(xs[0] * xs[1], (xs[0] * xs[0] + xs[1] * xs[1]) * v) + 2))(gmpy2.atan2(xs[0], xs[1])),
    "pi": lambda xs: (gmpy2.const_pi(), 2),
    "e": lambda xs: (gmpy2.exp(1), 2),
}

TRIG_ZERO = {"sin": (0, 0), "tan": (0, 0), "asin": (0, 0), "atan": (0, 0), "sinh": (0, 0), "tanh": (0, 0),
             "asinh": (0, 0), "atanh": (0, 0), "cos": (1, 0), "cosh": (1, 0)}


def trig_ref(name, args, digits, mode):
    """Trigonometry, the inverse and hyperbolic functions, atan2, pi and e: exact only at the trivial
    points (sin 0 = 0, cos 0 = 1, acos 1 = 0, acosh 1 = 0, atan2(0, x >= 0) = 0, ...; scale 0), else
    correctly rounded by MPFR."""
    X = [to_frac(a) for a in args]
    if name in TRIG_ZERO and X[0] == 0:
        return TRIG_ZERO[name]
    if name in ("acos", "acosh") and X[0] == 1:
        return (0, 0)
    if name == "atan2" and X[0] == 0 and X[1] >= 0:
        return (0, 0)
    return mpfr_correct(name, args, digits, mode)


def logb_ref(x, b, digits, mode):
    X, B = to_frac(x), to_frac(b)
    if X == 1:
        return (0, 0)
    with gmpy2.context(precision=400, emax=gmpy2.get_emax_max(), emin=gmpy2.get_emin_min()):
        approx = gmpy2.log(to_mpq(x)) / gmpy2.log(to_mpq(b))
    fr = Fraction(*approx.as_integer_ratio()).limit_denominator(1 << 20)
    p, q = fr.numerator, fr.denominator
    size_x = max(X.numerator.bit_length(), X.denominator.bit_length())
    size_b = max(B.numerator.bit_length(), B.denominator.bit_length())
    if frac_to_decimal(Fraction(1, q)) is not None and abs(p) * size_b + q * size_x < 8_000_000:
        if X**q == B**p:
            m, s = frac_to_decimal(fr)
            m, s = strip_to(m, s, 0)
            return (m, s) if nd(m) <= digits else ref_roundsig((m, s), digits, mode)
    return mpfr_correct("logb", [x, b], digits, mode)


def powf_ref(x, y, digits, mode):
    """Pow(x, y) with y a FullDecimal: integral y as the integer power; 0^y for y > 0 is 0 at scale
    ceil(y * scale(x)); an exact rational power that is a finite decimal is exact at the scale closest
    to ceil(y * scale(x)) within max(19, its digits) (digits 0) or `digits`; else correctly rounded
    (digits 0: 19 digits, HalfEven)."""
    X, Y = to_frac(x), to_frac(y)
    if Y.denominator == 1:
        return pow_ref(x, int(Y), digits, mode)
    ideal_f = -((-Y * x[1]) // 1)
    if X == 0:
        return DBZ if Y < 0 else (0, int(ideal_f))
    a, q = Y.numerator, Y.denominator
    num, den = X.numerator, X.denominator
    if X == 1:                                   # 1 to any power: exact (q may be 10^19, beyond iroot)
        k = 1
        limit = max(DEFAULT_DIGITS, k) if digits == 0 else digits
        pad = max(0, min(int(ideal_f), limit - k))
        return (10**pad, pad)
    if q <= max(num.bit_length(), den.bit_length(), 1) or (num == 1 and den == 1):
        rn, ok1 = gmpy2.iroot(gmpy2.mpz(num), q)
        rd, ok2 = gmpy2.iroot(gmpy2.mpz(den), q)
        if ok1 and ok2:
            dec = frac_to_decimal(Fraction(int(rn), int(rd)) ** a)
            if dec is not None:
                m0, s0 = strip_zeros(*dec) if dec[0] != 0 else dec
                k = nd(m0)
                limit = max(DEFAULT_DIGITS, k) if digits == 0 else digits
                if k > limit:
                    return ref_roundsig((m0, s0), digits, mode)
                pad = min(int(ideal_f) - s0, limit - k)
                if pad > 0:
                    m0 *= 10**pad
                    s0 += pad
                return (m0, s0)
    return mpfr_correct("powf", [x, y], digits or DEFAULT_DIGITS, mode if digits else "HalfEven")


# --------------------------------------------------------------------------------------------
# the Python decimal side
# --------------------------------------------------------------------------------------------

def py_binary_exact(op, a, b):
    c = exact_ctx()
    r = getattr(c, op)(to_dec(a), to_dec(b))
    require_exact(c, op)
    return from_dec(r)


def py_cmp(a, b):
    c = exact_ctx()
    r = c.compare(to_dec(a), to_dec(b))
    require_exact(c, "compare")
    return int(r)


def py_div(a, b):
    """Default path: prec = max(19, digits of the integer quotient), HalfEven. Python rounds a carry
    past the units digit to prec digits with a positive exponent; the rule (A1) keeps the units
    digit: the value is then the quotient rounded to an integer, which is 10^k, so it is re-expressed
    at exponent 0 (an exact quantize)."""
    if b[0] == 0:
        return DBZ
    e = exact_ctx()
    qi = e.divide_int(to_dec(a).copy_abs(), to_dec(b).copy_abs())
    require_exact(e, "divide_int")
    int_digits = nd(from_dec(qi)[0])
    prec = max(DEFAULT_DIGITS, int_digits)
    c = ctx(prec)
    r = c.divide(to_dec(a), to_dec(b))
    require_valid(c, "divide")
    if c.flags[decimal.Inexact] and r.as_tuple().exponent > 0:
        q = exact_ctx()
        r = q.quantize(r, Decimal(1))
        require_exact(q, "quantize after carry")
    return from_dec(r)


def py_divd(a, b, digits, mode):
    if b[0] == 0:
        return DBZ
    c = ctx(digits, PY_MODE[mode])
    r = c.divide(to_dec(a), to_dec(b))
    require_valid(c, "divide")
    return from_dec(r)


def py_round(x, decimals, mode):
    c = exact_ctx(PY_MODE[mode])
    r = c.quantize(to_dec(x), Decimal(f"1e{-decimals}"))
    require_valid(c, "quantize")
    return from_dec(r)


def py_roundsig(x, digits, mode):
    c = ctx(digits, PY_MODE[mode])
    r = c.plus(to_dec(x))
    require_valid(c, "plus")
    return from_dec(r)


def py_divrem(a, b):
    if b[0] == 0:
        return DBZ
    c = exact_ctx()
    q, r = c.divmod(to_dec(a), to_dec(b))
    require_exact(c, "divmod")
    return (from_dec(q), from_dec(r))


def py_func(name, x, digits):
    c = ctx(digits)
    r = getattr(c, name)(to_dec(x))
    require_valid(c, name)
    return from_dec(r)


# a second check for exp / ln / sqrt (HalfEven): MPFR with spare bits; the result must be within half
# an ulp of the MPFR value plus MPFR's error bound. Near-ties that this cannot decide are counted.
undecided_mpfr = {"exp": 0, "ln": 0, "sqrt": 0}


def mpfr_check(name, x, digits, got):
    bits = int((digits + nd(x[0]) + abs(x[1]) + 30) * 3.33) + 64
    with gmpy2.context(precision=bits, emax=gmpy2.get_emax_max(), emin=gmpy2.get_emin_min()):
        xv = gmpy2.mpfr(gmpy2.mpq(x[0], 10**x[1]) if x[1] >= 0 else x[0] * 10**(-x[1]))
        v = {"exp": gmpy2.exp, "ln": gmpy2.log, "sqrt": gmpy2.sqrt}[name](xv)
        if gmpy2.is_zero(v):
            ok = got[0] == 0
            if not ok:
                raise Mismatch(f"mpfr {name}({fmt(x)}) is 0, decimal gives {fmt(got)}")
            return
        vq = gmpy2.mpq(v)
    g = gmpy2.mpq(got[0], 10**got[1]) if got[1] >= 0 else gmpy2.mpq(got[0] * 10**(-got[1]))
    ulp = gmpy2.mpq(1, 10**got[1]) if got[1] >= 0 else gmpy2.mpq(10**(-got[1]))
    if name == "ln":                 # absolute error: from rounding x (relative) and the log itself
        err = (abs(vq) + 1) * gmpy2.mpq(1, 2**(bits - 12))
    else:                            # relative error; exp amplifies the error of x by |x|
        ax = abs(gmpy2.mpq(xv))
        err = abs(vq) * (1 + ax) * gmpy2.mpq(1, 2**(bits - 12))
    diff = abs(vq - g)
    if diff > ulp / 2 + err:
        raise Mismatch(f"mpfr {name}({fmt(x)}, {digits}): decimal {fmt(got)} off by {float(diff / ulp):.3f} ulp")
    if diff > ulp / 2 - err and got[0] != 0:
        undecided_mpfr[name] += 1


# --------------------------------------------------------------------------------------------
# case evaluation: reference result + verification
# --------------------------------------------------------------------------------------------

def agree(what, py, ref):
    if py != ref:
        msg = f"{what}: decimal {show(py)}, reference {show(ref)}"
        disagreements.append(msg)
        print("DISAGREEMENT", msg, file=sys.stderr)


def show(v):
    if isinstance(v, tuple) and len(v) == 2 and isinstance(v[0], tuple):
        return f"{fmt(v[0])} {fmt(v[1])}"
    if isinstance(v, int):
        return str(v)
    return fmt(v)


def case_binary(op, a, b):
    check_scale(a); check_scale(b)
    if op == "add":
        py, ref = py_binary_exact("add", a, b), ref_add(a, b)
    elif op == "sub":
        py, ref = py_binary_exact("subtract", a, b), ref_sub(a, b)
    elif op == "mul":
        py, ref = py_binary_exact("multiply", a, b), ref_mul(a, b)
    elif op == "div":
        py, ref = py_div(a, b), ref_div(a, b)
    elif op == "cmp":
        py, ref = py_cmp(a, b), ref_cmp(a, b)
        agree(f"cmp {fmt(a)} {fmt(b)}", py, ref)
        return f"cmp {fmt(a)} {fmt(b)} {py}"
    elif op == "rem":
        d = py_divrem(a, b)
        py = d if d == DBZ else d[1]
        r = ref_divrem(a, b)
        ref = r if r == DBZ else r[1]
    elif op == "divrem":
        py, ref = py_divrem(a, b), ref_divrem(a, b)
        agree(f"divrem {fmt(a)} {fmt(b)}", py, ref)
        if py == DBZ:
            return f"divrem {fmt(a)} {fmt(b)} {DBZ}"
        check_scale(py[1])
        return f"divrem {fmt(a)} {fmt(b)} {fmt(py[0])} {fmt(py[1])}"
    else:
        raise ValueError(op)
    agree(f"{op} {fmt(a)} {fmt(b)}", py, ref)
    check_scale(py)
    return f"{op} {fmt(a)} {fmt(b)} {fmt(py)}"


def case_divd(a, b, digits, mode):
    check_scale(a); check_scale(b)
    py, ref = py_divd(a, b, digits, mode), ref_divd(a, b, digits, mode)
    agree(f"divd {fmt(a)} {fmt(b)} {digits} {mode}", py, ref)
    check_scale(py)
    return f"divd {fmt(a)} {fmt(b)} {digits} {mode} {fmt(py)}"


def case_round(x, decimals, mode):
    check_scale(x)
    py, ref = py_round(x, decimals, mode), ref_round(x, decimals, mode)
    agree(f"round {fmt(x)} {decimals} {mode}", py, ref)
    check_scale(py)
    return f"round {fmt(x)} {decimals} {mode} {fmt(py)}"


def case_roundsig(x, digits, mode):
    check_scale(x)
    py, ref = py_roundsig(x, digits, mode), ref_roundsig(x, digits, mode)
    agree(f"roundsig {fmt(x)} {digits} {mode}", py, ref)
    check_scale(py)
    return f"roundsig {fmt(x)} {digits} {mode} {fmt(py)}"


def case_sqrt(x, digits, mode):
    check_scale(x)
    ref = isqrt_ref(x, digits, mode)
    if mode == "HalfEven":
        py = py_func("sqrt", x, digits)
        agree(f"sqrt {fmt(x)} {digits}", py, ref)
        mpfr_check("sqrt", x, digits, py)
    check_scale(ref)
    return f"sqrt {fmt(x)} {digits} {mode} {fmt(ref)}"


def mpfr_root_check(x, n, got):
    """The root lies within half an ulp of got (HalfEven), by MPFR with spare bits."""
    if got[0] == 0:
        return
    bits = int((nd(got[0]) + nd(x[0]) + abs(x[1]) + 30) * 3.33) + 64
    with gmpy2.context(precision=bits, emax=gmpy2.get_emax_max(), emin=gmpy2.get_emin_min()):
        xv = gmpy2.mpfr(gmpy2.mpq(x[0], 10**x[1]) if x[1] >= 0 else x[0] * 10**(-x[1]))
        vq = gmpy2.mpq(gmpy2.rootn(xv, n))
    g = gmpy2.mpq(got[0], 10**got[1]) if got[1] >= 0 else gmpy2.mpq(got[0] * 10**(-got[1]))
    ulp = gmpy2.mpq(1, 10**got[1]) if got[1] >= 0 else gmpy2.mpq(10**(-got[1]))
    err = abs(vq) * gmpy2.mpq(1, 2**(bits - 12))
    diff = abs(vq - g)
    if diff > ulp / 2 + err:
        raise Mismatch(f"mpfr root({fmt(x)}, {n}): {fmt(got)} off by {float(diff / ulp):.3f} ulp")


def case_root(x, n, digits, mode):
    check_scale(x)
    ref = iroot_ref(x, n, digits, mode)
    if n == 2 and digits > 0:
        agree(f"root/sqrt {fmt(x)} {digits} {mode}", ref, isqrt_ref(x, digits, mode))
    if n == 2 and digits > 0 and mode == "HalfEven":
        agree(f"root/decimal {fmt(x)} {digits}", py_func("sqrt", x, digits), ref)
    if mode == "HalfEven":
        mpfr_root_check(x, n, ref)
    check_scale(ref)
    return f"root {fmt(x)} {n} {digits} {mode} {fmt(ref)}"


def case_pow(x, n, digits, mode):
    check_scale(x)
    ref = pow_ref(x, n, digits, mode)
    if ref != DBZ:
        check_scale(ref)
        # decimal: an integral power is exact or rounded once by the mode; with digits 0 only
        # n >= 0 (exact) compares, the negative default path follows the division rule
        if digits > 0 and (n >= 0 or mode == "HalfEven"):
            c = ctx(digits, PY_MODE[mode])
            py = from_dec(c.power(to_dec(x), n))
            if n >= 0:
                agree(f"pow {fmt(x)} {n} {digits} {mode}", py, ref)
            elif to_dec(py) != to_dec(ref):
                agree(f"pow {fmt(x)} {n} {digits} {mode} (value)", py, ref)
    return f"pow {fmt(x)} {n} {digits} {mode} {fmt(ref)}"


def case_fn(name, x, digits, mode):
    check_scale(x)
    ref = fn_ref(name, x, digits, mode)
    if mode == "HalfEven" and name in ("exp", "ln", "log10"):
        agree(f"{name} {fmt(x)} {digits}", py_func(name, x, digits), ref)
    check_scale(ref)
    return f"{name} {fmt(x)} {digits} {mode} {fmt(ref)}"


def case_logb(x, b, digits, mode):
    check_scale(x); check_scale(b)
    ref = logb_ref(x, b, digits, mode)
    check_scale(ref)
    return f"logb {fmt(x)} {fmt(b)} {digits} {mode} {fmt(ref)}"


def case_powf(x, y, digits, mode):
    check_scale(x); check_scale(y)
    ref = powf_ref(x, y, digits, mode)
    if ref != DBZ:
        check_scale(ref)
    return f"powf {fmt(x)} {fmt(y)} {digits} {mode} {fmt(ref)}"


def case_trig(name, args, digits, mode):
    for a in args:
        check_scale(a)
    ref = trig_ref(name, args, digits, mode)
    check_scale(ref)
    return " ".join([name] + [fmt(a) for a in args] + [str(digits), mode, fmt(ref)])


def case_func(name, x, digits):
    check_scale(x)
    py = py_func(name, x, digits)
    mpfr_check(name, x, digits, py)
    return f"{name} {fmt(x)} {digits} HalfEven {fmt(py)}"


# --------------------------------------------------------------------------------------------
# operand distributions
# --------------------------------------------------------------------------------------------

BOUNDARIES = [2**32, 2**63, 2**64, 2**96, 10**19, 10**28, 2**128]


def rand_mantissa(rnd, digits, nines=False):
    first = str(rnd.randint(1, 9))
    if nines:
        rest = "".join("9" if rnd.random() < 0.3 else str(rnd.randint(0, 9)) for _ in range(digits - 1))
    else:
        rest = "".join(str(rnd.randint(0, 9)) for _ in range(digits - 1))
    return int(first + rest)


def signed(rnd, m):
    return -m if rnd.random() < 0.5 else m


def money(rnd):
    digits = min(28, int(rnd.choice([1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15, 19, 20, 24, 28]) * rnd.uniform(0.5, 1)) or 1)
    m = rand_mantissa(rnd, digits)
    if rnd.random() < 0.15:
        m = int(str(m)[:max(1, digits - 2)] + "00")   # trailing zeros
        m = int(str(m)[:28])
    return (signed(rnd, m), rnd.randint(0, 8))


def boundary(rnd):
    base = rnd.choice(BOUNDARIES)
    m = base + rnd.randint(-3, 3)
    return (signed(rnd, m), rnd.choice([0, 0, 1, 2, 4, 8, 19, 28, -1, -3]))


def general(rnd, max_digits=40, min_scale=-5, max_scale=30):
    kind = rnd.randrange(20)
    scale = rnd.randint(min_scale, max_scale)
    if kind == 0:
        return (0, scale)
    if kind == 1:
        return boundary(rnd)
    if kind == 2:
        return (signed(rnd, 10**rnd.randrange(min(30, max_digits))), scale)
    digits = rnd.randint(1, max_digits)
    m = rand_mantissa(rnd, digits, nines=rnd.random() < 0.3)
    if rnd.random() < 0.2:
        m *= 10**rnd.randint(1, 3)
    return (signed(rnd, m), scale)


def large(rnd, lo=40, hi=2000):
    import math
    digits = int(math.exp(rnd.uniform(math.log(lo), math.log(hi))))
    m = rand_mantissa(rnd, digits, nines=rnd.random() < 0.3)
    return (signed(rnd, m), rnd.randint(-30, digits + 30))


def zero(rnd):
    return (0, rnd.choice([0, 1, 2, 5, 8, 19, 28, 40, -1, -3, -20]))


def negscale(rnd):
    return (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 25))), rnd.randint(-25, -1))


def nonzero(rnd, gen):
    while True:
        v = gen(rnd)
        if v[0] != 0:
            return v


def edge_pool():
    pool = [(0, 0), (0, 2), (0, -3), (0, 28), (1, 0), (-1, 0), (1, 2), (-1, 2), (1, -3), (5, 1), (-5, 1)]
    for base in BOUNDARIES:
        for dlt in (-1, 0, 1):
            for s in (0, 4, 19, 28, -2):
                pool.append((base + dlt, s))
                pool.append((-(base + dlt), s))
    return pool


EXTREME = SCALE_LIMIT


# --------------------------------------------------------------------------------------------
# files
# --------------------------------------------------------------------------------------------

class Out:
    def __init__(self, op, rule, line, reference, status):
        self.op, self.rule, self.line, self.reference, self.status = op, rule, line, reference, status
        self.body = []
        self.count = 0
        self.seen = set()

    def section(self, name):
        self.body.append(f"# section: {name}")

    def add(self, text):
        if text in self.seen:
            return
        self.seen.add(text)
        self.body.append(text)
        self.count += 1

    def render(self):
        head = [
            f"# FullDecimal golden vectors: {self.op}",
            f"# generator: FullDecimal/tools/gen_vectors.py version {VERSION}, seed {SEED} "
            f"(per-file stream: random.Random('{SEED}:{self.op}'))",
            f"# references: Python {sys.version.split()[0]} decimal (libmpdec {decimal.__libmpdec_version__}), "
            f"gmpy2 {gmpy2.version()} ({gmpy2.mp_version()}, {gmpy2.mpfr_version()})",
            f"# produced by: {self.reference}",
        ]
        head += [f"# rule: {r}" for r in self.rule]
        head += [
            f"# line: {self.line}",
            "# numbers: <signed integer mantissa>e<exponent>, exponent = -scale; no sign on zero",
            f"# status: {self.status}",
            f"# cases: {self.count}",
        ]
        return "\n".join(head + self.body) + "\n"


def binary_sections(rnd, out, op, sizes, allow_zero_b=True):
    """The common operand sections for a binary op; sizes scales the counts."""
    def b_gen(g):
        return (lambda r: g(r)) if allow_zero_b else (lambda r: nonzero(r, g))

    out.section("edge pool pairs (zeros, +-1, 2^32, 2^63, 2^64, 2^96, 10^19, 10^28, 2^128 +-1 at various scales)")
    pool = edge_pool()
    for _ in range(sizes["edge"]):
        a, b = rnd.choice(pool), rnd.choice(pool)
        if not allow_zero_b and b[0] == 0:
            continue
        out.add(case_binary(op, a, b))
    out.section("compact boundaries: crossing 2^64, 2^96, 10^19, 10^28 by +-1 and few")
    for base in BOUNDARIES:
        for s in (0, 2, 19):
            for dlt in (-3, -1, 0, 1, 2):
                out.add(case_binary(op, (base + dlt, s), (1, 0) if op != "mul" else (2, 0)))
                out.add(case_binary(op, (-(base + dlt), s), (rnd.randint(1, 5), s)))
            out.add(case_binary(op, (base - 1, s), (base - 1, s)))
    out.section("money-like: <= 28 digits, scales 0..8")
    for _ in range(sizes["money"]):
        out.add(case_binary(op, money(rnd), b_gen(money)(rnd)))
    out.section("boundary-sized operands with random partners")
    for _ in range(sizes["boundary"]):
        out.add(case_binary(op, boundary(rnd), b_gen(general)(rnd)))
        out.add(case_binary(op, general(rnd), b_gen(boundary)(rnd)))
    out.section("general: up to 40 digits, scales -5..30, trailing zeros, nines")
    for _ in range(sizes["general"]):
        out.add(case_binary(op, general(rnd), b_gen(general)(rnd)))
    out.section("zeros with various scales, signs of the partner")
    for _ in range(sizes["zero"]):
        out.add(case_binary(op, zero(rnd), b_gen(general)(rnd)))
        if allow_zero_b:
            out.add(case_binary(op, general(rnd), zero(rnd)))
    out.section("negative scales (1e3 = scale -3)")
    for _ in range(sizes["neg"]):
        out.add(case_binary(op, negscale(rnd), b_gen(general)(rnd)))
        out.add(case_binary(op, general(rnd), b_gen(negscale)(rnd)))
    out.section("scale differences > 19 (alignment past one word), up to 400")
    for _ in range(sizes["wide"]):
        a = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 30))), rnd.randint(-10, 10))
        diff = rnd.choice([20, 21, 25, 38, 39, 40, 57, 60, 100, rnd.randint(20, 400)])
        b = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 30))), a[1] + diff)
        if rnd.random() < 0.5:
            a, b = b, a
        out.add(case_binary(op, a, b))
    out.section("large: 40..2000 digits")
    for _ in range(sizes["large"]):
        a = large(rnd)
        b = large(rnd) if rnd.random() < 0.6 else general(rnd)
        if not allow_zero_b and b[0] == 0:
            b = (1, 0)
        out.add(case_binary(op, a, b))
        if op in ("div", "rem", "divrem"):
            out.add(case_binary(op, a, nonzero(rnd, general)))


def extreme_section(rnd, out, op):
    out.section(f"extreme scales: +-(2^30 - 64) = +-{EXTREME}")
    E = EXTREME
    pairs = [((1, E), (1, E)), ((-7, E), (3, E)), ((123456789, -E), (987654321, -E)),
             ((5, E), (0, E)), ((1, -E), (-1, -E))]
    if op == "mul":
        pairs = [((1, E), (1, 0)), ((-7, E), (3, 0)), ((12345, -E), (6789, 0)), ((3, E), (7, -E)),
                 ((0, E), (5, 0)), ((99, -E + 5), (11, -5)), ((2**96 - 1, E), (2**96 - 1, 0))]
    if op == "cmp":
        pairs += [((1, E), (1, -E)), ((1, -E), (1, E)), ((-1, E), (1, -E)), ((10**30, E), (1, E - 30)),
                  ((1, E), (0, 0)), ((0, E), (0, -E)), ((15, E), (150, E))]
    if op == "div":
        pairs = [((1, E), (1, E)), ((-7, E), (7, E)), ((10**25, E), (5, E)), ((1, -E), (1, -E)),
                 ((6, E), (3, 0)), ((0, E), (3, 0)), ((0, -E), (3, 0)), ((10, E - 1), (4, 0))]
    if op in ("rem", "divrem"):
        pairs = [((7, E), (3, E)), ((-7, E), (3, E)), ((1, -E), (7, -E)), ((10**30 + 7, E), (10**10, E))]
    for a, b in pairs:
        out.add(case_binary(op, a, b))


def gen_exact(op):
    rnd = random.Random(f"{SEED}:{op}")
    sym = {"add": "+", "sub": "-", "mul": "*"}[op]
    rule = [f"exact (D1): {sym} without rounding; result scale = "
            + ("max(scale(a), scale(b))" if op != "mul" else "scale(a) + scale(b)")
            + "; zero results keep that scale, no sign"]
    out = Out(op, rule, f"{op} a b result",
              "decimal with prec = MAX_PREC, traps off, Inexact/Rounded verified clear; "
              "verified by the naive integer reference", "consumed from stage 4 (skeleton core)")
    out.section("hand-picked")
    hp = [((15, 1), (150, 2)), ((1, 0), (-1, 0)), ((5, 1), (-5, 1)), ((0, 2), (0, 5)), ((1, -3), (1, 0)),
          ((1, 25), (1, 0)), ((150, 2), (1, 0)), ((-0, 3), (-7, 1)), ((10**19 - 1, 0), (1, 0)),
          ((2**96 - 1, 0), (1, 0)), ((2**64 - 1, 0), (1, 0)), ((-(2**96), 0), (1, 0)),
          ((2**48, 0), (2**48, 0)), ((2**64 - 1, 0), (2**64 - 1, 0)), ((2**96 - 1, 0), (2**96 - 1, 0)),
          ((10**14, 7), (10**14, 7)), ((99999999999999, 10), (-99999999999999, 10)),
          ((1, 10), (0, 3)), ((1, 0), (1, 40)), ((-1, 40), (1, -40))]
    for a, b in hp:
        out.add(case_binary(op, a, b))
    sizes = dict(edge=300, money=1200, boundary=200, general=700, zero=60, neg=120, wide=250, large=80)
    binary_sections(rnd, out, op, sizes)
    extreme_section(rnd, out, op)
    return out


SAMPLES = [  # Checks.Samples() of the stage 1a prototype (in git history): dividend, divisor, expected
    ("1", "3", "0.3333333333333333333"),
    ("2", "3", "0.6666666666666666667"),
    ("10", "4", "2.5"),
    ("1.00", "1", "1.00"),
    ("6.0", "2", "3.0"),
    ("2.0", "1.0", "2"),
    ("1", "4", "0.25"),
    ("12345678901234567890123", "1", "12345678901234567890123"),
    ("12345678901234567890123", "1.0", "12345678901234567890123"),
    ("100", "3", "33.33333333333333333"),
    ("1E+30", "3", "333333333333333333333333333333"),
    ("1", "30", "0.03333333333333333333"),
    ("9999999999999999999.5", "1", "10000000000000000000"),
    ("0.00", "1", "0.00"),
]


def parse_text(t):
    return from_dec(Decimal(t))


def gen_div():
    rnd = random.Random(f"{SEED}:div")
    rule = ["default path (operator /, design 3.2): working precision = max(19, integer digits of the quotient);",
            "never round left of the point (A1); HalfEven; exact when the quotient fits the working precision (D3),",
            "then the ideal scale scale(a) - scale(b), raised only as needed; a rounding carry to 10^k keeps scale >= 0;",
            "a zero dividend gives zero at the ideal scale; a zero divisor (also 0/0) throws"]
    out = Out("div", rule, "div a b result   (result = !DivideByZero when b is zero)",
              "decimal with prec = max(19, digits of divide_int(|a|, |b|)), ROUND_HALF_EVEN; when the result is Inexact "
              "with a positive exponent (a carry past the units digit) it is quantized to exponent 0 (exact); "
              "verified by a line-by-line port of Reference.Div (Reference.cs)",
              "consumed from stage 7 (division)")
    out.section("Checks.Samples() from the prototype (must reproduce exactly), and negated dividends")
    for x, y, expected in SAMPLES:
        a, b = parse_text(x), parse_text(y)
        line = case_binary("div", a, b)
        if py_div(a, b) != parse_text(expected):
            raise Mismatch(f"sample {x} / {y}: got {fmt(py_div(a, b))}, expected {expected}")
        out.add(line)
        if a[0] != 0:
            out.add(case_binary("div", (-a[0], a[1]), b))
            out.add(case_binary("div", a, (-b[0], b[1])))
    out.section("A1: quotients with many integer digits (never rounded left of the point)")
    for k in (19, 20, 21, 23, 28, 29, 38, 40, 57, 77, 100, 200):
        x = rand_mantissa(rnd, k)
        for b in [(1, 0), (10, 1), (100, 2), (-1, 0), (3, 0), (7, 0), (3, 1), (25, 2), (1, -2), (9, 0)]:
            out.add(case_binary("div", (x, rnd.choice([0, 0, 1, 3])), b))
    out.section("rounding carries: 999..9.5 / 1 and quotients just below 10^k")
    for k in range(15, 26):
        n9 = 10**k - 1
        out.add(case_binary("div", (n9 * 10 + 5, 1), (1, 0)))
        out.add(case_binary("div", (-(n9 * 10 + 5), 1), (1, 0)))
        out.add(case_binary("div", (n9 * 10 + 5, 1), (-1, 0)))
        out.add(case_binary("div", (n9 * 100 + 53, 2), (1, 0)))
        out.add(case_binary("div", (n9 * 10 + 4, 1), (1, 0)))
        out.add(case_binary("div", (n9 * 10 + 5, 1), (10, 1)))
        out.add(case_binary("div", (n9 * 30 + 15, 1), (3, 0)))
        out.add(case_binary("div", (n9 * 10**k + 95, k + 2), (1, 0)))
        out.add(case_binary("div", (10**k, 0), (10**k + 1, 0)))
        out.add(case_binary("div", (10**(k + 2) - 1, 0), (10**(k + 2), 0)))
    for _ in range(80):    # quotients 0.99999999999999999995.. at 20+ digits
        k = rnd.randint(19, 25)
        out.add(case_binary("div", (10**k - rnd.randint(1, 9), rnd.randint(0, 25)), (10**k, rnd.randint(0, 25))))
    out.section("ties: exact quotients with a 20th digit 5 (HalfEven both ways), and .5 past 19 integer digits")
    for _ in range(150):
        q = rand_mantissa(rnd, 19) * 10 + 5
        k = rnd.randint(1, 19)
        b = nonzero(rnd, lambda r: (signed(r, r.choice([1, 2, 4, 5, 8, 3, 7, 25, 125, rand_mantissa(r, 3)])), r.randint(0, 4)))
        a = (q * b[0], k + b[1])
        out.add(case_binary("div", a, b))
    for _ in range(40):
        q = rand_mantissa(rnd, rnd.randint(20, 30)) * 10 + 5
        out.add(case_binary("div", (q, 1), (rnd.choice([1, -1]), 0)))
    out.section("ideal scale: exact quotients, trailing zeros, raised only as needed")
    for _ in range(200):
        q = signed(rnd, rand_mantissa(rnd, rnd.randint(1, 18)) * 10**rnd.randint(0, 4))
        b = nonzero(rnd, lambda r: (signed(r, rand_mantissa(r, r.randint(1, 6))), r.randint(-3, 8)))
        a = (q * b[0], rnd.randint(-5, 12))
        out.add(case_binary("div", a, b))
    out.section("small divisors and dividends (money shapes)")
    for _ in range(400):
        a = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 8))), rnd.randint(0, 4))
        b = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 4))), rnd.randint(0, 2))
        out.add(case_binary("div", a, b))
    out.section("division by zero")
    for a in [(1, 0), (0, 0), (0, 3), (-5, 2), (2**96, 0)]:
        out.add(case_binary("div", a, (0, rnd.randint(-2, 5))))
    sizes = dict(edge=300, money=1200, boundary=150, general=700, zero=40, neg=120, wide=150, large=50)
    binary_sections(rnd, out, "div", sizes, allow_zero_b=False)
    extreme_section(rnd, out, "div")
    return out


def gen_divd():
    rnd = random.Random(f"{SEED}:divd")
    rule = ["explicit path Divide(a, b, digits, mode) (design 3.2, O13): exactly `digits` significant digits,",
            "also left of the point; exact quotients that fit take the scale closest to scale(a) - scale(b);",
            "a zero dividend gives zero at the ideal scale; a zero divisor throws; each operand pair in all seven modes"]
    out = Out("divd", rule, "divd a b digits mode result",
              "decimal with prec = digits and the mode; verified by the naive integer reference",
              "consumed from stage 7 (division)")

    def all_modes(a, b, digits):
        for m in MODE_NAMES:
            out.add(case_divd(a, b, digits, m))

    out.section("hand-picked: exact quotients that need fewer digits than the ideal scale allows")
    for a, b, d in [((1000, 0), (5, 0), 2), ((1000, 0), (5, 0), 1), ((1000, 0), (5, 0), 5), ((100, 0), (1, 0), 1),
                    ((100, 0), (1, 0), 2), ((3000, 0), (3, 0), 2), ((10**25, 0), (8, 0), 3), ((150, 2), (1, 0), 2),
                    ((150, 2), (1, 0), 5), ((1, -3), (1, 0), 2), ((10, 0), (4, 0), 1), ((10, 0), (4, 0), 2),
                    ((1, 0), (3, 0), 1), ((2, 0), (3, 0), 1), ((0, 2), (7, 0), 3), ((0, -2), (7, 3), 1),
                    ((5, 0), (0, 0), 3), ((12345678901234567890123, 0), (1, 0), 5)]:
        all_modes(a, b, d)
    out.section("ties: exact quotients with digits+1 digits ending in 5, positive and negative")
    for _ in range(80):
        d = rnd.choice([1, 1, 2, 3, 5, 10, 18, 19, 20, 28, 38, rnd.randint(1, 60)])
        q = signed(rnd, (rand_mantissa(rnd, d) if rnd.random() < 0.9 else 10**(d - 1)) * 10 + 5)
        b = nonzero(rnd, lambda r: (signed(r, r.choice([1, 2, 4, 5, 8, 16, 25, 3, 7])), r.randint(-3, 5)))
        all_modes((q * b[0], rnd.randint(-5, 25)), b, d)
    out.section("carries: quotients rounding up to 10^digits")
    for _ in range(40):
        d = rnd.choice([1, 2, 3, 9, 19, 20, rnd.randint(1, 40)])
        q = 10**(d + 1) - rnd.choice([1, 3, 5, 7, 9])
        b = (signed(rnd, rnd.choice([1, 3, 7, 9])), rnd.randint(0, 3))
        all_modes((q * b[0] + (rnd.randint(1, abs(b[0])) if abs(b[0]) > 1 and rnd.random() < 0.5 else 0),
                   rnd.randint(-3, 20)), b, d)
    out.section("money-like operands, digits 1..30")
    for _ in range(220):
        all_modes(money(rnd), nonzero(rnd, money), rnd.choice([1, 2, 3, 5, 8, 10, 19, 20, 28, rnd.randint(1, 30)]))
    out.section("compact boundaries")
    pool = edge_pool()
    for _ in range(50):
        b = rnd.choice(pool)
        if b[0] == 0:
            b = (3, 0)
        all_modes(rnd.choice(pool), b, rnd.choice([1, 19, 20, 28, 29, 38, rnd.randint(1, 40)]))
    out.section("general: up to 40 digits, scales -5..30, digits 1..60")
    for _ in range(150):
        all_modes(general(rnd), nonzero(rnd, general), rnd.randint(1, 60))
    out.section("negative scales and zeros")
    for _ in range(30):
        all_modes(negscale(rnd), nonzero(rnd, general), rnd.randint(1, 30))
        all_modes(zero(rnd), nonzero(rnd, general), rnd.randint(1, 30))
    out.section("large: 40..2000-digit operands, digits up to 600")
    for _ in range(30):
        a = large(rnd)
        b = large(rnd) if rnd.random() < 0.6 else nonzero(rnd, general)
        all_modes(a, b, rnd.choice([1, 19, 50, rnd.randint(1, 600)]))
    out.section("division by zero")
    for a in [(1, 0), (0, 0), (-5, 2)]:
        out.add(case_divd(a, (0, 1), 10, "HalfEven"))
    return out


def gen_round():
    rnd = random.Random(f"{SEED}:round")
    rule = ["Round(x, decimals, mode): result scale = decimals (fewer decimals: rounded; more: zeros appended);",
            "decimals may be negative; zero results have no sign"]
    out = Out("round", rule, "round x decimals mode result",
              "decimal quantize(x, 1e-decimals) with the mode, prec = MAX_PREC; verified by the naive integer reference",
              "consumed from stage 6 (skeleton rest)")

    def all_modes(x, dec):
        for m in MODE_NAMES:
            out.add(case_round(x, dec, m))

    out.section("hand-picked: halves, carries, signs")
    for x, dec in [((25, 1), 0), ((35, 1), 0), ((-25, 1), 0), ((-35, 1), 0), ((5, 1), 0), ((-5, 1), 0),
                   ((4, 1), 0), ((-4, 1), 0), ((99995, 2), 2), ((99995, 2), 1), ((-99995, 2), 1), ((95, 0), -1),
                   ((-95, 0), -1), ((150, 2), 4), ((150, 2), -2), ((5, 0), -1), ((15, -1), -2), ((0, 5), 2),
                   ((0, -3), 1), ((1, 30), 0), ((10**19 * 10 - 5, 1), 0), ((2**96 * 10 + 5, 1), 0),
                   ((-(2**64) * 10 - 5, 1), 0), ((12345, 2), -5), ((12345, 2), -2)]:
        all_modes(x, dec)
    out.section("ties: an exact half at the rounding position, both signs, even and odd kept digit")
    for _ in range(120):
        j = rnd.randint(1, 25)
        r = rnd.choice([0, rnd.randint(0, 9), rand_mantissa(rnd, rnd.randint(1, 25))])
        m = signed(rnd, r * 10**j + 5 * 10**(j - 1))
        s = rnd.randint(-5, 30)
        all_modes((m, s), s - j)
    out.section("near ties: just below and above a half")
    for _ in range(50):
        j = rnd.randint(2, 20)
        r = rand_mantissa(rnd, rnd.randint(1, 20))
        m = signed(rnd, r * 10**j + 5 * 10**(j - 1) + rnd.choice([-1, 1]))
        s = rnd.randint(0, 30)
        all_modes((m, s), s - j)
    out.section("carries: 9..9x rounding to the next power of ten")
    for _ in range(50):
        k = rnd.randint(1, 30)
        j = rnd.randint(1, 5)
        m = signed(rnd, (10**k - 1) * 10**j + rnd.randint(1, 10**j - 1))
        s = rnd.randint(-3, 30)
        all_modes((m, s), s - j)
    out.section("money-like, decimals 0..10")
    for _ in range(250):
        x = money(rnd)
        all_modes(x, rnd.randint(-2, 10))
    out.section("general and negative decimals")
    for _ in range(150):
        x = general(rnd)
        all_modes(x, x[1] + rnd.randint(-35, 5))
    out.section("negative scales, zeros, boundaries")
    pool = edge_pool()
    for _ in range(40):
        x = negscale(rnd)
        all_modes(x, x[1] + rnd.randint(-10, 5))
        all_modes(zero(rnd), rnd.randint(-5, 10))
        x = rnd.choice(pool)
        all_modes(x, x[1] - rnd.randint(-3, 25))
    out.section("large: 40..2000 digits")
    for _ in range(30):
        x = large(rnd)
        all_modes(x, x[1] - rnd.randint(0, nd(x[0]) + 5))
    out.section("extreme scales")
    for x, dec in [((15, EXTREME), EXTREME - 1), ((-15, EXTREME), EXTREME - 1), ((25, -EXTREME + 1), -EXTREME),
                   ((7, -EXTREME), -EXTREME + 2), ((0, EXTREME), EXTREME - 3)]:
        all_modes(x, dec)
    return out


def gen_roundsig():
    rnd = random.Random(f"{SEED}:roundsig")
    rule = ["round to `digits` significant digits with the mode: a value with at most `digits` digits is returned",
            "unchanged (its scale kept, trailing zeros kept, no padding); otherwise exactly `digits` digits, the scale",
            "lowered by the digits removed (also below zero: left of the point); a carry to 10^digits keeps `digits` digits"]
    out = Out("roundsig", rule, "roundsig x digits mode result",
              "decimal Context(prec=digits, rounding=mode).plus(x); verified by the naive integer reference",
              "consumed from stage 6 (skeleton rest)")

    def all_modes(x, d):
        for m in MODE_NAMES:
            out.add(case_roundsig(x, d, m))

    out.section("hand-picked")
    for x, d in [((25, 1), 1), ((-25, 1), 1), ((35, 1), 1), ((99995, 2), 4), ((99995, 2), 3), ((-99995, 2), 2),
                 ((12345, 0), 2), ((12345, -3), 2), ((150, 2), 2), ((150, 2), 5), ((0, 5), 1), ((0, -3), 3),
                 ((10**19 * 10 - 5, 1), 19), ((2**96, 0), 28), ((2**96 - 1, 0), 29), ((-(2**64 + 1), 0), 19),
                 ((5, 0), 1), ((95, 0), 1), ((-95, 0), 1)]:
        all_modes(x, d)
    out.section("ties: an exact half after `digits` digits")
    for _ in range(120):
        j = rnd.randint(1, 25)
        r = rnd.choice([rnd.randint(1, 9), rand_mantissa(rnd, rnd.randint(1, 30))])
        m = signed(rnd, r * 10**j + 5 * 10**(j - 1))
        all_modes((m, rnd.randint(-10, 40)), nd(r))
    out.section("carries")
    for _ in range(50):
        k = rnd.randint(1, 30)
        j = rnd.randint(1, 5)
        m = signed(rnd, (10**k - 1) * 10**j + rnd.randint(1, 10**j - 1))
        all_modes((m, rnd.randint(-5, 40)), k)
    out.section("money-like, digits 1..30")
    for _ in range(250):
        all_modes(money(rnd), rnd.randint(1, 30))
    out.section("general, boundaries, negative scales, zeros")
    pool = edge_pool()
    for _ in range(120):
        x = general(rnd)
        all_modes(x, rnd.randint(1, max(1, nd(x[0]) + 2)))
    for _ in range(40):
        x = rnd.choice(pool)
        all_modes(x, rnd.choice([1, 19, 20, 28, 29, rnd.randint(1, 40)]))
        all_modes(negscale(rnd), rnd.randint(1, 25))
        all_modes(zero(rnd), rnd.randint(1, 25))
    out.section("large: 40..2000 digits")
    for _ in range(30):
        x = large(rnd)
        all_modes(x, rnd.randint(1, nd(x[0]) + 2))
    return out


def gen_rem(op):
    rnd = random.Random(f"{SEED}:{op}")
    rule = ["exact integer quotient, truncated toward zero, scale 0, independent of any precision;",
            "remainder = a - b * quotient, the sign of the dividend, scale max(scale(a), scale(b)); zero results have no sign;",
            "a zero divisor (also 0 % 0) throws"]
    line = ("rem a b remainder" if op == "rem" else "divrem a b quotient remainder") + \
        "   (!DivideByZero when b is zero)"
    out = Out(op, rule, line,
              "decimal divmod with prec = MAX_PREC (truncating: verified), traps off, Inexact/Rounded clear; "
              "verified by the naive integer reference", "consumed from stage 6 (skeleton rest)")
    out.section("hand-picked: signs, scales, exact multiples")
    for a, b in [((7, 0), (3, 0)), ((-7, 0), (3, 0)), ((7, 0), (-3, 0)), ((-7, 0), (-3, 0)), ((-75, 1), (2, 0)),
                 ((75, 1), (-2, 0)), ((-6, 0), (3, 0)), ((6, 0), (-3, 0)), ((1, 0), (3, 0)), ((-1, 0), (3, 0)),
                 ((150, 2), (5, 1)), ((1, -3), (7, 0)), ((7, 0), (1, -3)), ((0, 2), (3, 0)), ((0, -2), (-3, 1)),
                 ((10**30, 0), (7, 0)), ((2**96 + 1, 0), (2**64, 0)), ((5, 0), (0, 0)), ((0, 0), (0, 0)),
                 ((10**19, 3), (1, 25)), ((-(10**19), 3), (1, 25))]:
        out.add(case_binary(op, a, b))
    sizes = dict(edge=250, money=900, boundary=150, general=600, zero=50, neg=100, wide=200, large=50)
    binary_sections(rnd, out, op, sizes, allow_zero_b=False)
    out.section("division by zero")
    for a in [(1, 0), (-5, 2), (0, 3)]:
        out.add(case_binary(op, a, (0, rnd.randint(-2, 5))))
    extreme_section(rnd, out, op)
    return out


def gen_cmp():
    rnd = random.Random(f"{SEED}:cmp")
    out = Out("cmp", ["compare by value: -1, 0 or 1; 1.5 == 1.50; zeros of any scale are equal"],
              "cmp a b result", "decimal compare; verified by the naive integer reference",
              "consumed from stage 4 (skeleton core)")
    out.section("equal values at different scales")
    for _ in range(300):
        x = general(rnd)
        k = rnd.randint(0, 30)
        out.add(case_binary("cmp", x, (x[0] * 10**k, x[1] + k)))
        out.add(case_binary("cmp", (x[0] * 10**k, x[1] + k), x))
    out.section("neighbours: one unit in the last place apart, across scales")
    for _ in range(300):
        x = general(rnd)
        k = rnd.randint(0, 25)
        y = (x[0] * 10**k + rnd.choice([-1, 1]), x[1] + k)
        out.add(case_binary("cmp", x, y))
        out.add(case_binary("cmp", y, x))
    out.section("same adjusted exponent, different lengths")
    for _ in range(200):
        d1, d2 = rnd.randint(1, 30), rnd.randint(1, 30)
        a = (signed(rnd, rand_mantissa(rnd, d1)), d1 + rnd.randint(-3, 3))
        b = (a[0] // abs(a[0]) * rand_mantissa(rnd, d2), d2 + (a[1] - d1))
        out.add(case_binary("cmp", a, b))
    sizes = dict(edge=400, money=600, boundary=100, general=400, zero=60, neg=100, wide=300, large=60)
    binary_sections(rnd, out, "cmp", sizes)
    extreme_section(rnd, out, "cmp")
    return out


def gen_sqrt():
    rnd = random.Random(f"{SEED}:sqrt")
    rule = ["Sqrt(x, digits, mode): exactly `digits` significant digits; exact roots take the scale closest to",
            "ceil(scale(x) / 2) (the exponent floor(exponent / 2)) that fits `digits`; zero gives zero at that scale;",
            "ties exist (sqrt(2.25) to 1 digit); a negative x throws (not generated)"]
    out = Out("sqrt", rule, "sqrt x digits mode result",
              "exact integer square roots (gmpy2 isqrt_rem) with the mode, all modes; HalfEven cases also equal "
              "decimal Context(prec=digits).sqrt and lie within half an ulp of MPFR",
              "stage 9a")

    def all_modes(x, d):
        for m in MODE_NAMES:
            out.add(case_sqrt(x, d, m))

    out.section("hand-picked: exact roots at odd and even scales, zero, powers of ten")
    for x, d in [((4, 0), 5), ((4, 1), 5), ((40, 1), 5), ((121, 2), 5), ((121, 2), 1), ((9, -2), 3), ((9, -1), 3),
                 ((1, 0), 1), ((2, 0), 1), ((2, 0), 19), ((0, 0), 3), ((0, 5), 3), ((0, -5), 3), ((1, -4), 2),
                 ((100, 0), 1), ((100, 0), 5), ((10**38, 0), 19), ((2**96, 0), 20), ((2**128, 0), 19),
                 ((10**19 - 1, 0), 19), ((99, 0), 1), ((99, 0), 2), ((24, 0), 1), ((25, 3), 4)]:
        all_modes(x, d)
    out.section("money-like and general positive values, digits 1..60")
    for _ in range(220):
        x = money(rnd) if rnd.random() < 0.5 else general(rnd)
        all_modes((abs(x[0]), x[1]), rnd.choice([1, 2, 5, 10, 19, 20, 28, rnd.randint(1, 60)]))
    out.section("exact squares at various scales")
    for _ in range(80):
        r = rand_mantissa(rnd, rnd.randint(1, 30)) * 10**rnd.randint(0, 3)
        all_modes((r * r, rnd.randint(-10, 40)), rnd.randint(1, 70))
    out.section("large: 40..1000-digit operands, digits up to 300")
    for _ in range(25):
        x = large(rnd, 40, 1000)
        all_modes((abs(x[0]), x[1]), rnd.randint(1, 300))
    return out


def gen_root():
    rnd = random.Random(f"{SEED}:root")
    rule = ["RootN(x, n, digits, mode): exactly `digits` significant digits; an exact root takes the scale closest",
            "to ceil(scale(x) / n) that fits `digits`; a negative x only for an odd n (the root negative);",
            "digits 0: the default path (mode HalfEven): an exact root of any length is exact, at the scale closest to",
            "ceil(scale(x) / n) within max(19, its digits) digits; otherwise max(19, integer digits of the root) digits,",
            "half to even, a carry kept rather than rounding left of the point (A1)"]
    out = Out("root", rule, "root x n digits mode result",
              "exact integer roots (gmpy2 iroot_rem) with the mode; n = 2 with digits also equals the sqrt reference "
              "and, HalfEven, decimal Context(prec=digits).sqrt; HalfEven results lie within half an ulp of MPFR rootn",
              "stage 9a")

    def cases(x, n, d):
        if d == 0:
            out.add(case_root(x, n, 0, "HalfEven"))
        else:
            for m in MODE_NAMES:
                out.add(case_root(x, n, d, m))

    def any_sign(rnd, x, n):
        return (-x[0], x[1]) if n % 2 == 1 and rnd.random() < 0.4 else x

    out.section("hand-picked: degrees 1..7, exact and inexact, odd and even scales, negative odd roots, zero")
    for x, n, d in [((8, 0), 3, 0), ((-8, 0), 3, 0), ((27, 3), 3, 0), ((27, 2), 3, 0), ((2, 0), 3, 0), ((-2, 0), 3, 5),
                    ((16, 0), 4, 0), ((81, 4), 4, 3), ((1, 0), 7, 0), ((0, 7), 3, 0), ((0, -7), 3, 0), ((0, 5), 2, 0),
                    ((4, 0), 2, 0), ((4, 40), 2, 0), ((40, 1), 2, 0), ((2, 0), 2, 0), ((10**38, 0), 2, 0),
                    ((10**40 - 1, 0), 2, 0), ((99, 0), 2, 1), ((10**19 - 1, 0), 1, 0), ((12345, 3), 1, 0), ((12345, 3), 1, 2),
                    ((1000000000000000000000000000000001, 33), 1, 0), ((2, 0), 5, 30), ((-32, 5), 5, 0), ((3, 0), 7, 0)]:
        cases(x, n, d)
    out.section("default path: values with 1..80 digits, degrees 2..7; squares of long values (Sqrt(x * x) == x)")
    for _ in range(300):
        n = rnd.choice([2, 2, 2, 3, 3, 4, 5, 7])
        x = money(rnd) if rnd.random() < 0.4 else general(rnd, max_digits=80, min_scale=-30, max_scale=60)
        cases(any_sign(rnd, (abs(x[0]), x[1]), n), n, 0)
    for _ in range(60):
        n = rnd.choice([2, 2, 3, 4])
        r = rand_mantissa(rnd, rnd.randint(15, 60))
        sc = rnd.randint(-10, 40)
        cases(any_sign(rnd, (r**n, n * sc), n), n, 0)
        cases(any_sign(rnd, (r**n * 10, n * sc + 1), n), n, 0)     # trailing zero, odd scale
    out.section("explicit path: degrees 2..23, digits 1..60, all modes")
    for _ in range(160):
        n = rnd.choice([2, 3, 3, 4, 5, 6, 7, 10, 23])
        x = money(rnd) if rnd.random() < 0.4 else general(rnd)
        cases(any_sign(rnd, (abs(x[0]), x[1]), n), n, rnd.choice([1, 2, 5, 19, 20, rnd.randint(1, 60)]))
    out.section("exact powers at various scales, explicit and default")
    for _ in range(70):
        n = rnd.choice([2, 3, 4, 5])
        r = rand_mantissa(rnd, rnd.randint(1, 25)) * 10**rnd.randint(0, 3)
        x = any_sign(rnd, (r**n, rnd.randint(-10, 50)), n)
        cases(x, n, rnd.choice([0, rnd.randint(1, 70)]))
    out.section("large: 40..600-digit operands, digits up to 200")
    for _ in range(25):
        n = rnd.choice([2, 3, 5])
        x = large(rnd, 40, 600)
        cases(any_sign(rnd, (abs(x[0]), x[1]), n), n, rnd.choice([0, rnd.randint(1, 200)]))
    out.section("audit 2026-12-23: large degrees (the root through e^(ln x / n)), exact and inexact")
    for x, n, d in [((2, 0), 5000, 0), ((2, 0), 5000, 19), ((2, 0), 5000, 30), ((-3, 0), 5001, 25), ((12345, 2), 7000, 0),
                    ((2**5000, 0), 5000, 0), ((2**5000, 0), 5000, 7), ((3**4500, 4500), 4500, 0), ((99, 0), 6000, 1)]:
        cases(x, n, d)
    return out


def gen_pow():
    rnd = random.Random(f"{SEED}:pow")
    rule = ["Pow(x, n) (digits 0): exact for n >= 0 (scale n * scale(x); x^0 = 1), 1 / x^|n| by the default division",
            "for n < 0; Pow(x, n, digits, mode): the exact power as RoundToPrecision for n >= 0, Divide(1, x^|n|, digits, mode)",
            "for n < 0; 0 to a negative power: !DivideByZero"]
    out = Out("pow", rule, "pow x n digits mode result",
              "Python integers with the division and rounding references; decimal Context(prec=digits).power agrees "
              "(n >= 0 all modes exactly, n < 0 HalfEven by value)",
              "stage 9a")

    def cases(x, n, d):
        if d == 0:
            out.add(case_pow(x, n, 0, "HalfEven"))
        else:
            for m in MODE_NAMES:
                out.add(case_pow(x, n, d, m))

    out.section("hand-picked")
    for x, n, d in [((2, 0), 10, 0), ((15, 1), 2, 0), ((15, 1), 0, 0), ((0, 3), 0, 0), ((0, 3), 2, 0), ((0, 3), -1, 0),
                    ((2, 0), -2, 0), ((5, 1), -2, 0), ((3, 0), -1, 0), ((3, 0), -1, 5), ((-2, 0), 3, 0), ((-2, 0), -3, 0),
                    ((1, 5), 7, 0), ((-1, 0), 2**31 - 1, 0), ((1, 0), -2**31, 0), ((11, 1), 20, 10), ((7, 0), 30, 1),
                    ((9999999999, 5), 3, 0), ((2, 0), 96, 0), ((2, 0), -96, 0)]:
        cases(x, n, d)
    out.section("money-like and general bases, exponents -12..30, default and explicit")
    for _ in range(300):
        x = money(rnd) if rnd.random() < 0.5 else general(rnd, max_digits=20, min_scale=-5, max_scale=12)
        if x[0] == 0:
            continue
        n = rnd.randint(-12, 30)
        cases(x, n, rnd.choice([0, 0, rnd.choice([1, 2, 5, 19, 20, rnd.randint(1, 60)])]))
    out.section("large exponents of short bases")
    for _ in range(30):
        x = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 3))), rnd.randint(-2, 4))
        n = rnd.choice([1, -1]) * rnd.randint(50, 400)
        cases(x, n, rnd.choice([0, rnd.randint(1, 80)]))
    return out


def gen_log(name):
    rnd = random.Random(f"{SEED}:{name}")
    base = {"log10": "10", "log2": "2"}[name]
    rule = [f"{name.capitalize()}(x, digits, mode): exactly `digits` significant digits, correctly rounded in every mode;",
            f"exact for x = {base}^k: the integer k at scale 0, rounded only when longer than `digits`; x <= 0 throws (not generated)"]
    out = Out(name, rule, f"{name} x digits mode result",
              "MPFR with a Ziv loop on exact rational bounds" + ("; HalfEven equals decimal Context(prec=digits).log10" if name == "log10" else ""),
              "stage 9b")

    def cases(x, d):
        for m in MODE_NAMES:
            out.add(case_fn(name, x, d, m))

    out.section("hand-picked: exact powers, near 1, large and small")
    hp = [(1, 0), (10, 0), (1000, 0), (1, 5), (10, 3), (2, 0), (8, 0), (5, 1), (125, 3), (25, 2), (3, 0),
          (10**20 + 1, 20), (10**20 - 1, 20), (2**64, 0), (2**64 + 1, 0), (1, -300), (7, 300), (1024, 0)]
    for x in hp:
        for d in (1, 5, 19, 30):
            cases(x, d)
    out.section("random arguments, digits 1..40")
    for _ in range(200):
        x = (rand_mantissa(rnd, rnd.randint(1, 25)), rnd.randint(-40, 60))
        if rnd.random() < 0.15:
            k = rnd.randint(5, 30)
            x = (10**k + signed(rnd, rnd.randint(1, 1000)), k)
        cases(x, rnd.choice([1, 2, 5, 10, 19, 20, rnd.randint(1, 40)]))
    out.section("higher precision: digits 60..150, HalfEven and Down")
    for _ in range(20):
        x = (rand_mantissa(rnd, rnd.randint(1, 40)), rnd.randint(-20, 40))
        d = rnd.randint(60, 150)
        out.add(case_fn(name, x, d, "HalfEven"))
        out.add(case_fn(name, x, d, "Down"))
    return out


def gen_logb():
    rnd = random.Random(f"{SEED}:logb")
    rule = ["Log(x, b, digits, mode): exactly `digits` significant digits, correctly rounded in every mode;",
            "exact when the value is a finite decimal p/q (x^q = b^p): at scale 0 for an integer, else its own scale,",
            "rounded only when longer than `digits`; Log(1, b) = 0"]
    out = Out("logb", rule, "logb x b digits mode result",
              "exact cases by Python fractions (x^q == b^p), the rest MPFR with a Ziv loop on exact rational bounds",
              "stage 9b")

    def cases(x, b, d):
        for m in MODE_NAMES:
            out.add(case_logb(x, b, d, m))

    out.section("hand-picked: exact and inexact")
    for x, b, d in [((8, 0), (4, 0), 5), ((1000, 0), (100, 0), 5), ((1, 0), (7, 0), 5), ((2, 0), (8, 0), 5),
                    ((4, 0), (8, 0), 5), ((1, 3), (10, 0), 5), ((32, 0), (4, 0), 1), ((9, 0), (27, 0), 19),
                    ((3, 0), (9, 0), 19), ((25, 2), (5, 1), 19), ((7, 0), (3, 0), 19), ((5, 1), (2, 0), 19),
                    ((10**20 + 1, 20), (3, 0), 19), ((243, 0), (3, 0), 2), ((1, 0), (5, 1), 3)]:
        cases(x, b, d)
    out.section("constructed exact cases: x = c^i, b = c^j")
    for _ in range(40):
        c = (rnd.randint(2, 30), rnd.choice([0, 0, 1]))
        i, j = rnd.randint(-6, 12), rnd.randint(1, 8)
        if i == 0:
            continue
        x = (c[0]**abs(i), c[1] * abs(i))
        if i < 0:
            fx = Fraction(1) / to_frac(x)
            dec = frac_to_decimal(fx)
            if dec is None:
                continue
            x = dec
        b = (c[0]**j, c[1] * j)
        if to_frac(b) == 1:                  # 10^j * 10^-j: no base 1
            continue
        cases(x, b, rnd.choice([1, 3, 19, 30]))
    out.section("random arguments and bases, digits 1..40")
    for _ in range(120):
        x = (rand_mantissa(rnd, rnd.randint(1, 20)), rnd.randint(-20, 30))
        b = (rand_mantissa(rnd, rnd.randint(1, 6)), rnd.randint(-3, 5))
        if to_frac(b) == 1:
            continue
        cases(x, b, rnd.choice([1, 2, 5, 19, 20, rnd.randint(1, 40)]))
    out.section("audit 2026-12-23: powers of ten with large exponents, exact logarithms with q > 1000")
    for x, b, d in [((1, -40000), (100, 0), 19), ((1, 40000), (1, -2), 19), ((1, -40000), (100, 0), 3),
                    ((10, 0), (1, -40000), 19), ((2, 0), (2**1024, 0), 19), ((2**1024, 0), (2, 0), 3),
                    ((5**625, 0), (5, 0), 19), ((3, 0), (3**2048, 0), 30), ((1, -401), (1000, 0), 5)]:
        cases(x, b, d)
    return out


def gen_powf():
    rnd = random.Random(f"{SEED}:powf")
    rule = ["Pow(x, y) with a FullDecimal exponent (digits 0: the default, HalfEven): an integral y is the integer power",
            "(as pow.txt); 0^y for y > 0 is 0 at scale ceil(y * scale(x)); an exact power that is a finite decimal is exact",
            "at the scale closest to ceil(y * scale(x)) within max(19, its digits) digits (digits 0) or `digits` (longer:",
            "rounded); otherwise correctly rounded to `digits` (digits 0: 19); x < 0 with a fractional y throws (not generated)"]
    out = Out("powf", rule, "powf x y digits mode result",
              "exact cases by Python fractions and gmpy2 iroot, the rest MPFR with a Ziv loop on exact rational bounds",
              "stage 9b")

    def cases(x, y, d):
        if d == 0:
            out.add(case_powf(x, y, 0, "HalfEven"))
        else:
            for m in MODE_NAMES:
                out.add(case_powf(x, y, d, m))

    out.section("hand-picked: exact roots and powers, inexact, zero, integral exponents")
    for x, y, d in [((4, 0), (5, 1), 0), ((400, 2), (5, 1), 0), ((8, 0), (5, 1), 0), ((1024, 0), (1, 1), 0),
                    ((4, 0), (15, 1), 0), ((25, 2), (5, 1), 0), ((100, 0), (-5, 1), 0), ((2, 0), (5, 1), 0),
                    ((2, 0), (5, 1), 30), ((4, 0), (5, 1), 5), ((4, 0), (25, 2), 0), ((16, 0), (25, 2), 0),
                    ((16, 0), (-75, 2), 0), ((0, 3), (5, 1), 0), ((0, 0), (25, 1), 0), ((0, 2), (-5, 1), 0),
                    ((4, 0), (20, 1), 0), ((15, 1), (30, 1), 0), ((2, 0), (-20, 1), 5), ((1, 0), (123, 2), 0),
                    ((100, 2), (5, 1), 0), ((9, 0), (5, 1), 1), ((10, 0), (5, 1), 19), ((27, 3), (-1, 0), 0),
                    ((3, 0), (12345, 4), 19), ((7, 1), (-31, 1), 25), ((1000001, 6), (1000000, 0), 19)]:
        cases(x, y, d)
    out.section("exact powers by construction: x = r^q, y = a/q")
    for _ in range(60):
        q = rnd.choice([2, 4, 5, 10, 20, 25])
        r = (rnd.randint(1, 40), rnd.choice([0, 0, 1, 2]))
        x = (r[0]**q, r[1] * q)
        a = rnd.randint(-7, 15)
        if a == 0:
            continue
        yf = Fraction(a, q)
        y = frac_to_decimal(yf)
        cases(x, y, rnd.choice([0, 0, rnd.randint(1, 30)]))
    out.section("random bases and fractional exponents, default and explicit")
    for _ in range(200):
        x = (rand_mantissa(rnd, rnd.randint(1, 15)), rnd.randint(-5, 15))
        y = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 8))), rnd.randint(1, 6))
        cases(x, y, rnd.choice([0, 0, rnd.choice([1, 2, 5, 19, 20, rnd.randint(1, 40)])]))
    out.section("audit 2026-12-23: base 1, powers of ten with large exponents, tiny exponents")
    third = (3333333333333333333, 19)
    for x, y, d in [((1, 0), third, 0), ((1, 0), third, 30), ((1, 0), (333333333333333333, 18), 0), ((100, 2), (5, 1), 0),
                    ((1000, 3), third, 25), ((1, 0), (-7, 3), 5), ((100, 0), (50005, 1), 0), ((100, 0), (50005, 1), 19),
                    ((100, 0), (-50005, 1), 0), ((1, -4000), (5, 1), 0), ((1, -4000), (5, 1), 7), ((1, 4000), (-25, 1), 0),
                    ((10000, 0), (-12345, 4), 0), ((2, 0), (1, 3000), 0), ((2, 0), (-1, 3000), 19), ((5, 1), (-1, 3000), 19),
                    ((3, 0), (7, 500), 30)]:
        cases(x, y, d)
    return out


def gen_trig():
    rnd = random.Random(f"{SEED}:trig")
    rule = ["Sin, Cos, Tan, Asin, Acos, Atan, Sinh, Cosh, Tanh, Asinh, Acosh, Atanh (x digits), Atan2 (y x digits), Pi and E",
            "(digits): exactly `digits` significant digits, correctly rounded in every mode; exact only at the trivial points",
            "(sin 0 = 0, cos 0 = 1, acos 1 = 0, acosh 1 = 0, atan2(0, x >= 0) = 0, ...) at scale 0; arguments outside the",
            "domains throw (not generated)"]
    out = Out("trig", rule, "<function> <arguments> digits mode result",
              "MPFR with a Ziv loop on exact rational bounds (the inputs' rounding times each function's condition)",
              "stage 9c")

    def cases(name, args, d):
        for m in MODE_NAMES:
            out.add(case_trig(name, args, d, m))

    def frac_val(m, s):
        return (m, s)

    out.section("constants")
    for d in (1, 2, 5, 19, 20, 50, 100, 300):
        cases("pi", [], d)
        cases("e", [], d)
    out.section("hand-picked: zero, tiny, near multiples of pi/2, large, domain edges")
    one = {"sin": [(0, 0), (1, 0), (-1, 0), (1, 30), (-3, 25), (314159265358979323846, 20), (157079632679489662, 17),
                   (10**20, 0), (123456789, 0), (7, -6), (355, 0), (22, 0), (1, 400), (1, -100), (3, -1000)],
           "cos": [(0, 0), (1, 0), (1, 12), (-2, 0), (157079632679489662, 17), (314159265358979323846, 20), (10**20, 0),
                   (710, 0), (1, 400), (1, -100), (123, -500)],
           "tan": [(0, 0), (1, 0), (-1, 0), (157079632679489662, 17), (1570796326794896619231321, 24), (11, 0), (1, 40),
                   (1, -100), (-7, -300)],
           "asin": [(0, 0), (1, 0), (-1, 0), (5, 1), (-5, 1), (999999999999, 12), (1, 20), (7071067811865475244, 19)],
           "acos": [(0, 0), (1, 0), (-1, 0), (5, 1), (-5, 1), (999999999999, 12), (-999999999999, 12), (1, 20)],
           "atan": [(0, 0), (1, 0), (-1, 0), (10**30, 0), (1, 30), (-7, 1), (123456789, 3)],
           "sinh": [(0, 0), (1, 0), (-1, 0), (1, 30), (5, 1), (100, 0), (-100, 0), (12345, 2)],
           "cosh": [(0, 0), (1, 0), (-1, 0), (1, 30), (5, 1), (100, 0), (-250, 1)],
           "tanh": [(0, 0), (1, 0), (-1, 0), (1, 30), (5, 1), (20, 0), (-30, 0), (1000, 0)],
           "asinh": [(0, 0), (1, 0), (-1, 0), (1, 30), (10**30, 0), (-5, 1)],
           "acosh": [(1, 0), (2, 0), (1000000000001, 12), (10**30, 0), (15, 1)],
           "atanh": [(0, 0), (5, 1), (-5, 1), (999999999999, 12), (1, 30), (-1, 20)]}
    for name, xs in one.items():
        for x in xs:
            for d in (1, 5, 19, 30):
                cases(name, [x], d)
    for y, x in [((0, 0), (1, 0)), ((0, 0), (-1, 0)), ((1, 0), (0, 0)), ((-1, 0), (0, 0)), ((1, 0), (1, 0)),
                 ((-1, 0), (-1, 0)), ((1, 30), (1, 0)), ((1, 30), (-1, 0)), ((3, 0), (-4, 0)), ((10**20, 0), (1, 5))]:
        for d in (1, 5, 19, 30):
            cases("atan2", [y, x], d)
    out.section("random arguments, digits 1..40")
    for _ in range(36):
        for name in one:
            if name in ("asin", "acos", "atanh"):
                x = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 20))), 0)
                x = (x[0], nd(x[0]) + rnd.randint(0, 3))           # |x| < 1
            elif name == "acosh":
                x = (rand_mantissa(rnd, rnd.randint(1, 20)), rnd.randint(-5, 10))
                if to_frac(x) < 1:
                    x = (x[0] + 10**x[1], x[1]) if x[1] >= 0 else (x[0], 0)
            elif name in ("sinh", "cosh", "tanh"):
                x = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 15))), rnd.randint(0, 20))
                if abs(to_frac(x)) > 2000:
                    continue
            else:
                x = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 20))), rnd.randint(-8, 25))
            cases(name, [x], rnd.choice([1, 2, 5, 10, 19, 20, rnd.randint(1, 40)]))
        y = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 15))), rnd.randint(-5, 15))
        x = (signed(rnd, rand_mantissa(rnd, rnd.randint(1, 15))), rnd.randint(-5, 15))
        cases("atan2", [y, x], rnd.choice([1, 5, 19, rnd.randint(1, 40)]))
    out.section("audit 2026-12-23: atan2 and atan with exponent gaps up to 10^5 (tiny and huge ratios, both signs of x)")
    for k in (20, 36, 40, 100, 1000, 100000):
        for y, x in [((1, 0), (1, -k)), ((1, -k), (1, 0)), ((-1, 0), (-1, -k)), ((1, 0), (-1, -k)), ((3, 0), (7, -k)),
                     ((-123, k), (45, 0)), ((7, 0), (-3, -k))]:
            # a tiny ratio that is a short decimal lies 10^(-2k) from it: beyond the reference's bits at 10^5
            if k > 1000 and (y, x) == ((1, 0), (1, -k)):
                continue
            for d in (1, 19, 30):
                cases("atan2", [y, x], d)
        for x in [(1, -k), (-1, -k), (1, k), (-37, k)]:
            if k > 1000 and x[1] > 0:
                continue
            for d in (1, 19):
                cases("atan", [x], d)
    return out


def gen_func(name):
    rnd = random.Random(f"{SEED}:{name}")
    if name == "exp":
        rule = ["Exp(x, digits, mode): exactly `digits` significant digits, correctly rounded in every mode;",
                "the exact case exp(0) = 1 (scale 0, as decimal gives it)"]
    else:
        rule = ["Ln(x, digits, mode) (FullDecimal.Log): exactly `digits` significant digits, correctly rounded in every mode;",
                "the exact case ln(1) = 0 (scale 0, as decimal gives it); x <= 0 throws (not generated)"]
    out = Out(name, rule, f"{name} x digits mode result",
              f"HalfEven: decimal Context(prec=digits).{name} (correctly rounded), each result within half an ulp "
              "of MPFR; the other modes (last section): MPFR with a Ziv loop on exact rational bounds, HalfEven "
              "cases of that section equal decimal",
              "stage 9b")
    out.section("hand-picked")
    if name == "exp":
        hp = [(0, 0), (0, 5), (1, 0), (-1, 0), (5, 1), (-5, 1), (1, 20), (-1, 20), (100, 0), (-100, 0),
              (2302585092994045684, 18), (69314718055994530942, 20), (1000, 0), (-1000, 0)]
    else:
        hp = [(1, 0), (100, 2), (10, 0), (2, 0), (5, 1), (1, 30), (10**30, 0), (2**96, 0), (10**19 - 1, 0),
              (1000000000000000000001, 21), (999999999999999999999, 21), (27182818284590452354, 19), (1, -100)]
    for x in hp:
        for d in (1, 2, 5, 19, 20, 28, 50):
            out.add(case_func(name, x, d))
    out.section("random arguments, digits 1..60")
    for _ in range(600):
        if name == "exp":
            k = rnd.choice([1, 2, 3, 5, 8, 12, 20])
            m = signed(rnd, rand_mantissa(rnd, k))
            s = rnd.randint(max(0, k - 3), k + 10)
            x = (m, s)
        else:
            x = (rand_mantissa(rnd, rnd.randint(1, 25)), rnd.randint(-40, 60))
            if rnd.random() < 0.2:      # near 1
                k = rnd.randint(5, 30)
                x = (10**k + signed(rnd, rnd.randint(1, 1000)), k)
        out.add(case_func(name, x, rnd.choice([1, 2, 5, 10, 19, 20, 28, rnd.randint(1, 60)])))
    out.section("higher precision: digits 100..300")
    for _ in range(30):
        if name == "exp":
            x = (signed(rnd, rand_mantissa(rnd, 10)), rnd.randint(8, 15))
        else:
            x = (rand_mantissa(rnd, rnd.randint(1, 40)), rnd.randint(-20, 40))
        out.add(case_func(name, x, rnd.randint(100, 300)))
    out.section("every mode (MPFR reference): random arguments, digits 1..40")
    for _ in range(160):
        if name == "exp":
            k = rnd.choice([1, 2, 3, 5, 8, 12, 20])
            x = (signed(rnd, rand_mantissa(rnd, k)), rnd.randint(max(0, k - 3), k + 10))
        else:
            x = (rand_mantissa(rnd, rnd.randint(1, 25)), rnd.randint(-40, 60))
            if rnd.random() < 0.2:
                k = rnd.randint(5, 30)
                x = (10**k + signed(rnd, rnd.randint(1, 1000)), k)
        d = rnd.choice([1, 2, 5, 10, 19, 20, rnd.randint(1, 40)])
        for m in MODE_NAMES:
            out.add(case_fn(name, x, d, m))
    return out


def gen_double():
    rnd = random.Random(f"{SEED}:double")
    rule = ["(FullDecimal)double: the shortest decimal that converts back (the closest of the shortest); the scale",
            "of .NET's round-trip text: below 10^17 an integer keeps its zeros (scale 0), from 10^17 the digits keep",
            "their own scale; the same on every platform and in C++ (audit I5)"]
    out = Out("double", rule, "double <IEEE 754 bits, 16 hex digits> result",
              "Python repr (the shortest round trip, the closest of the shortest) with the scale rule", "stage 10.1")
    import struct

    def case(d):
        if d != d or d in (float("inf"), float("-inf")):
            return
        bits = struct.unpack("<Q", struct.pack("<d", d))[0]
        if d == 0:
            out.add(f"double {bits:016x} 0e0")
            return
        t = decimal.Decimal(repr(d)).as_tuple()
        digits = "".join(map(str, t.digits)).rstrip("0") or "0"
        zeros = len("".join(map(str, t.digits))) - len(digits)
        n = len(digits)
        e = t.exponent + zeros + n - 1                 # the leading digit at 10^e
        scale = n - 1 - e
        m = int(digits)
        if 0 <= e < 17 and scale < 0:
            m *= 10**(-scale)
            scale = 0
        out.add(f"double {bits:016x} {fmt((-m if t.sign else m, scale))}")

    out.section("hand-picked")
    for d in [0.1, 1.0 / 3, 2.0**70, 1e16, 1e17, 100.0, 1e20, -0.0, 5e-324, 1.7976931348623157e308, 2.2250738585072014e-308,
              123456789012345680.0, 9007199254740993.0, 0.3, 1e-5, 1e-4, 12345.678, -2.5]:
        case(d)
    out.section("random bit patterns and rounded decimals")
    for i in range(3000):
        if i % 3 == 0:
            d = round(rnd.random() * 10**rnd.randint(-8, 25), rnd.randint(0, 6))
        else:
            d = struct.unpack("<d", rnd.getrandbits(64).to_bytes(8, "little"))[0]
        case(d)
    return out


def gen_bytes():
    rnd = random.Random(f"{SEED}:bytes")
    rule = ["the binary form (ToByteArray / TryWriteBytes, read back by the constructor; design Q17): the scale as a",
            "zigzag LEB128 varint ((s << 1) ^ (s >> 31), 7 bits a byte, least significant first), then the mantissa in",
            "two's complement, least significant byte first, the fewest bytes (as BigInteger.ToByteArray())"]
    out = Out("bytes", rule, "bytes x <hex of the binary form>",
              "Python integers (int.to_bytes, signed, the fewest bytes)", "stage 10.1")

    def encode(m, scale):
        z = ((scale << 1) ^ (scale >> 31)) & 0xFFFFFFFF
        head = bytearray()
        while z >= 0x80:
            head.append((z & 0x7F) | 0x80)
            z >>= 7
        head.append(z)
        n = (m if m >= 0 else ~m).bit_length() // 8 + 1
        return bytes(head) + m.to_bytes(n, "little", signed=True)

    def case(m, scale):
        out.add(f"bytes {fmt((m, scale))} {encode(m, scale).hex()}")

    out.section("hand-picked")
    for m, s in [(0, 0), (0, 2), (0, -5), (150, 2), (-1, -3), (1, 0), (-1, 0), (127, 0), (128, 0), (-128, 0), (-129, 0),
                 (255, 0), (256, 1), (-256, 1), (63, 63), (1, 64), (1, -64), (1, -65), (1, 8191), (1, -8192),
                 (12345, SCALE_LIMIT), (-12345, -SCALE_LIMIT)]:
        case(m, s)
    out.section("the compact boundary and the sign bit at every byte length")
    for k in list(range(1, 130)):
        for d in (-1, 0, 1):
            for sign in (1, -1):
                case(sign * (2**k + d), rnd.randint(-40, 40))
    out.section("random values up to 300 digits, random scales")
    for i in range(1500):
        digits = rnd.choice([rnd.randint(1, 30), rnd.randint(1, 60), rnd.randint(30, 300)])
        m = rnd.randint(0, 10**digits)
        if rnd.random() < 0.5:
            m = -m
        s = rnd.choice([rnd.randint(-30, 30), rnd.randint(-SCALE_LIMIT, SCALE_LIMIT)])
        case(m, s)
    return out


GENERATORS = [
    ("add", lambda: gen_exact("add")),
    ("sub", lambda: gen_exact("sub")),
    ("mul", lambda: gen_exact("mul")),
    ("cmp", gen_cmp),
    ("div", gen_div),
    ("divd", gen_divd),
    ("round", gen_round),
    ("roundsig", gen_roundsig),
    ("rem", lambda: gen_rem("rem")),
    ("divrem", lambda: gen_rem("divrem")),
    ("sqrt", gen_sqrt),
    ("root", gen_root),
    ("pow", gen_pow),
    ("exp", lambda: gen_func("exp")),
    ("ln", lambda: gen_func("ln")),
    ("log10", lambda: gen_log("log10")),
    ("log2", lambda: gen_log("log2")),
    ("logb", gen_logb),
    ("powf", gen_powf),
    ("trig", gen_trig),
    ("double", gen_double),
    ("bytes", gen_bytes),
]


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--out", default=os.path.normpath(os.path.join(here, "..", "vectors")))
    ap.add_argument("--check", action="store_true", help="compare with the files on disk, write nothing")
    ap.add_argument("--only", nargs="*", help="generate only these ops")
    args = ap.parse_args()

    os.makedirs(args.out, exist_ok=True)
    differ = 0
    for name, gen in GENERATORS:
        if args.only and name not in args.only:
            continue
        out = gen()
        text = out.render()
        path = os.path.join(args.out, f"{name}.txt")
        if args.check:
            old = open(path, encoding="utf-8").read() if os.path.exists(path) else None
            # the reference versions line depends on the installed Python / gmpy2 and line ends on
            # the checkout: neither is part of the vectors
            def norm(t):
                return None if t is None else "\n".join(
                    l for l in t.replace("\r\n", "\n").split("\n") if not l.startswith("# references:"))
            same = norm(old) == norm(text)
            differ += not same
            print(f"{name:9} {out.count:6} cases  {'same' if same else 'DIFFERS'}")
        else:
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
            print(f"{name:9} {out.count:6} cases  {len(text.encode()):9} bytes  -> {path}")
    if any(undecided_mpfr.values()):
        print(f"MPFR check undecided (near-ties, decimal trusted): {undecided_mpfr}")
    if disagreements:
        print(f"{len(disagreements)} DISAGREEMENTS between decimal and the reference", file=sys.stderr)
        return 1
    return 1 if differ else 0


if __name__ == "__main__":
    sys.exit(main())
