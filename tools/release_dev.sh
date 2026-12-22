#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Publishes a development release from the develop branch: the content module (when it changed since its last one), then
# the game. They are pre-releases on GitHub, seen only by games set to development versions; itch.io, the wiki and the
# career service aren't touched (that is tools/release.sh, from main). Their notes are the commits since the last release.
#
# The versions count up by themselves: after 0.73.0-dev.2 comes 0.73.0-dev.3, and after the public 0.73.0, 0.74.0-dev.1.
# The tag is the version without a "v" (tags starting with v are public releases, which update the career service).
#
# usage: tools/release_dev.sh [--console] [--module DIR] [--dry-run]
#   --console    also builds the console version here and adds it (needs ../godot-switch; takes several minutes)
#   --module DIR the content module's checkout (../arcanum-classic by default; "none" to leave it out)
#   --dry-run    says what would be published and changes nothing
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
die() { echo "error: $*" >&2; exit 1; }
console=0 dry=0 module=../arcanum-classic
while (( $# )); do
    case "$1" in
        --console) console=1 ;;
        --dry-run) dry=1 ;;
        --module) module=${2:?--module needs a folder}; shift ;;
        *) die "unknown option $1" ;;
    esac
    shift
done
command -v gh >/dev/null || die "the GitHub CLI (gh) is needed"

# The version after $1: the next development release of its number, or the first one of the next.
next() {
    if [[ "$1" =~ ^([0-9]+\.[0-9]+\.[0-9]+)-dev\.([0-9]+)$ ]]; then echo "${BASH_REMATCH[1]}-dev.$(( BASH_REMATCH[2] + 1 ))"
    elif [[ "$1" =~ ^([0-9]+)\.([0-9]+)\.[0-9]+$ ]]; then echo "${BASH_REMATCH[1]}.$(( BASH_REMATCH[2] + 1 )).0-dev.1"
    else die "'$1' isn't a version"; fi
}
# A checkout ready to release: on develop, nothing uncommitted, up to date with GitHub.
ready() {
    [[ "$(git -C "$1" branch --show-current)" == develop ]] || die "$1 isn't on develop"
    [[ -z "$(git -C "$1" status --porcelain --untracked-files=no)" ]] || die "$1 has uncommitted changes"
    git -C "$1" fetch -q origin
    git -C "$1" merge-base --is-ancestor origin/develop HEAD || die "$1 is behind GitHub: pull first"
}
# Waits for the release workflow of a tag. $1: folder, $2: tag
published() {
    local run=""
    for _ in $(seq 20); do
        run=$(cd "$1" && gh run list --workflow release.yml --branch "$2" -L 1 --json databaseId --jq '.[0].databaseId // empty')
        [[ -n "$run" ]] && break
        sleep 3
    done
    [[ -n "$run" ]] || die "the release workflow of $2 didn't start"
    (cd "$1" && gh run watch "$run" --exit-status -i 30 >/dev/null) || die "the release build of $2 failed: gh run view $run --log-failed"
    (cd "$1" && gh release view "$2" --json url --jq .url)
}

ready .
game=$(next "$(sed -n 's/^config\/version="\(.*\)"/\1/p' project.godot)")
content=""
if [[ "$module" != none ]]; then
    ready "$module"
    last=$(git -C "$module" describe --tags --abbrev=0 2>/dev/null || true)
    if [[ -z "$last" ]] || ! git -C "$module" diff --quiet "$last" HEAD -- . ':!manifest.json'; then
        content=$(next "$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$module/manifest.json" | head -1)")
    fi
fi
echo "Game: $game"
echo "Module: ${content:-no changes, not released}"
(( dry )) && exit 0

sed -i "s/^config\/version=\".*\"/config\/version=\"$game\"/" project.godot
echo "Building and testing…"
dotnet run --project tools/ExtractTexts -- --check >/dev/null || die "texts left to translate (docs/localization.md)"
if [[ "$module" != none ]]; then
    dotnet run --project tools/ExtractTexts -- --module "$module" --check >/dev/null || die "the module has texts left to translate (docs/localization.md)"
fi
dotnet build Arcanum.csproj -v q -nologo | tail -3
for t in tests/*/; do dotnet test "$t" -v q --nologo | grep -E "Passed!|Failed!" || die "tests failed in $t"; done
git commit -q -m "Version $game" project.godot
git push -q origin develop # before the module: its build uses the game's code

if [[ -n "$content" ]]; then
    sed -i "0,/\"version\": *\"[^\"]*\"/s//\"version\": \"$content\"/" "$module/manifest.json"
    git -C "$module" commit -q -m "Version $content" manifest.json
    git -C "$module" tag "$content"
    git -C "$module" push -q origin develop "refs/tags/$content"
    echo "Building the module's release…"
    published "$module" "$content"
fi

git tag "$game"
git push -q origin "refs/tags/$game"
echo "Building the game's release…"
published . "$game"
if (( console )); then tools/console_release.sh "$game"; fi
