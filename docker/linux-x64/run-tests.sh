#!/usr/bin/env bash
# Inside the container: copies the sources from /src (the repository, read-only) to /work, builds
# the C++ library and its tests against GMP (NASM elf64: the System V entries of abi.inc) and runs
# them with the CPU's kernels and with FULLINT_CPU=baseline; then the .NET tests.
#   CPP=0 / CSHARP=0 skip a part; BENCH=1: the C++ API benchmark against GMP after the tests
#   (BENCH_ARGS passed on, e.g. "--max 1024"; its CSV to /out when mounted). GMP_NATIVE=1: against
#   GMP 6.3.0 built from source for this CPU (configure's own guess: its asm and thresholds - the
#   strongest reference; Ubuntu's libgmp is a generic x86-64 build), kept in /out/gmp-native
#   (configure without CPP: to it CPP is the C preprocessor).
set -euo pipefail

SRC=/src
WORK=/work/fullint
rm -rf "$WORK"
mkdir -p "$WORK"
tar -C "$SRC" \
    --exclude=.git --exclude=out --exclude=bin --exclude=Bin --exclude=obj \
    --exclude=vcpkg_installed --exclude=BenchmarkDotNet.Artifacts --exclude=TestResults \
    -cf - . | tar -C "$WORK" -xf -

echo "== $(uname -srm), $(gcc --version | head -1), $(nasm -v), dotnet $(dotnet --version)"
grep -m1 "model name" /proc/cpuinfo || true

GMP_ARGS=()
if [[ "${GMP_NATIVE:-0}" == 1 ]]; then
    G=/out/gmp-native
    if [[ ! -f $G/lib/libgmp.a ]]; then
        echo "== GMP 6.3.0 from source for this CPU -> $G"
        (cd /tmp && curl -sSfLO https://ftp.gnu.org/gnu/gmp/gmp-6.3.0.tar.xz && tar xf gmp-6.3.0.tar.xz \
            && cd gmp-6.3.0 && env -u CPP ./configure --prefix=$G --disable-shared --enable-static > /tmp/gmp-configure.log \
            && grep -m1 'checking host system type' /tmp/gmp-configure.log > $G.host \
            && make -j"$(nproc)" > /dev/null && make install > /dev/null)
    fi
    echo "== GMP built for: $(cat $G.host 2>/dev/null)"
    GMP_ARGS=(-DGMP_INCLUDE_DIR=$G/include -DGMP_LIBRARY=$G/lib/libgmp.a -DGMPXX_LIBRARY=GMPXX_LIBRARY-NOTFOUND)
fi

if [[ "${CPP:-1}" == 1 || "${BENCH:-0}" == 1 ]]; then
    echo "== C++: configure"
    cmake -S "$WORK/FullInt.Cpp" -B "$WORK/build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DFULLINT_WITH_GMP=ON "${GMP_ARGS[@]}"
fi

if [[ "${CPP:-1}" == 1 ]]; then
    echo "== C++: build"
    cmake --build "$WORK/build" --target fullint_tests
    echo "== C++ tests (the CPU's kernels)"
    "$WORK/build/fullint_tests"
    echo "== C++ tests (FULLINT_CPU=baseline)"
    FULLINT_CPU=baseline "$WORK/build/fullint_tests"
fi

if [[ "${BENCH:-0}" == 1 ]]; then
    echo "== C++ API benchmark against GMP"
    cmake --build "$WORK/build" --target fullint_bench_api
    CSV=()
    NAME=bench_linux_x64
    [[ "${GMP_NATIVE:-0}" == 1 ]] && NAME=bench_linux_x64_gmpnative
    [[ -d /out ]] && CSV=(--csv /out/$NAME.csv)
    "$WORK/build/fullint_bench_api" ${BENCH_ARGS:-} "${CSV[@]}"
fi

if [[ "${CSHARP:-1}" == 1 ]]; then
    echo "== .NET tests (net8.0: the asm core from libFullIntOperations_linux_x64.so)"
    dotnet test "$WORK/FullInt.Tests" -c Release -f net8.0
    echo "== .NET tests (net8.0, FULLINT_CPU=baseline)"
    FULLINT_CPU=baseline dotnet test "$WORK/FullInt.Tests" -c Release -f net8.0 --no-build
fi
