#!/bin/bash
# usage: hx.sh <hcN|port> file.cs
# runs the file as a method body on that clone (script-execute, body mode); one round trip takes several seconds
export PYTHONIOENCODING=utf-8
HERE="$(cd "$(dirname "$0")" && pwd)"
# the first Python found: python, python3, py, then one managed by uv
for PY in python python3 py; do
    command -v "$PY" >/dev/null 2>&1 && exec "$PY" "$HERE/hc.py" "$1" --body "$2"
done
command -v uv >/dev/null 2>&1 && exec uv run --no-project python "$HERE/hc.py" "$1" --body "$2"
echo "no Python found: install Python or uv" >&2
exit 1
