using System;

namespace FullNumerics
{
    /// <summary>
    /// The tuning settings as one immutable object: the thresholds between algorithms (the kernel
    /// versions stay with <see cref="KernelChoice"/>). <see cref="Current"/> is the one the library
    /// runs on; a change (<see cref="FullIntTuning"/>, a profile, the tests) makes a new snapshot
    /// and replaces the reference at once, so a reader sees one snapshot whole, never half of a
    /// change. A snapshot is never changed after it is published: an operation that holds one
    /// keeps it however the settings change meanwhile, and the old one goes with its last reader.
    /// </summary>
    /// <remarks>
    /// The defaults stay next to their documentation (Karatsuba.DefaultThreshold, ...), measured by
    /// architecture and core type. The fields are named as the profile's settings (kara, toom3, ...).
    /// </remarks>
    internal sealed class SettingsSnapshot
    {
        public int Kara, Toom3, Toom4, Toom6, Ntt, Fft, Sqr, MulLo, MulLoFull;
        public int Bz, BzQuotient, BzSplit;
        public int Newton, NewtonLong, Cyclic, InverseBase, Split, Split3Below, Split3Above, SplitFrom, Share;
        public int ToStr, Parse, Prepared, Fraction, ShortWords;

        private static readonly object _lock = new();
        private static volatile SettingsSnapshot _current = Defaults();

        /// <summary>The snapshot the library runs on.</summary>
        public static SettingsSnapshot Current => _current;

        /// <summary>The built-in defaults of this architecture and core type.</summary>
        public static SettingsSnapshot Defaults() => new()
        {
            Kara = Karatsuba.DefaultThreshold,
            Toom3 = Karatsuba.DefaultToom3Threshold,
            Toom4 = Karatsuba.DefaultToom4Threshold,
            Toom6 = Karatsuba.DefaultToom6Threshold,
            Ntt = Karatsuba.DefaultNttThreshold,
            Fft = Karatsuba.DefaultFftThreshold,
            Sqr = Karatsuba.DefaultSqrThreshold,
            MulLo = Karatsuba.DefaultMulLoThreshold,
            MulLoFull = Karatsuba.DefaultMulLoFullFrom,
            Bz = BurnikelZiegler.DefaultThreshold,
            BzQuotient = BurnikelZiegler.DefaultQuotientFrom,
            BzSplit = BurnikelZiegler.DefaultQuotientSplitFrom,
            Newton = NewtonDivision.DefaultThreshold,
            NewtonLong = NewtonDivision.DefaultLongQuotientThreshold,
            Cyclic = NewtonDivision.DefaultCyclicFrom,
            InverseBase = NewtonDivision.DefaultInverseBase,
            Split = NewtonDivision.DefaultSplit,
            Split3Below = NewtonDivision.DefaultSplit3Below,
            Split3Above = NewtonDivision.DefaultSplit3Above,
            SplitFrom = NewtonDivision.DefaultSplitFrom,
            Share = NewtonDivision.DefaultShareFrom,
            ToStr = DecimalConversion.DefaultToStringThreshold,
            Parse = DecimalConversion.DefaultParseThreshold,
            Prepared = DecimalConversion.DefaultPreparedFrom,
            Fraction = DecimalConversion.DefaultFractionFrom,
            ShortWords = DecimalConversion.DefaultShortWords,
        };

        /// <summary>A copy to change before it is published (or used on its own: the tuner).</summary>
        public SettingsSnapshot Clone() => (SettingsSnapshot)MemberwiseClone();

        /// <summary>Publishes a copy of the current snapshot with the change applied.</summary>
        public static void Set(Action<SettingsSnapshot> change)
        {
            lock (_lock)
            {
                var next = _current.Clone();
                change(next);
                _current = next;
            }
        }

        /// <summary>Publishes this snapshot as the current one (not to be changed afterwards).</summary>
        public static void Publish(SettingsSnapshot snapshot)
        {
            lock (_lock) _current = snapshot;
        }
    }
}
