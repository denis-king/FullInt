#!/usr/bin/env bash
# Adds a released version to the vcpkg registry: the branch vcpkg-registry of this repository
# (ports/<port> + versions/, the layout of a vcpkg git registry).
#   bash vcpkg/update-registry.sh <tag> [<registry worktree dir>]
# The tag names the port: v<version> is fullint (vcpkg/port), fulldecimal-v<version> is
# fulldecimal (vcpkg/port-fulldecimal, its fullint dependency at least the version of
# FullInt.Core.csproj at the tag). The port gets the version and the SHA-512 of the tag's source
# archive; the version becomes that port's baseline (the other ports' baselines are kept).
# Commits to the worktree's branch, does not push.
set -euo pipefail
TAG=$1
case "$TAG" in
    fulldecimal-v*) PORT=fulldecimal; V=${TAG#fulldecimal-v}; PORTSRC=port-fulldecimal ;;
    v*) PORT=fullint; V=${TAG#v}; PORTSRC=port ;;
    *) echo "unknown tag $TAG (v<version> or fulldecimal-v<version>)"; exit 1 ;;
esac
SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$SRC/.." && pwd)"
WT="${2:-$REPO/out/vcpkg-registry}"
URL="https://github.com/denis-king/FullNumerics/archive/$TAG.tar.gz"

sha=""
for i in 1 2 3 4 5; do
    # (a failed download must not leave the hash of an empty archive behind)
    sha=$(curl -fsSL "$URL" | sha512sum | cut -d' ' -f1) && break
    sha=""
    sleep 10
done
[ -n "$sha" ] || { echo "cannot download $URL"; exit 1; }
echo "$TAG: SHA512 $sha"

# the worktree of the branch (an orphan branch the first time)
if [ ! -d "$WT/.git" ] && [ ! -f "$WT/.git" ]; then
    if git -C "$REPO" rev-parse --verify -q vcpkg-registry > /dev/null \
       || git -C "$REPO" fetch -q origin vcpkg-registry:vcpkg-registry 2> /dev/null; then
        git -C "$REPO" worktree add -q "$WT" vcpkg-registry
    else
        git -C "$REPO" worktree add -q --orphan -b vcpkg-registry "$WT"
        printf '# FullInt vcpkg registry\n\nThe vcpkg port of FullInt (https://github.com/denis-king/FullNumerics),\nupdated by its publish workflow; usage: docs/CPP_INSTALL.md there.\n' > "$WT/README.md"
    fi
fi
cd "$WT"

# the FullInt version the tag builds on (FullDecimal's minimum fullint)
FIV=""
if [ "$PORT" = fulldecimal ]; then
    FIV=$(git -C "$REPO" show "$TAG:FullInt.Core/FullInt.Core.csproj" | sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p')
    [ -n "$FIV" ] || { echo "cannot read FullInt.Core.csproj at $TAG"; exit 1; }
fi

# 1. the port
mkdir -p "ports/$PORT"
sed "s/@SHA512@/$sha/" "$SRC/$PORTSRC/portfile.cmake" > "ports/$PORT/portfile.cmake"
sed -e "s/@VERSION@/$V/" -e "s/@FULLINT_VERSION@/$FIV/" "$SRC/$PORTSRC/vcpkg.json" > "ports/$PORT/vcpkg.json"
cp "$SRC/$PORTSRC/usage" "ports/$PORT/usage"
git add -A
git -c user.name="${GIT_NAME:-Denys Omelianenko}" -c user.email="${GIT_EMAIL:-denis-king@ukr.net}" \
    commit -q -m "$PORT $V: the port" || echo "the port is unchanged"

# 2. the versions: the port's git tree for this version, the baseline (the other ports' kept)
tree=$(git rev-parse "HEAD:ports/$PORT")
mkdir -p "versions/${PORT:0:1}-"
PY=python3; $PY -c '' 2> /dev/null || PY=python
$PY - "$PORT" "$V" "$tree" <<'EOF'
import json, os, sys
port, v, tree = sys.argv[1], sys.argv[2], sys.argv[3]
p = 'versions/%s-/%s.json' % (port[0], port)
d = json.load(open(p)) if os.path.exists(p) else {'versions': []}
d['versions'] = [e for e in d['versions'] if e.get('version-semver') != v]
d['versions'].insert(0, {'git-tree': tree, 'version-semver': v, 'port-version': 0})
json.dump(d, open(p, 'w'), indent=2); open(p, 'a').write('\n')
# the baseline merged: the other ports keep theirs
bp = 'versions/baseline.json'
b = json.load(open(bp)) if os.path.exists(bp) else {'default': {}}
b.setdefault('default', {})[port] = {'baseline': v, 'port-version': 0}
json.dump(b, open(bp, 'w'), indent=2); open(bp, 'a').write('\n')
EOF
git add -A
git -c user.name="${GIT_NAME:-Denys Omelianenko}" -c user.email="${GIT_EMAIL:-denis-king@ukr.net}" \
    commit -q -m "$PORT $V: versions, baseline" || echo "the versions are unchanged"
git log --oneline -3
echo "registry commit: $(git rev-parse HEAD)"
