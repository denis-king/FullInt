// How a result that does not fit is rounded, as C# FullNumerics.RoundingMode (FullInt.Rounding.cs).
// The names follow the decimal arithmetic specification and Java's RoundingMode: Up is away from
// zero (not toward positive infinity, as in MPFR); HalfEven is the default (0). A small header of
// its own, so that the neighbours of the family (FullDecimal) can share it.
#pragma once

namespace fullnumerics
{

enum class RoundingMode : int
{
    HalfEven = 0,   // to the nearest; a tie to the even neighbour (the default)
    HalfUp = 1,     // to the nearest; a tie away from zero
    HalfDown = 2,   // to the nearest; a tie toward zero
    Down = 3,       // toward zero (truncation)
    Up = 4,         // away from zero
    Floor = 5,      // toward negative infinity
    Ceiling = 6,    // toward positive infinity
};

}  // namespace fullnumerics
