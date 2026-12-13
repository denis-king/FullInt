using System;
using System.Runtime.CompilerServices;

namespace FullNumerics
{
    /// <summary>
    /// The assembly's initializer, once, before anything of it is used: first the native library's
    /// resolver (before any DllImport binds), then FULLINT_PROFILE=auto (FullIntTuning.ApplyStartupIfAuto:
    /// first-run tuning, only when asked). One initializer, so the order is fixed.
    /// </summary>
    internal static class ModuleStartup
    {
#pragma warning disable CA2255   // a library on purpose: see above
        [ModuleInitializer]
        internal static void Run()
        {
#if NET5_0_OR_GREATER
            NativeLibraryResolver.Register();
#endif
            FullIntTuning.ApplyStartupIfAuto();
        }
#pragma warning restore CA2255
    }
}

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    // netstandard2.0 has no such attribute; the compiler needs only its name (.NET Framework runs
    // module initializers)
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute { }
}
#endif
