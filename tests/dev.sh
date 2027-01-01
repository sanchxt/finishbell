#!/bin/bash
# Quit the running dev copy, rebuild, start it again on throwaway config under .scratch/home.
cd "$(dirname "$0")/.."; export FINISHBELL_TEST=1 FINISHBELL_SHELL_ROOT="$(cygpath -w "$PWD/.scratch/shell-root")" FINISHBELL_WATCH_ROOT="$(cygpath -w "$PWD/.scratch/watch-root")" FINISHBELL_HOME="$(cygpath -w "$PWD/.scratch/home")"; mkdir -p .scratch/tools-root/Documents/{houdini20.5,"Unreal Projects"} .scratch/tools-root/ComfyUI/{custom_nodes,comfy} .scratch/shell-root .scratch/watch-root/Downloads .scratch/home .scratch/claude .scratch/codex .scratch/blender-root/5.3 .scratch/kilo-config .scratch/agent-root .scratch/watch-root/Films .scratch/fakes
# Connections made from the dev copy must never reach the real agent configs.
export FINISHBELL_TOOLS_ROOT="$(cygpath -w "$PWD/.scratch/tools-root")" FINISHBELL_GH="$(cygpath -w "$PWD/.scratch/fakes/gh.exe")" FINISHBELL_UPDATES=http://127.0.0.1:8796/ FINISHBELL_WEATHER=http://127.0.0.1:8797 FINISHBELL_UPDATE_KEY="$(cat .scratch/update-key.pub 2>/dev/null)" FINISHBELL_AGENT_ROOT="$(cygpath -w "$PWD/.scratch/agent-root")" KILO_CONFIG_DIR="$(cygpath -w "$PWD/.scratch/kilo-config")" CLAUDE_CONFIG_DIR="$(cygpath -w "$PWD/.scratch/claude")" CODEX_HOME="$(cygpath -w "$PWD/.scratch/codex")" FINISHBELL_BLENDER_ROOT="$(cygpath -w "$PWD/.scratch/blender-root")"
[ -f .scratch/home/settings.json ] || echo '{"welcomed":true}' > .scratch/home/settings.json
python -c "import sys; sys.path.insert(0,'tests'); import mw; mw.call('POST','/v1/quit')" 2>/dev/null; sleep .6
touch .scratch/tools-root/ComfyUI/main.py; ./build.sh | tee .scratch/build.txt; grep -q "error" .scratch/build.txt && exit 1; rm -f .scratch/home/log.txt
src/Finishbell/bin/Debug/net10.0-windows10.0.22621.0/win-x64/Finishbell.exe > .scratch/out.txt 2>&1 &
for i in $(seq 60); do grep -qs "started, port" .scratch/home/log.txt && break; sleep .2; done; cat .scratch/home/log.txt .scratch/out.txt | head -${1:-12}
