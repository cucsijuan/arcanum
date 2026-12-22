#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Builds the console version here (it needs devkitPro and the console's runtime, which the export machines don't have) and
# adds it to the release of a tag: the game alone (the module is its own release), in a zip laid out as the SD card wants
# it. The home screen entry (port/forwarder in that checkout) isn't published: it is made with a console's keys.
#
# usage: tools/console_release.sh TAG
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
tag=${1:?tag}
console=../godot-switch
if [[ ! -x "$console/tools/build_arcanum.sh" ]]; then
    echo "note: no $console checkout, so the release has no console files" >&2
    exit 0
fi
echo "Building the console version…"
out=$(mktemp -d)
if ARCANUM_SRC="$PWD" "$console/tools/build_arcanum.sh" --no-module > "$out/build.log" 2>&1; then
    mkdir -p "$out/sd/switch/arcanum-nx"
    cp "$console/dist/switch/arcanum-nx/arcanum.nro" "$out/sd/switch/arcanum-nx/"
    (cd "$out/sd" && zip -qr "$out/Arcanum-$tag-console.zip" switch)
    gh release upload "$tag" "$out/Arcanum-$tag-console.zip" --clobber
else
    echo "warning: the console build failed ($out/build.log); the release has no console files" >&2
fi
