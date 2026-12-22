// The half gcd's matrix, shared by Gcd.cpp (where it is defined) and ExtendedGcd.cpp (which applies
// its matrices to the cofactors). Internal: not installed.
#pragma once
#include <fullnumerics/FullInt.h>

namespace fullnumerics
{

extern int GcdHalfFrom;           // words: the gcd goes through the half gcd from here
extern int GcdLeafBits;           // the recursion's base
extern int ExtendedGcdHalfFrom;   // words: the extended gcd likewise

namespace detail
{
// (a', b') = (M00·a + M01·b, M10·a + M11·b)
struct GcdMatrix
{
    FullInt M00{1}, M01{0}, M10{0}, M11{1};
    void LeftMultiply(const GcdMatrix& s);   // this = s·this
    void Apply(FullInt& a, FullInt& b) const;
    void Normalize(FullInt& a, FullInt& b);  // the values non-negative and ordered, the rows following
    void Step(const FullInt& q);             // one Euclidean step: (a, b) = (b, a - q·b)
};

// a >= b >= 0 of n bits: (a, b) = M·(a, b) with b of about n/2 bits, M returned
GcdMatrix GcdReduce(FullInt& a, FullInt& b);

// Lehmer's passes with the matrix until b has at most stop bits (0: to the gcd, which a then holds);
// columns: which of the matrix's columns are kept (1, 2 or 3; the others left 0)
GcdMatrix GcdLeaf(FullInt& a, FullInt& b, int64_t stop, int columns = 3);
}  // namespace detail

}  // namespace fullnumerics
