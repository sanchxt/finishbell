#!/bin/bash
# Release build into dist/app: trimmed, precompiled, everything the app needs in one folder.
cd "$(dirname "$0")"; export NUGET_PACKAGES="$(cygpath -w "$PWD/.nuget")" DOTNET_CLI_TELEMETRY_OPTOUT=1 ; D="/c/Program Files/dotnet/dotnet.exe"
# From scratch every time: .NET keeps an old list of the app's own files otherwise, and a build that newly needs one fails only once it runs.
rm -rf dist/app src/Finishbell/obj/Release; "$D" publish src/Finishbell -c Release -v q -nologo -o dist/app 2>&1 | grep -E "error|warn" | sed 's/\[D:.*//' | sort -u | head -20
"$D" build src/Cli -v q -nologo -c Release 2>&1 | grep -E "error|warn" | sort -u
[ -f dist/app/Finishbell.exe ] || { echo "publish failed"; exit 1; }
mkdir -p dist/app/{bin,blender,kilo,opencode,shell}; cp addons/opencode/finishbell.js dist/app/opencode/; cp addons/shell/* dist/app/shell/; cp src/Cli/bin/Release/net48/finishbell.exe dist/app/bin/; cp addons/blender/finishbell_progress.py dist/app/blender/; cp addons/kilo/finishbell.js dist/app/kilo/; cp -r addons/{comfyui,unreal,python,browser,recipes,remote} "dist/app/"; for v in 2.7 3.7 3.9 3.10 3.11 3.12 3.13; do mkdir -p "dist/app/houdini/python${v}libs"; cp addons/houdini/*.py "dist/app/houdini/python${v}libs/"; done; find "dist/app" -name __pycache__ -prune -exec rm -rf {} +
cp LICENSE dist/app/LICENSE.txt; cp addons/LICENSE dist/app/LICENSE-addons.txt; cp THIRD-PARTY-NOTICES.md dist/app/; cp .nuget/microsoft.netcore.app.runtime.win-x64/*/THIRD-PARTY-NOTICES.TXT dist/app/dotnet-notices.txt
rm -f dist/app/{Microsoft.DiaSymReader.Native.amd64,mscordbi}.dll dist/app/mscordaccore*.dll  # debugger support, unused
du -sm dist/app | cut -f1 | sed 's/$/ MB/'; ls dist/app | wc -l
# The installer: the same folder, zipped inside one program.
rm -f dist/app.zip; powershell -NoProfile -c "Add-Type -A System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory('dist/app','dist/app.zip','Optimal',\$false)" && "$D" build src/Setup -v q -nologo -c Release 2>&1 | grep -E "error|warn" | sort -u
cp src/Setup/bin/Release/net48/FinishbellSetup.exe dist/ && ls -la dist/FinishbellSetup.exe | awk '{print $5/1e6 " MB installer"}'
