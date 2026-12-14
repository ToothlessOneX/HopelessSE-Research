#!/bin/sh
# ---------------------------------------------------------------------------
#  PlanetSculpt, launched on macOS or Linux.
#
#  Runs from this folder whatever directory you called it from, and checks the
#  two imports first so a missing package produces a sentence rather than a
#  traceback.
# ---------------------------------------------------------------------------
cd "$(dirname "$0")" || exit 1

PY=python3
command -v "$PY" >/dev/null 2>&1 || PY=python
command -v "$PY" >/dev/null 2>&1 || {
    echo "Python 3 was not found. See INSTALL.txt."
    exit 1
}

"$PY" - <<'EOF' || exit 1
import sys
missing = []
try:
    import tkinter                                              # noqa
except ImportError:
    missing.append("tkinter    (Debian/Ubuntu: sudo apt install python3-tk"
                   "  |  Fedora: sudo dnf install python3-tkinter"
                   "  |  Arch: sudo pacman -S tk"
                   "  |  macOS/brew: brew install python-tk)")
try:
    import numpy                                                # noqa
except ImportError:
    missing.append("numpy      (%s -m pip install numpy)" % sys.executable)
if missing:
    sys.stderr.write("PlanetSculpt needs:\n\n")
    for m in missing:
        sys.stderr.write("    " + m + "\n")
    sys.stderr.write("\nINSTALL.txt has the whole thing written out.\n")
    sys.exit(1)
EOF

exec "$PY" planetsculpt.py "$@"
