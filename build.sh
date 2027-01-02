#!/bin/bash
# Dev build. Usage: ./build.sh [Debug|Release]
cd "$(dirname "$0")"; export NUGET_PACKAGES="$(cygpath -w "$PWD/.nuget")" DOTNET_CLI_TELEMETRY_OPTOUT=1
P=src/Finishbell; [ $P/obj/project.assets.json -nt $P/Finishbell.csproj ] && READY=--no-restore  # packages are fetched on a fresh clone, or after the project file changed
"/c/Program Files/dotnet/dotnet.exe" build $P $READY -v q -nologo -c "${1:-Debug}" 2>&1 | grep -E "error|warn" | sed 's/\[D:.*//' | sort -u | head -${LINES_MAX:-50}
"/c/Program Files/dotnet/dotnet.exe" build src/Cli -v q -nologo -c Release 2>&1 | grep -E "error|warn" | sed 's/\[D:.*//' | sort -u | head -20
OUT="src/Finishbell/bin/${1:-Debug}/net10.0-windows10.0.22621.0/win-x64"; mkdir -p "$OUT/bin" "$OUT/blender" "$OUT/kilo" "$OUT/opencode" "$OUT/shell"; cp addons/opencode/finishbell.js "$OUT/opencode/"; cp addons/shell/* "$OUT/shell/"; cp addons/kilo/finishbell.js "$OUT/kilo/"; cp src/Cli/bin/Release/net48/finishbell.exe "$OUT/bin/" 2>/dev/null; cp addons/blender/finishbell_progress.py "$OUT/blender/"; cp -r addons/{comfyui,unreal,python,browser,recipes,remote} "$OUT/"; for v in 2.7 3.7 3.9 3.10 3.11 3.12 3.13; do mkdir -p "$OUT/houdini/python${v}libs"; cp addons/houdini/*.py "$OUT/houdini/python${v}libs/"; done; find "$OUT" -name __pycache__ -prune -exec rm -rf {} +
