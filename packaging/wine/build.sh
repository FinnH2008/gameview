#!/usr/bin/env bash
# Übersetzt die eine Datei von Wine, die Gameview für Steam auf dem Mac ändert: kernelbase.dll, für 64 und 32 Bit.
# Wine steht unter der LGPL 2.1; die Änderung ist steam-browser.patch, der Quelltext kommt unverändert von WineHQ (Spiegel auf GitHub).
# Die Version muss zum Wine passen, das die App lädt (WindowsSteam.Wine).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
tag=wine-11.23
work=$(mktemp -d)
git clone --quiet --depth 1 --branch "$tag" https://github.com/wine-mirror/wine.git "$work/src"
git -C "$work/src" apply "$here/steam-browser.patch"
mkdir "$work/build" && cd "$work/build"
../src/configure --enable-archs=i386,x86_64 --without-x --without-freetype --disable-tests > configure.log || { tail -30 configure.log; exit 1; }
make -j"$(nproc)" dlls/kernelbase/x86_64-windows/kernelbase.dll dlls/kernelbase/i386-windows/kernelbase.dll > make.log 2>&1 || { tail -40 make.log; exit 1; }
for arch in x86_64-windows i386-windows; do
  mkdir -p "$here/out/$arch"
  cp "dlls/kernelbase/$arch/kernelbase.dll" "$here/out/$arch/"
done
