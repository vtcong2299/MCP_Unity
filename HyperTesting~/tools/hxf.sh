#!/bin/bash
# usage: hxf.sh <hcN|port> file.cs
# full-code mode: the file defines class HT with static void Main(); use it for loops that sample state inside the game
export PYTHONIOENCODING=utf-8
HERE="$(cd "$(dirname "$0")" && pwd)"
# the first Python found: python, python3, py, then one managed by uv
for PY in python python3 py; do
    command -v "$PY" >/dev/null 2>&1 && exec "$PY" "$HERE/hc.py" "$1" --class "$2"
done
command -v uv >/dev/null 2>&1 && exec uv run --no-project python "$HERE/hc.py" "$1" --class "$2"
echo "no Python found: install Python or uv" >&2
exit 1
