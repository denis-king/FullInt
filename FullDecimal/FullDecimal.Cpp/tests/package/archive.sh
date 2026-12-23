#!/usr/bin/env bash
# A FullDecimal C++ release archive (Linux, macOS): FullInt.Cpp built and installed into a prefix of
# its own (it has its own archive), FullDecimal.Cpp built against it in Debug and Release and
# installed into the archive's prefix (the Debug library with a d), then a consumer built through
# find_package against both prefixes, in both configurations, and run; then the prefix packed as
# <name>.tar.gz.
#   bash FullDecimal/FullDecimal.Cpp/tests/package/archive.sh <name> <out dir> [extra cmake arguments...]
# FULLINT_ROOT: the tree whose FullInt.Cpp is built (the release: a worktree of FullInt's tag, so the
# archive is built against the FullInt it depends on); this repository by default.
set -euo pipefail
FD="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
FI="$(cd "${FULLINT_ROOT:-$FD/../..}/FullInt.Cpp" && pwd)"
NAME=$1; OUT=$2; shift 2
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"
WORK="$(mktemp -d)"
FULLINT="$WORK/fullint"
PREFIX="$WORK/$NAME"

echo "== FullInt, Debug and Release (for the build only)"
for c in Debug Release; do
    cmake -S "$FI" -B "$WORK/fi-$c" -G Ninja -DCMAKE_BUILD_TYPE=$c -DFULLINT_BUILD_TOOLS=OFF \
        -DCMAKE_POSITION_INDEPENDENT_CODE=ON "$@" > /dev/null
    cmake --build "$WORK/fi-$c" --target fullint > /dev/null
    cmake --install "$WORK/fi-$c" --prefix "$FULLINT" > /dev/null
done

echo "== $NAME: the library, Debug and Release"
for c in Debug Release; do
    # position-independent code: the static library links into shared libraries as well
    cmake -S "$FD" -B "$WORK/fd-$c" -G Ninja -DCMAKE_BUILD_TYPE=$c -DFULLDECIMAL_FIND_FULLINT=ON \
        -DFULLDECIMAL_BUILD_TESTS=OFF -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DCMAKE_PREFIX_PATH="$FULLINT" "$@" > /dev/null
    cmake --build "$WORK/fd-$c" > /dev/null
    cmake --install "$WORK/fd-$c" --prefix "$PREFIX" > /dev/null
done
(cd "$PREFIX" && find . -type f | sort | sed 's/^/  /')

echo "== $NAME: find_package from the archive's contents"
for c in Debug Release; do
    cmake -S "$FD/tests/package" -B "$WORK/find-$c" -G Ninja -DCMAKE_BUILD_TYPE=$c \
        -DCMAKE_PREFIX_PATH="$FULLINT;$PREFIX" "$@" > /dev/null
    cmake --build "$WORK/find-$c" > /dev/null
    echo -n "  $c: "; "$WORK/find-$c/package_test"
done

tar -C "$WORK" -czf "$OUT/$NAME.tar.gz" "$NAME"
echo "== $OUT/$NAME.tar.gz"
