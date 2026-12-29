#!/bin/bash
# Recompiles the shader (needs the Windows SDK). The compiled files are checked in, so a normal build does not.
cd "$(dirname "$0")/src/Finishbell/Render"; F="$(ls -d "/c/Program Files (x86)/Windows Kits/10/bin/"*/x64/fxc.exe | tail -1)"
"$F" -nologo -T vs_5_0 -E vs -O3 -Fo island.vs.cso island.hlsl >/dev/null; "$F" -nologo -T ps_5_0 -E ps -O3 -Fo island.ps.cso island.hlsl | grep -iE "error|warning"
