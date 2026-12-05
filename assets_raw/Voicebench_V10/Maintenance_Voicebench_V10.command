#!/bin/bash
# Offline maintenance only. No paid calls; never replace an existing data directory.
set -eu
cd -- "$(dirname -- "$0")"
if [ -x "$HOME/.voicebench-v07/venv/bin/python" ]; then PY="$HOME/.voicebench-v07/venv/bin/python"
elif [ -x "$HOME/miniforge3/bin/python" ]; then PY="$HOME/miniforge3/bin/python"
else PY="$(command -v python3 || true)"; fi
if [ -z "$PY" ] || ! "$PY" -c 'import sys; assert sys.version_info >= (3,10)' 2>/dev/null; then echo '需要 Python 3.10+'; exit 1; fi
DATA="${VOICEBENCH_DATA:-$HOME/.voicebench-v07}"
echo 'Voicebench V0.10 · 离线运维'
echo '请先关闭 Voicebench 服务。备份/恢复不会调用 TTS 或发送云端请求。'
printf '\n1. 检查数据完整性\n2. 创建完整磁盘备份\n3. 校验备份\n4. 恢复到新目录\n0. 退出\n'
read -r -p '请选择：' choice
rc=0
case "$choice" in
  1) "$PY" -m voicebench.maintenance doctor --data "$DATA" || rc=$? ;;
  2) echo "源数据：$DATA"; read -r -p '新备份目录（完整路径，不可已存在）：' dest; [ -n "$dest" ] || exit 1; "$PY" -m voicebench.maintenance backup --data "$DATA" "$dest" || rc=$? ;;
  3) read -r -p '备份目录（完整路径）：' src; [ -n "$src" ] || exit 1; "$PY" -m voicebench.maintenance verify "$src" || rc=$? ;;
  4) read -r -p '备份目录（完整路径）：' src; read -r -p '恢复目标（新目录，完整路径）：' dest; [ -n "$src" ] && [ -n "$dest" ] || exit 1; "$PY" -m voicebench.maintenance restore "$src" "$dest" || rc=$?; if [ "$rc" -eq 0 ]; then printf '恢复完成，原目录未修改。通过以下命令使用恢复目录：\n./Start_Voicebench_V10.command --data %q\n' "$dest"; fi ;;
  0) exit 0 ;;
  *) echo '无效选项'; rc=1 ;;
esac
read -r -p '回车关闭窗口' _ || true
exit "$rc"
