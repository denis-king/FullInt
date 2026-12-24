#!/usr/bin/env bash
# FullDecimal's release builds against FullInt at its tag (audit I14): a worktree of v<version> in
# $RUNNER_TEMP, exported as FULLINT_TREE; without the tag (a dry run before FullInt's release) the
# tree itself, with a warning.
#   bash .github/scripts/fullint-at-tag.sh <FullInt version> <tag exists: true|false>
set -euo pipefail
version=$1; tagged=$2
if [ "$tagged" = true ]; then
    git fetch --depth=1 origin "refs/tags/v$version:refs/tags/v$version"
    root="$RUNNER_TEMP/fullint-v$version"
    git worktree add --detach "$root" "v$version"
    echo "FullInt from its tag v$version: $root"
else
    root="$GITHUB_WORKSPACE"
    echo "::warning::FullInt v$version is not tagged yet: building against FullInt in the tree"
fi
echo "FULLINT_TREE=$root" >> "$GITHUB_ENV"
