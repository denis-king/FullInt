// The half gcd's matrix, shared by Gcd.cpp (where it is defined) and ExtendedGcd.cpp (which applies
// its matrices to the cofactors). Internal: not installed.
#pragma once
#include <fullnumerics/FullInt.h>

namespace fullnumerics
{

namespace detail
{
extern int GcdHalfFrom;           // words: the gcd goes through the half gcd from here
extern int GcdLeafBits;           // the recursion's base
extern int ExtendedGcdHalfFrom;   // words: the extended gcd likewise
extern int JacobiHalfFrom;        // words: the Jacobi symbol likewise
}  // namespace detail
using detail::GcdHalfFrom;
using detail::GcdLeafBits;
using detail::ExtendedGcdHalfFrom;
using detail::JacobiHalfFrom;

namespace detail
{
// (a', b') = (M00·a + M01·b, M10·a + M11·b)
struct GcdMatrix
{
    FullInt M00{1}, M01{0}, M10{0}, M11{1};
    void LeftMultiply(const GcdMatrix& s);   // this = s·this
    void Apply(FullInt& a, FullInt& b) const;
    // (a, b) = M·(a, b), the top parts (a >> k, b >> k) reduced by M to (top_a, top_b) already
    void ApplyLow(FullInt& a, FullInt& b, const FullInt& top_a, const FullInt& top_b, int64_t k) const;
    bool Normalize(FullInt& a, FullInt& b);  // the values non-negative and ordered, the rows following; true when it acted
    void Step(const FullInt& q);             // one Euclidean step: (a, b) = (b, a - q·b)
};

// the Jacobi symbol followed along the half gcd's Euclidean steps (Gcd.cpp)
struct JacobiTrack
{
    int U = 0, V = 0, D = 0, S = 1;
    bool Broken = false;
    void Step(uint64_t q);
};

// a >= b >= 0 of n bits: (a, b) = M·(a, b) with b of about n/2 bits, M returned; track: the
// Jacobi symbol followed through the steps (or null); matrix false: the matrix is dropped by the
// caller (its last product spared, the matrix returned incomplete)
GcdMatrix GcdReduce(FullInt& a, FullInt& b, JacobiTrack* track = nullptr, bool matrix = true);

// Lehmer's passes with the matrix until b has at most stop bits (0: to the gcd, which a then holds);
// columns: which of the matrix's columns are kept (1, 2 or 3; the others left 0)
GcdMatrix GcdLeaf(FullInt& a, FullInt& b, int64_t stop, int columns = 3);
// the extended gcd below the half gcd (Gcd.cpp): u >= v > 0 with their cofactors; g and its cofactor x
FullInt ExtendedLehmer(const FullInt& u, const FullInt& v, FullInt xu, FullInt xv, FullInt& x);
}  // namespace detail

}  // namespace fullnumerics
