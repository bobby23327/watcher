#!/bin/bash
set -eu
cd -- "$(dirname -- "$0")"
if [ -x "$HOME/.voicebench-v07/venv/bin/python" ]; then PY="$HOME/.voicebench-v07/venv/bin/python"
elif [ -x "$HOME/miniforge3/bin/python" ]; then PY="$HOME/miniforge3/bin/python"
else PY="$(command -v python3 || true)"; fi
if [ -z "$PY" ] || ! "$PY" -c 'import sys; assert sys.version_info >= (3,10)' 2>/dev/null; then echo '需要 Python 3.10+'; read -r -p '回车退出' _ || true; exit 1; fi
export NO_PROXY="localhost,127.0.0.1,::1${NO_PROXY:+,$NO_PROXY}"
export no_proxy="$NO_PROXY"
exec "$PY" -m voicebench.server "$@"
