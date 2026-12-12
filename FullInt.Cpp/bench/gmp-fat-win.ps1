# The C++ API benchmark on Windows x64 against a fat GMP (one build that picks its kernels by the
# CPU at run time - as Linux distributions or MSYS2 ship it), not the vcpkg one: vcpkg builds GMP
# with MSVC and generic code, about 1.5x slower in the products and division than a fat build.
#
#   powershell -File FullInt.Cpp/bench/gmp-fat-win.ps1                 # builds, then runs twice
#   powershell -File FullInt.Cpp/bench/gmp-fat-win.ps1 -BenchArgs "--max 256"
#
# It takes MSYS2's mingw-w64-x86_64-gmp package (libgmp-10.dll, a fat build), makes an MSVC import
# library for it, configures the build directory out/build/x64-benchfat from the x64-bench preset
# (vcpkg for gmp.h only) and builds fullint_bench_api; the DLL goes next to the executable. CSVs to
# out/gmp-fat/run1.csv, run2.csv. Needs Visual Studio (found by vswhere), CMake, Ninja, vcpkg.
param([string]$Package = 'mingw-w64-x86_64-gmp-6.3.0-3-any.pkg.tar.zst',
      [string]$BenchArgs = '', [int]$Runs = 2, [switch]$NoRun)
$ErrorActionPreference = 'Stop'
$cpp = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $cpp 'out/gmp-fat'
$build = Join-Path $cpp 'out/build/x64-benchfat'
New-Item -ItemType Directory -Force $dir | Out-Null

# the MSVC environment (dumpbin, lib, cl) unless this shell has it
if (-not (Get-Command dumpbin -ErrorAction SilentlyContinue)) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    Import-Module (Join-Path $vs 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll')
    Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
}

$dll = Join-Path $dir 'mingw64/bin/libgmp-10.dll'
$lib = Join-Path $dir 'gmpfat.lib'
if (-not (Test-Path $lib)) {
    $zst = Join-Path $dir $Package
    if (-not (Test-Path $zst)) {
        Invoke-WebRequest "https://mirror.msys2.org/mingw/mingw64/$Package" -OutFile $zst
    }
    & "$env:SystemRoot\System32\tar.exe" -xf $zst -C $dir
    if ($LASTEXITCODE -ne 0) { throw "tar failed" }
    # the import library: the DLL's exports (the ordinal table of dumpbin /exports) -> a .def -> lib
    $ex = dumpbin /nologo /exports $dll | Select-String '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)' |
        ForEach-Object { $_.Matches[0].Groups[1].Value }
    $def = Join-Path $dir 'gmpfat.def'
    ("LIBRARY libgmp-10.dll`nEXPORTS`n" + ($ex -join "`n")) | Out-File -Encoding ascii $def
    lib /nologo /def:$def /machine:x64 /out:$lib | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "lib failed" }
}

Push-Location $cpp
try {
    cmake --preset x64-bench -B $build "-DGMP_LIBRARY=$lib" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "configure failed" }
    cmake --build $build --target fullint_bench_api
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
} finally { Pop-Location }
Copy-Item $dll $build -Force

if (-not $NoRun) {
    $exe = Join-Path $build 'fullint_bench_api.exe'
    for ($r = 1; $r -le $Runs; $r++) {
        Start-Sleep 10
        $a = @('--csv', (Join-Path $dir "run$r.csv"))
        if ($BenchArgs) { $a = ($BenchArgs -split ' ') + $a }
        & $exe @a | Tee-Object (Join-Path $dir "run$r.log")
    }
}
