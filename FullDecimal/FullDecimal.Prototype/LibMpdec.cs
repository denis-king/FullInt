#if NET
using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// A thin P/Invoke wrapper over libmpdec 4.0.1 (BSD; the engine of Python's decimal), for the
    /// prototype's checks and benchmarks only: never used by FullDecimal itself. The DLL is built
    /// from source into out/thirdparty (see the csproj). Only what the checks and benchmarks need.
    /// </summary>
    internal static unsafe class LibMpdec
    {
        const string Dll = "libmpdec-4.0.1";
        public const int RoundHalfEven = 6;            // MPD_ROUND_HALF_EVEN
        public const long MaxPrec = 999999999999999999L;
        public const uint Inexact = 0x40;              // MPD_Inexact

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
        // the status is OR-ed into: pass it zeroed (by ref) when it is read
        [DllImport(Dll, EntryPoint = "mpd_qdiv")] public static extern void mpd_qdiv_st(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, ref uint status);
        [DllImport(Dll)] public static extern void mpd_qrescale(IntPtr r, IntPtr a, long exp, IntPtr ctx, out uint status);
        [DllImport(Dll)] public static extern void mpd_qdivint(IntPtr r, IntPtr a, IntPtr b, IntPtr ctx, out uint status);

        // libmpdec frees its strings through a function pointer variable (extern void (*mpd_free)(void*))
        static readonly delegate* unmanaged[Cdecl]<IntPtr, void> _free = LoadFree();

        static delegate* unmanaged[Cdecl]<IntPtr, void> LoadFree()
        {
            IntPtr lib = NativeLibrary.Load(Dll, typeof(LibMpdec).Assembly, null);
            return (delegate* unmanaged[Cdecl]<IntPtr, void>)Marshal.ReadIntPtr(NativeLibrary.GetExport(lib, "mpd_free"));
        }

        /// <summary>A context: a native block (mpd_context_t is 48 bytes on 64-bit), traps off.</summary>
        public static IntPtr NewContext(long prec, int round = RoundHalfEven)
        {
            IntPtr ctx = Marshal.AllocHGlobal(128);
            mpd_maxcontext(ctx);
            mpd_qsettraps(ctx, 0);
            if (mpd_qsetprec(ctx, prec) == 0) throw new ArgumentOutOfRangeException(nameof(prec));
            mpd_qsetround(ctx, round);
            return ctx;
        }

        public static void SetPrec(IntPtr ctx, long prec)
        {
            if (mpd_qsetprec(ctx, prec) == 0) throw new ArgumentOutOfRangeException(nameof(prec));
        }

        /// <summary>A number from a FullDecimal-style (mantissa, scale): "m" "E" "-scale", exact.</summary>
        public static IntPtr New(FullInt mantissa, int scale, IntPtr exactCtx)
        {
            IntPtr d = mpd_qnew();
            string s = mantissa.ToString(CultureInfo.InvariantCulture) + "E" + (-(long)scale).ToString(CultureInfo.InvariantCulture);
            mpd_qset_string(d, s, exactCtx, out uint status);
            if ((status & Inexact) != 0) throw new InvalidOperationException("libmpdec: inexact conversion");
            return d;
        }

        public static string ToSci(IntPtr d)
        {
            IntPtr p = mpd_to_sci(d, 1);
            try { return Marshal.PtrToStringAnsi(p)!; }
            finally { _free(p); }
        }

        /// <summary>A libmpdec result in ProtoDecimal's (mantissa, scale) terms, via its sci string.</summary>
        public static ProtoDecimal ToProto(IntPtr d)
        {
            string s = ToSci(d);
            int exp = 0;
            int e = s.IndexOfAny(new[] { 'E', 'e' });
            if (e >= 0) { exp = int.Parse(s.Substring(e + 1), CultureInfo.InvariantCulture); s = s.Substring(0, e); }
            int dot = s.IndexOf('.');
            if (dot >= 0) { exp -= s.Length - dot - 1; s = s.Remove(dot, 1); }
            return ProtoDecimal.FromBig(FullInt.Parse(s, CultureInfo.InvariantCulture), -exp);
        }
    }
}
#endif
