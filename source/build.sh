#!/usr/bin/env bash
# Copyright (c) 2026 Aporia Nous. See LICENSE.
# Cross-compile the Windows binaries from Linux with mingw-w64 and Mono.
set -euo pipefail
cd "$(dirname "$0")"
mcs -nologo -target:winexe -optimize+ -codepage:65001 -win32manifest:app.manifest \
  -resource:items_1.04.csv,items.csv \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll \
  -out:../SkyesSatchel.exe SkyesSatchel.cs
x86_64-w64-mingw32-windres skyes_satchel.rc -O coff -o skyes_satchel.res
x86_64-w64-mingw32-gcc -std=gnu11 -O2 -shared -s -static-libgcc \
  -Wl,--dynamicbase,--nxcompat,--high-entropy-va \
  -o ../skyes_satchel.dll skyes_satchel.c skyes_satchel.res
rm -f skyes_satchel.res
echo "Built ../SkyesSatchel.exe and ../skyes_satchel.dll"
