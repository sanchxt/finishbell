#!/bin/bash
# One more throwaway copy of the last dev build with a home of its own, so that tests can run side by side. ALONG=0, 0.5 or 1 says where along the edge it sits, so that pictures do not show another copy. usage: eval "$(tests/copy.sh NAME [update page port])"; quit it with: python -c "import sys;sys.path.insert(0,'tests');import mw;mw.call('POST','/v1/quit')"
cd "$(dirname "$0")/.."; D=.scratch/copies/$1; rm -rf "$D"; mkdir -p $D/{home,claude,codex,find-root,agents,tools,shell,watch/Downloads,blender,kilo}; W="$(cygpath -w "$PWD/$D")"
python - "$D" "${ALONG:-0.5}" <<'P'
import json, sys
s = json.load(open(".scratch/home/settings.json", encoding="utf-8")); json.dump({"welcomed": True, "display": s.get("display", "primary"), "sounds": False, "hotkeys": False, "media": False, "watchApps": False, "watchDownloads": False, "watchInstalls": False, "hideInFullscreen": False, "along": float(sys.argv[2])}, open(sys.argv[1] + "/home/settings.json", "w"))
P
V="FINISHBELL_TEST=1 FINISHBELL_HOME='$W\\home' CLAUDE_CONFIG_DIR='$W\\claude' CODEX_HOME='$W\\codex' FINISHBELL_FIND_ROOT='$W\\find-root' FINISHBELL_AGENT_ROOT='$W\\agents' FINISHBELL_TOOLS_ROOT='$W\\tools' FINISHBELL_SHELL_ROOT='$W\\shell' FINISHBELL_WATCH_ROOT='$W\\watch' FINISHBELL_BLENDER_ROOT='$W\\blender' KILO_CONFIG_DIR='$W\\kilo' FINISHBELL_UPDATES=http://127.0.0.1:${2:-8790}/ FINISHBELL_UPDATE_KEY='$(cat .scratch/update-key.pub 2>/dev/null)' FINISHBELL_WEATHER=http://127.0.0.1:8797"
eval "export $V"; src/Finishbell/bin/Debug/net10.0-windows10.0.22621.0/win-x64/Finishbell.exe > /dev/null 2>&1 &
for i in $(seq 60); do grep -qs "started, port" $D/home/log.txt && break; sleep .2; done; echo "export $V COPY='$W'"
