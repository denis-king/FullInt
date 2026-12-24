#if NET
using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FullNumerics.DecimalBenchmarks
{
    /// <summary>
    /// A thin P/Invoke wrapper over libmpdec 4.0.1 (BSD; the engine of Python's decimal), for the
    /// benchmarks only. Results go into a reused number, as libmpdec is used.
    /// </summary>
    internal static unsafe class LibMpdec
    {
        const string Dll = "libmpdec-4.0.1";
        public const int RoundHalfEven = 6;            // MPD_ROUND_HALF_EVEN
        public const long MaxPrec = 999999999999999999L;

        [DllImport(Dll)] public static extern IntPtr mpd_qnew();
        [DllImport(Dll)] public static extern void mpd_del(IntPtr dec);
        [DllImport(Dll)] public static extern void mpd_maxcontext(IntPtr ctx);
        [DllImport(Dll)] public static extern int mpd_qsetprec(IntPtr ctx, long prec);
        [DllImport(Dll)] public static extern int mpd_qsetround(IntPtr ctx, int round);
        [DllImport(Dll)] public static extern int mpd_qsettraps(IntPtr ctx, uint flags);
        [DllImport(Dll)] public static extern void mpd_qset_string(IntPtr dec, [MarshalAs(UnmanagedType.LPStr)] string s, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern IntPtr mpd_to_sci(IntPtr dec, int fmt);
        [DllImport(Dll)] public static extern void mpd_qadd(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qmul(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qdiv(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qsqrt(IntPtr r, IntPtr a, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qexp(IntPtr r, IntPtr a, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qln(IntPtr r, IntPtr a, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qlog10(IntPtr r, IntPtr a, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qpow(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qquantize(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);

        static readonly delegate* unmanaged[Cdecl]<IntPtr, void> _free = LoadFree();

        static delegate* unmanaged[Cdecl]<IntPtr, void> LoadFree()
        {
            IntPtr lib = NativeLibrary.Load(Dll, typeof(LibMpdec).Assembly, null);
            return (delegate* unmanaged[Cdecl]<IntPtr, void>)Marshal.ReadIntPtr(NativeLibrary.GetExport(lib, "mpd_free"));
        }

        public static bool Available
        {
            get
            {
                try { return NativeLibrary.TryLoad(Dll, typeof(LibMpdec).Assembly, null, out _); }
                catch { return false; }
            }
        }

        /// <summary>A context (mpd_context_t, 48 bytes on 64-bit), traps off, half even.</summary>
        public static IntPtr NewContext(long prec)
        {
            IntPtr ctx = Marshal.AllocHGlobal(128);
            mpd_maxcontext(ctx);
            mpd_qsettraps(ctx, 0);
            if (mpd_qsetprec(ctx, prec) == 0) throw new ArgumentOutOfRangeException(nameof(prec));
            mpd_qsetround(ctx, RoundHalfEven);
            return ctx;
        }

        public static IntPtr New(FullDecimal value, IntPtr exactCtx)
        {
            IntPtr d = mpd_qnew();
            string s = value.Mantissa.ToString(CultureInfo.InvariantCulture) + "E" + (-(long)value.Scale).ToString(CultureInfo.InvariantCulture);
            mpd_qset_string(d, s, exactCtx, out _);
            return d;
        }

        public static string ToSci(IntPtr d)
        {
            IntPtr p = mpd_to_sci(d, 1);
            try { return Marshal.PtrToStringAnsi(p)!; }
            finally { _free(p); }
        }
    }
}
#endif
