#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Fetches the OpenSSL 3 libraries the Linux build carries for systems that have only a newer OpenSSL (.NET 8 can't use
# OpenSSL 4 and stops the game at once without a usable one): libcrypto.so.3 and libssl.so.3 from a fixed AlmaLinux 9
# package (built for glibc 2.34, the certificate and settings paths of Red Hat systems), checked against its sha256, and
# their license. Arcanum.csproj adds them to Linux exports when they're in build/openssl; scripts/Client/OpenSslLoader.cs
# loads them only when the system has no OpenSSL 3 or 1.1 of its own.
#
# usage: tools/linux_openssl.sh        (writes build/openssl/; does nothing when it's already there)
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
die() { echo "error: $*" >&2; exit 1; }
version=3.5.10-1.el9_9
sha256=9dda41750bf1ba8e124a9d5213a7fceb1e434ec49b9b6b2cf2ca043ceb5c5855
rpm="openssl-libs-$version.x86_64.rpm"
urls=(
    "https://repo.almalinux.org/almalinux/9.9/BaseOS/x86_64/os/Packages/$rpm"
    "https://vault.almalinux.org/9.9/BaseOS/x86_64/os/Packages/$rpm"
)
out=build/openssl
if [[ -f "$out/libssl.so.3" && -f "$out/libcrypto.so.3" && -f "$out/$version" ]]; then exit 0; fi
command -v rpm2cpio >/dev/null && command -v cpio >/dev/null || die "rpm2cpio and cpio are needed (apt install rpm2cpio cpio)"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
for url in "${urls[@]}"; do
    curl -fsSL -o "$work/$rpm" "$url" && break
done
[[ -f "$work/$rpm" ]] || die "couldn't download $rpm"
echo "$sha256  $work/$rpm" | sha256sum -c --quiet - || die "$rpm isn't the expected package"
(cd "$work" && rpm2cpio "$rpm" | cpio -idm --quiet ./usr/lib64/libssl.so.3.5.10 ./usr/lib64/libcrypto.so.3.5.10 ./usr/share/licenses/openssl-libs/LICENSE.txt)

mkdir -p "$out"
rm -f "$out"/*
# Named by their soname, the name .NET asks for.
cp "$work/usr/lib64/libssl.so.3.5.10" "$out/libssl.so.3"
cp "$work/usr/lib64/libcrypto.so.3.5.10" "$out/libcrypto.so.3"
cp "$work/usr/share/licenses/openssl-libs/LICENSE.txt" "$out/OPENSSL-LICENSE.txt"
touch "$out/$version"
echo "OpenSSL $version libraries in $out"
