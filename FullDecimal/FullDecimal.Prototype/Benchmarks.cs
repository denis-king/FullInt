using System;
using BenchmarkDotNet.Attributes;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// Stage 1a: the compact form against decimal, per operation (ns per operation over N operand
    /// pairs, allocations). Money-like operands: up to 9 integer digits, 2-4 decimals.
    /// </summary>
    // run each built exe in-process (net8.0 and net48): bench --filter * --inProcess
    // (BenchmarkDotNet 0.14 needs the .NET 8 SDK to build a separate net8 job; this machine has SDK 10)
    [MemoryDiagnoser]
    public class CompactVsDecimal
    {
        const int N = 1024;
        decimal[] _da = null!, _db = null!, _dc = null!, _dbDiff = null!;
        ProtoDecimal[] _pa = null!, _pb = null!, _pc = null!, _pbDiff = null!;
        ProtoDecimal[] _big19a = null!, _big19b = null!;
        Proto96[] _qa = null!, _qb = null!, _qc = null!, _qbDiff = null!, _q19a = null!, _q19b = null!;
        ProtoDec[] _xa = null!, _xb = null!, _xbDiff = null!;

        [GlobalSetup]
        public void Setup()
        {
            var rnd = new Random(42);
            _da = new decimal[N]; _db = new decimal[N]; _dc = new decimal[N]; _dbDiff = new decimal[N];
            _pa = new ProtoDecimal[N]; _pb = new ProtoDecimal[N]; _pc = new ProtoDecimal[N]; _pbDiff = new ProtoDecimal[N];
            _big19a = new ProtoDecimal[N]; _big19b = new ProtoDecimal[N];
            for (int i = 0; i < N; i++)
            {
                _da[i] = new decimal(rnd.Next(1, int.MaxValue), 0, 0, rnd.Next(2) == 0, 2);       // up to 21474836.47
                _db[i] = new decimal(rnd.Next(1, 1000000), 0, 0, false, 2);                       // up to 9999.99
                _dc[i] = new decimal(rnd.Next(1, 100000), 0, 0, false, 3);                        // up to 99.999
                _dbDiff[i] = new decimal(rnd.Next(1, 1000000), 0, 0, false, 4);                   // other scale
                _pa[i] = ProtoDecimal.FromDecimal(_da[i]);
                _pb[i] = ProtoDecimal.FromDecimal(_db[i]);
                _pc[i] = ProtoDecimal.FromDecimal(_dc[i]);
                _pbDiff[i] = ProtoDecimal.FromDecimal(_dbDiff[i]);
                // 19-digit operands: the product leaves the compact form (the big path)
                _big19a[i] = ProtoDecimal.FromParts(1000000000000000000UL + (ulong)rnd.Next(), false, 4);
                _big19b[i] = ProtoDecimal.FromParts(1000000000000000000UL + (ulong)rnd.Next(), false, 4);
            }
            _qa = Array.ConvertAll(_pa, Proto96.FromProto); _qb = Array.ConvertAll(_pb, Proto96.FromProto);
            _qc = Array.ConvertAll(_pc, Proto96.FromProto); _qbDiff = Array.ConvertAll(_pbDiff, Proto96.FromProto);
            _q19a = Array.ConvertAll(_big19a, Proto96.FromProto); _q19b = Array.ConvertAll(_big19b, Proto96.FromProto);
            _xa = Array.ConvertAll(_pa, ProtoDec.FromProto); _xb = Array.ConvertAll(_pb, ProtoDec.FromProto);
            _xbDiff = Array.ConvertAll(_pbDiff, ProtoDec.FromProto);
        }

        [Benchmark(OperationsPerInvoke = N)] public decimal Decimal_Add() { decimal s = 0; for (int i = 0; i < N; i++) s = _da[i] + _db[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_Add() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _pa[i] + _pb[i]; return s; }

        [Benchmark(OperationsPerInvoke = N)] public decimal Decimal_AddScales() { decimal s = 0; for (int i = 0; i < N; i++) s = _da[i] + _dbDiff[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_AddScales() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _pa[i] + _pbDiff[i]; return s; }

        [Benchmark(OperationsPerInvoke = N)] public decimal Decimal_Mul() { decimal s = 0; for (int i = 0; i < N; i++) s = _da[i] * _db[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_Mul() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _pa[i] * _pb[i]; return s; }

        [Benchmark(OperationsPerInvoke = N)] public decimal Decimal_Div() { decimal s = 0; for (int i = 0; i < N; i++) s = _da[i] / _db[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_Div() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _pa[i] / _pb[i]; return s; }

        // a / b * c: the quotient has 19 digits, the product leaves the compact form (Q11 data)
        [Benchmark(OperationsPerInvoke = N)] public decimal Decimal_Chain() { decimal s = 0; for (int i = 0; i < N; i++) s = _da[i] / _db[i] * _dc[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_Chain() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _pa[i] / _pb[i] * _pc[i]; return s; }

        // two 19-digit mantissas: a 38-digit product, the big form (decimal rounds to 28 digits here)
        [Benchmark(OperationsPerInvoke = N)] public ProtoDecimal Proto_MulToBig() { ProtoDecimal s = default; for (int i = 0; i < N; i++) s = _big19a[i] * _big19b[i]; return s; }
    
        // variant B: 96-bit compact mantissa in the same 24 bytes, own arithmetic
        // experiments (not benchmarks): the same + without keeping the whole struct
        public ulong X_B96_Add_Field() { ulong s = 0; for (int i = 0; i < N; i++) s += (_qa[i] + _qb[i]).LoBits; return s; }
        public ulong X_Dec_Add_Field() { ulong s = 0; for (int i = 0; i < N; i++) s += (ulong)decimal.GetBits(_da[i] + _db[i])[0]; return s; }
        public Proto96 X_B96_AddNI() { Proto96 s = default; for (int i = 0; i < N; i++) s = Proto96.AddNI(_qa[i], _qb[i]); return s; }
        public Proto96 X_B96_MulNI() { Proto96 s = default; for (int i = 0; i < N; i++) s = Proto96.MulNI(_qa[i], _qb[i]); return s; }
        Exp16[] _ea = null!, _eb = null!;
        public Exp16 X_E16_Add() { _ea ??= Array.ConvertAll(_qa, Exp16.From); _eb ??= Array.ConvertAll(_qb, Exp16.From); Exp16 s = default; for (int i = 0; i < N; i++) s = _ea[i] + _eb[i]; return s; }
        public Exp16 X_E16_Mul() { _ea ??= Array.ConvertAll(_qa, Exp16.From); _eb ??= Array.ConvertAll(_qb, Exp16.From); Exp16 s = default; for (int i = 0; i < N; i++) s = _ea[i] * _eb[i]; return s; }
        public Exp16 X_E16_Mul1() { _ea ??= Array.ConvertAll(_qa, Exp16.From); _eb ??= Array.ConvertAll(_qb, Exp16.From); Exp16 s = default; for (int i = 0; i < N; i++) s = Exp16.Mul1(_ea[i], _eb[i]); return s; }
        public ulong X_B96_Mul_Field() { ulong s = 0; for (int i = 0; i < N; i++) s += (_qa[i] * _qb[i]).LoBits; return s; }

        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_Add() { Proto96 s = default; for (int i = 0; i < N; i++) s = _qa[i] + _qb[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_AddScales() { Proto96 s = default; for (int i = 0; i < N; i++) s = _qa[i] + _qbDiff[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_Mul() { Proto96 s = default; for (int i = 0; i < N; i++) s = _qa[i] * _qb[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_Div() { Proto96 s = default; for (int i = 0; i < N; i++) s = _qa[i] / _qb[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_Chain() { Proto96 s = default; for (int i = 0; i < N; i++) s = _qa[i] / _qb[i] * _qc[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public Proto96 B96_MulToBig() { Proto96 s = default; for (int i = 0; i < N; i++) s = _q19a[i] * _q19b[i]; return s; }

        // variant A: System.Decimal inside, + and x delegated with an exactness check
        [Benchmark(OperationsPerInvoke = N)] public ProtoDec A_Add() { ProtoDec s = default; for (int i = 0; i < N; i++) s = _xa[i] + _xb[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDec A_AddScales() { ProtoDec s = default; for (int i = 0; i < N; i++) s = _xa[i] + _xbDiff[i]; return s; }
        [Benchmark(OperationsPerInvoke = N)] public ProtoDec A_Mul() { ProtoDec s = default; for (int i = 0; i < N; i++) s = _xa[i] * _xb[i]; return s; }
    }
}
