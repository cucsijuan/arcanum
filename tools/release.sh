#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Cuts a public game release from main (tools/release_dev.sh makes the development ones, from develop): asks for the
# version, sets it in project.godot, makes sure the release notes exist
# (docs/releases/vX.Y.Z.md, opened in $EDITOR from the last notes when missing), commits, pushes, and pushes the tag
# vX.Y.Z; GitHub Actions then exports Linux/Windows and publishes the release (.github/workflows/release.yml); then,
# when ../godot-switch is there, it builds the console version here and adds it to the release; with ITCH_TARGET set
# and butler installed it pushes the release to itch.io (tools/itch_push.sh); last it updates the wiki from docs/
# (tools/wiki_sync.py).
#
# usage: tools/release.sh                              (asks for everything; run from anywhere inside the repository)
#        tools/release.sh X.Y.Z --yes [--test-export]  (no questions: the notes must already exist; --test-export runs
#                                                       the export on GitHub before tagging)
#        --merge-develop  first merges develop into main (from a clean checkout of either); after the release, develop
#                         starts again from it. The module's own public release goes first.
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
ask() { local answer; read -r -p "$1" answer; printf '%s' "$answer"; }
die() { echo "error: $*" >&2; exit 1; }
version="" yes=0 test_export=0 merge=0
for arg in "$@"; do
    case "$arg" in
        --yes) yes=1 ;;
        --test-export) test_export=1 ;;
        --merge-develop) merge=1 ;;
        -*) die "unknown option $arg" ;;
        *) version=$arg ;;
    esac
done
(( yes )) && [[ -z "$version" ]] && die "--yes needs the version"
# Yes without asking when --yes was given.
confirm() { (( yes )) || [[ "$(ask "$1")" == [yY]* ]]; }
# Commits what changed (nothing when rerun after a commit that wasn't tagged) and pushes main.
commit() { git add -u && git add "$notes"; git diff --cached --quiet || git commit -q -m "Version $version"; git push -q origin main; }

command -v gh >/dev/null || die "the GitHub CLI (gh) is needed"
if (( merge )); then
    [[ -z "$(git status --porcelain --untracked-files=no)" ]] || die "uncommitted changes: commit them on develop first"
    git fetch -q origin
    git merge-base --is-ancestor origin/develop develop || die "develop is behind GitHub: pull first"
    git checkout -q main
    git merge -q --ff-only origin/main
    git merge -q --no-ff -m "Merge develop" develop || die "main and develop conflict: solve the merge, commit it and run this again without --merge-develop"
fi
[[ "$(git branch --show-current)" == main ]] || die "not on main"

current=$(sed -n 's/^config\/version="\(.*\)"/\1/p' project.godot)
echo "Current version: $current (last tag: $(git describe --tags --abbrev=0 2>/dev/null || echo none))"
[[ -n "$version" ]] || version=$(ask "New version (X.Y.Z): ")
version=${version#v}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "'$version' isn't X.Y.Z"
tag="v$version"
git rev-parse -q --verify "refs/tags/$tag" >/dev/null && die "tag $tag already exists"
git ls-remote --exit-code --tags origin "$tag" >/dev/null 2>&1 && die "tag $tag already exists on GitHub"

# Changes to tracked files go into the release commit; show them first.
if [[ -n "$(git status --porcelain --untracked-files=no)" ]]; then
    git status --short --untracked-files=no
    confirm "These changes will be committed with the release. Continue? [y/N] " || exit 1
fi

notes="docs/releases/$tag.md"
if [[ ! -f "$notes" ]]; then
    (( yes )) && die "$notes is missing (write it before releasing with --yes)"
    last=$(ls docs/releases/v*.md 2>/dev/null | sort -V | tail -1 || true)
    { echo "## What's new"; echo "- "; echo
      [[ -n "$last" ]] && sed -n '/^## Install/,$p' "$last"; } > "$notes"
    ${EDITOR:-nano} "$notes"
fi
grep -q '^- [^ ]' "$notes" || die "$notes has no entries under \"What's new\""
echo "----- $notes -----"; cat "$notes"; echo "-----"

sed -i "s/^config\/version=\".*\"/config\/version=\"$version\"/" project.godot

echo "Building and testing…"
dotnet run --project tools/ExtractTexts -- --check >/dev/null || die "texts left to translate (docs/localization.md)"
dotnet build Arcanum.csproj -v q -nologo | tail -3
for t in tests/*/; do dotnet test "$t" -v q --nologo | grep -E "Passed!|Failed!" || die "tests failed in $t"; done

if (( test_export )) || { (( ! yes )) && [[ "$(ask "Test the export on GitHub first (about 5 minutes)? [y/N] ")" == [yY]* ]]; }; then
    commit
    gh workflow run release.yml --ref main
    sleep 5
    run=$(gh run list --workflow release.yml -L 1 --json databaseId --jq '.[0].databaseId')
    gh run watch "$run" --exit-status -i 30 >/dev/null || die "export test failed: gh run view $run --log-failed"
    echo "Export test passed."
else
    commit
fi

confirm "Publish $tag now? [y/N] " || { echo "Not published (the commit is pushed; rerun to tag it)."; exit 0; }
git tag "$tag" && git push -q origin "$tag"
sleep 5
run=$(gh run list --workflow release.yml -L 1 --json databaseId --jq '.[0].databaseId')
echo "Building the release…"
gh run watch "$run" --exit-status -i 30 >/dev/null || die "release build failed: gh run view $run --log-failed"
tools/console_release.sh "$tag"
gh release view "$tag" --json url,assets --jq '.url, (.assets[].name)'
# The store page (tools/itch_push.sh), when butler is set up here and ITCH_TARGET names the page.
if [[ -n "${ITCH_TARGET:-}" ]] && command -v butler >/dev/null; then
    tools/itch_push.sh "$version" || echo "warning: itch.io wasn't updated (rerun tools/itch_push.sh $version)" >&2
fi
# The wiki mirrors docs/ (the guide, the developer docs and the release notes).
tools/wiki_sync.py --push || echo "warning: the wiki wasn't updated (rerun tools/wiki_sync.py --push)" >&2
# Development goes on from the release.
if (( merge )); then
    git checkout -q develop && git merge -q --ff-only main && git push -q origin develop
fi
