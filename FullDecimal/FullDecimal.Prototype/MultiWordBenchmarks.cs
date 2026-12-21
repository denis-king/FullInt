#if NET
using System;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using ExtendedNumerics;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// Stage 1a, multi-word sizes: ProtoDecimal against libmpdec (native, the fast rival; in-place
    /// results, as libmpdec is used) and ExtendedNumerics.BigDecimal (managed, BigInteger mantissa:
    /// what .NET users have today). Operands of Words x 19 digits, half of them after the point.
    /// Division and Round to the operands' size, explicit precision.
    /// </summary>
    [MemoryDiagnoser]
    public class MultiWord
    {
        [Params(1, 4, 16, 64, 256)]
        public int Words;

        ProtoDecimal _a, _b, _bScale;
        IntPtr _ma, _mb, _mbScale, _mr, _exact, _ctx;
        BigDecimal _ea, _eb, _ebScale;
        int _digits;

        [GlobalSetup]
        public void Setup()
        {
            var rnd = new Random(Words);
            _digits = Words * 19;
            string Digits()
            {
                var sb = new System.Text.StringBuilder();
                sb.Append((char)('1' + rnd.Next(9)));
                for (int i = 1; i < _digits; i++) sb.Append((char)('0' + rnd.Next(10)));
                return sb.ToString();
            }
            int scale = _digits / 2;
            _a = ProtoDecimal.FromBig(FullInt.Parse(Digits(), CultureInfo.InvariantCulture), scale);
            _b = ProtoDecimal.FromBig(FullInt.Parse(Digits(), CultureInfo.InvariantCulture), scale);
            _bScale = ProtoDecimal.FromBig(FullInt.Parse(Digits(), CultureInfo.InvariantCulture), scale + 7);

            _exact = LibMpdec.NewContext(LibMpdec.MaxPrec);
            _ctx = LibMpdec.NewContext(_digits);
            _ma = LibMpdec.New(_a.Mantissa, _a.Scale, _exact);
            _mb = LibMpdec.New(_b.Mantissa, _b.Scale, _exact);
            _mbScale = LibMpdec.New(_bScale.Mantissa, _bScale.Scale, _exact);
            _mr = LibMpdec.mpd_qnew();

            BigDecimal.Precision = _digits;
            BigDecimal.AlwaysTruncate = false;
            _ea = BigDecimal.Parse(_a.ToString());
            _eb = BigDecimal.Parse(_b.ToString());
            _ebScale = BigDecimal.Parse(_bScale.ToString());
        }

        [GlobalCleanup]
        public void Cleanup()
        {
            LibMpdec.mpd_del(_ma); LibMpdec.mpd_del(_mb); LibMpdec.mpd_del(_mbScale); LibMpdec.mpd_del(_mr);
        }

        [Benchmark] public ProtoDecimal Proto_Add() => _a + _b;
        [Benchmark] public IntPtr Mpdec_Add() { LibMpdec.mpd_qadd(_mr, _ma, _mb, _exact, out _); return _mr; }
        [Benchmark] public BigDecimal ExtNum_Add() => BigDecimal.Add(_ea, _eb);

        [Benchmark] public ProtoDecimal Proto_AddScales() => _a + _bScale;
        [Benchmark] public IntPtr Mpdec_AddScales() { LibMpdec.mpd_qadd(_mr, _ma, _mbScale, _exact, out _); return _mr; }
        [Benchmark] public BigDecimal ExtNum_AddScales() => BigDecimal.Add(_ea, _ebScale);

        [Benchmark] public ProtoDecimal Proto_Mul() => _a * _b;
        [Benchmark] public IntPtr Mpdec_Mul() { LibMpdec.mpd_qmul(_mr, _ma, _mb, _exact, out _); return _mr; }
        [Benchmark] public BigDecimal ExtNum_Mul() => BigDecimal.Multiply(_ea, _eb);

        [Benchmark] public ProtoDecimal Proto_Div() => ProtoDecimal.Divide(_a, _b, _digits);
        [Benchmark] public IntPtr Mpdec_Div() { LibMpdec.mpd_qdiv(_mr, _ma, _mb, _ctx, out _); return _mr; }
        [Benchmark] public BigDecimal ExtNum_Div() => BigDecimal.Divide(_ea, _eb, _digits);

        [Benchmark] public string Proto_ToString() => _a.ToString();
        [Benchmark] public string Mpdec_ToString() => LibMpdec.ToSci(_ma);
        [Benchmark] public string ExtNum_ToString() => _ea.ToString();
    }
}
#endif
