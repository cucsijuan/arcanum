#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Publishes a game release on itch.io: downloads its Linux and Windows zips from the GitHub release and pushes each to
# its channel with butler (https://itch.io/docs/butler/), the release's version as the version players see. With
# ITCH_BUNDLE=<module zip>, that content module goes in both, next to the executable: the game offers to install it at
# its first start. Without it, only the game goes there.
#
# usage: ITCH_TARGET=<user>/<game> [ITCH_BUNDLE=<module zip>] tools/itch_push.sh X.Y.Z [--dry-run]
# Once: install butler and run `butler login`. --dry-run only downloads the zips and says what would be pushed.
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
die() { echo "error: $*" >&2; exit 1; }
version="" dry=0
for arg in "$@"; do
    case "$arg" in
        --dry-run) dry=1 ;;
        -*) die "unknown option $arg" ;;
        *) version=${arg#v} ;;
    esac
done
[[ -n "$version" ]] || die "usage: ITCH_TARGET=<user>/<game> tools/itch_push.sh X.Y.Z [--dry-run]"
[[ -n "${ITCH_TARGET:-}" ]] || die "set ITCH_TARGET to the itch.io page, as <user>/<game>"
(( dry )) || command -v butler >/dev/null || die "butler isn't installed (https://itch.io/docs/butler/)"
if [[ -n "${ITCH_BUNDLE:-}" ]]; then
    names=$(unzip -Z1 "$ITCH_BUNDLE" 2>/dev/null) || true
    grep -qE '(^|/)manifest\.json$' <<< "$names" || die "$ITCH_BUNDLE isn't a content module zip"
fi
tag="v$version"

out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
gh release download "$tag" -D "$out" -p "Arcanum-$tag-linux.zip" -p "Arcanum-$tag-windows.zip" \
    || die "the release $tag has no Linux/Windows zips"
for channel in linux windows; do
    zip="$out/Arcanum-$tag-$channel.zip"
    [[ -f "$zip" ]] || die "missing $zip"
    # The release itself never holds a content module: only the one asked for goes in, as its zip.
    names=$(unzip -Z1 "$zip") || die "$zip can't be read"
    if grep -qE '(^|/)(manifest\.json|sources\.json|card-data\.bin)$' <<< "$names"; then
        die "$zip holds content module files"
    fi
    if [[ -n "${ITCH_BUNDLE:-}" ]]; then
        zip -q -0 -j "$zip" "$ITCH_BUNDLE" || die "couldn't add $ITCH_BUNDLE to $zip"
    fi
    if (( dry )); then
        echo "would push $(basename "$zip")${ITCH_BUNDLE:+ with $(basename "$ITCH_BUNDLE")} to $ITCH_TARGET:$channel as $version"
    else
        butler push "$zip" "$ITCH_TARGET:$channel" --userversion "$version"
    fi
done
(( dry )) || butler status "$ITCH_TARGET"
