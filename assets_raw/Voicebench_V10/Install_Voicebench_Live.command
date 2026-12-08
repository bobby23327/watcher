#!/bin/bash
# Optional: installs only websocket-client into a dedicated Voicebench venv.
set -eu
if [ -x "$HOME/miniforge3/bin/python" ]; then PY="$HOME/miniforge3/bin/python"; else PY="$(command -v python3 || true)"; fi
[ -n "$PY" ] || { echo '需要 Python 3.10+'; exit 1; }
"$PY" -c 'import sys; assert sys.version_info >= (3,10)'
mkdir -p "$HOME/.voicebench-v07"
"$PY" -m venv "$HOME/.voicebench-v07/venv"
"$HOME/.voicebench-v07/venv/bin/python" -m pip install 'websocket-client>=1.8,<2'
echo '已安装可选 Live WebSocket 依赖；重新启动 Voicebench。未连接付费 API。'
