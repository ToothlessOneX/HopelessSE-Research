"""
THE LOG.

WHY THIS EXISTS

"It did something odd yesterday" is not a bug report, and it is what almost
every real problem with this program looks like. A crash at least leaves a
traceback in a console nobody was watching. The worse cases leave nothing at
all: a world that came out wrong, a folder that did not get written, a preview
that disagreed with the files. None of those raise anything, and an hour later
there is nothing left to look at.

So every run leaves a record of what it actually did, complete enough that
somebody else can put the same settings back and get the same world.

WHERE IT GOES, AND WHY NOT HERE

    %APPDATA%\\PlanetLab\\logs\\planetlab.log        on Windows
    ~/.config/PlanetLab/logs/planetlab.log          elsewhere

NOT the mod folder. PlanetLab ships inside Procedural Systems, and a mod folder
is published wholesale -- everything in it goes to every subscriber on every
update. A log written next to the script would be a file with this machine's
folder paths in it, sent to nine hundred people. It is the same reason
sys.dont_write_bytecode is set at the top of planetlab.py.

WHAT MAKES A LOG A LIE, AND WHAT IS DONE ABOUT EACH

  Recording the intent instead of the result. "Writing six faces" says nothing
  about whether six faces were written. Everything here is logged AFTER the
  operation returns, with its real outcome and its real byte count.

  Silently dropping lines. A log missing the interesting minute is worse than
  no log, because you conclude nothing happened. Every line is flushed, a
  failed write sets degraded and is counted, and the fact survives to the next
  run in a marker file so a truncated log is never mistaken for a complete one.

  Rotating away the evidence. Five files are kept and the rotation writes a
  note at BOTH ends of the seam, so a gap in the timeline is always explained.

  Timestamps that reorder. Wall clock is what a person can match against "it
  broke at about ten past", but a clock can step. Every line carries the wall
  clock and a monotonic offset, and the offsets cannot go backwards.

  Changing the program. A logger that can raise is a new failure mode attached
  to every call site. Nothing here raises. The worst it does is set degraded.

WHAT IS NOT IN IT

No file contents, and nothing read off the machine that was not needed to
explain a bug. It is written to be handed to somebody else without editing it
first.

This is the same format the C# PlanetLab writes, deliberately, so one pair of
eyes reads both.
"""
import os
import sys
import threading
import time
import traceback

ROTATE_AT = 1024 * 1024          # 1 MB
KEEP = 5

# RLock, NOT Lock, AND IT IS NOT A STYLE CHOICE. start() holds the gate while
# it writes the session header, and every header line goes through _line, which
# takes the gate again. A plain Lock deadlocks the program on the first line of
# the first run -- the window never appears at all. It is worth noting that the
# C# side of this is written the same shape and does not have the bug, because
# .NET's `lock` is reentrant and python's Lock is not; the same code is correct
# in one language and fatal in the other.
_gate = threading.RLock()
_path = None
_marker = None
_open = False
_degraded = False
_why = ""
_lost = 0
_t0 = None                       # perf_counter at Start


def folder():
    """Where the logs live, whether or not one is open. Never raises."""
    try:
        if os.name == "nt" and os.environ.get("APPDATA"):
            base = os.environ["APPDATA"]
        else:
            base = os.environ.get("XDG_CONFIG_HOME") or \
                   os.path.join(os.path.expanduser("~"), ".config")
        return os.path.join(base, "PlanetLab", "logs")
    except Exception:
        return None


def path():
    """The open log's path, or None. The window turns None into a visible line."""
    with _gate:
        return _path if _open else None


def why():
    with _gate:
        return _why


def lost():
    with _gate:
        return _lost


def degraded():
    with _gate:
        return _degraded


def start(program):
    """
    Open the log and write the session header.

    Safe to call twice. Never raises: if the folder cannot be made the program
    runs exactly as before, path() returns None, and the window says so rather
    than pointing at a file that is not there.
    """
    global _path, _marker, _open, _t0
    with _gate:
        if _open or _degraded:
            return
        _t0 = time.perf_counter()
        try:
            d = folder()
            if not d:
                _fail("no configuration folder")
                return
            os.makedirs(d, exist_ok=True)
            _path = os.path.join(d, "planetlab.log")
            # A RUN THAT LOST LINES HAS TO SAY SO IN THE NEXT RUN TOO. The
            # reason a lost line matters is that the file looks complete
            # without it, and the process that knew is gone by the time
            # anybody reads it. So the fact is left on disk.
            _marker = os.path.join(d, "lines-were-lost")
            carried = os.path.exists(_marker)
            if carried:
                try:
                    os.remove(_marker)
                except Exception:
                    pass
            _rotate_if_big()
            _open = True
        except Exception as e:
            _fail("%s: %s" % (type(e).__name__, e))
            return

        _raw("")
        _raw("=== PlanetLab session %s %s ===" % (
            time.strftime("%Y-%m-%d %H:%M:%S"), _utc_offset()))
        _line("info", "program    " + program + "  " + _stamp())
        _line("info", "runtime    " + _describe())
        _line("info", "log        %s  (rotates at %d KB, %d kept)"
                      % (_path, ROTATE_AT // 1024, KEEP))
        if carried:
            _line("warn", "A PREVIOUS RUN COULD NOT WRITE EVERY LINE TO THIS "
                          "FILE. Anything above this line may be incomplete.")


def _utc_offset():
    off = -(time.altzone if time.daylight and time.localtime().tm_isdst else time.timezone)
    sign = "+" if off >= 0 else "-"
    off = abs(off)
    return "%s%02d:%02d" % (sign, off // 3600, (off % 3600) // 60)


def _stamp():
    """
    Which build this is, taken from the FILE rather than from a constant.

    A version string somebody has to remember to bump is a version string that
    is wrong, and a log naming the wrong build sends whoever reads it looking
    in the wrong code. The file's own size and timestamp cannot disagree with
    the file.
    """
    try:
        import planetlab
        f = os.path.abspath(planetlab.__file__)
    except Exception:
        try:
            f = os.path.abspath(sys.argv[0])
        except Exception:
            return "(unknown build)"
    try:
        st = os.stat(f)
        return "%s modified %s, %d bytes" % (
            os.path.basename(f),
            time.strftime("%Y-%m-%d %H:%M", time.localtime(st.st_mtime)),
            st.st_size)
    except Exception:
        return "(unknown build)"


def _describe():
    """Enough about the machine to explain a machine-specific bug, and no more."""
    bits = []
    try:
        bits.append("python " + sys.version.split()[0])
    except Exception:
        pass
    try:
        import platform
        bits.append(platform.system() + " " + platform.release())
        bits.append(platform.machine())
    except Exception:
        pass
    try:
        import numpy
        bits.append("numpy " + numpy.__version__)
    except Exception:
        bits.append("numpy MISSING")
    try:
        import tkinter
        bits.append("tk " + str(tkinter.TkVersion))
    except Exception:
        bits.append("tk absent")
    try:
        bits.append("%d cores" % (os.cpu_count() or 0))
    except Exception:
        pass
    return "  ".join(bits)


# ----------------------------------------------------------------------------
#  Writing
# ----------------------------------------------------------------------------

def info(s):
    _line("info", s)


def warn(s):
    _line("warn", s)


def did(s):
    """Something completed. Say what it produced, not what it attempted."""
    _line("did", s)


def fault(s):
    """Something did not work, but the program carries on."""
    _line("fail", s)


def setting(what, value):
    """A setting changed. The value is what it changed TO, read back."""
    _line("set", "%s = %s" % (what, _num(value)))


def crash(where, exc=None):
    """
    An exception, with its traceback and its whole chain.

    `where` is the caller's own description of what it was doing, which is the
    part a traceback never has. If `exc` is None the current exception is used,
    so this can be called bare from an except block.
    """
    try:
        if exc is None:
            text = traceback.format_exc()
            head = text.strip().splitlines()[-1] if text.strip() else "(no exception)"
        else:
            text = "".join(traceback.format_exception(
                type(exc), exc, exc.__traceback__))
            head = "%s: %s" % (type(exc).__name__, exc)
        body = "\n".join("          " + l.rstrip()
                         for l in text.rstrip().splitlines() if l.strip())
        _line("crash", "%s: %s\n%s" % (where, head, body))
    except Exception:
        _line("crash", where + ": (the traceback could not be formatted)")


# The fields that decide what a world looks like. Kept as a list rather than
# read off a dict at random so the block is in a stable order between runs and
# between the two programs, which is what makes two logs diffable.
SETTING_ORDER = (
    "archetype", "name", "seed", "res",
    "hill_min", "hill_max", "span", "curve",
    "floor", "keep", "rough", "rough_freq", "rough_follows_altitude",
    "terraces", "terrace_soft", "sea",
    "materials", "lakes", "snippet", "ore", "out",
)


def settings(why_line, d):
    """
    Every setting, one per line.

    THE WHOLE SET, NOT A SUMMARY. The point of logging settings is that
    somebody can put them back and see the same thing. A summary leaves out the
    field that turns out to matter, which by definition is the one nobody
    thought was interesting. Anything in `d` that is not in SETTING_ORDER is
    still written, at the end, so a new control cannot go unrecorded just
    because this list was not updated.
    """
    if not d:
        _line("info", why_line + ": (no settings)")
        return
    _line("info", why_line)
    seen = set()
    for k in SETTING_ORDER:
        if k in d:
            seen.add(k)
            _line("  ", "%-22s %s" % (k, _num(d[k])))
    for k in sorted(d):
        if k not in seen:
            _line("  ", "%-22s %s   (not in SETTING_ORDER)" % (k, _num(d[k])))


def _num(v):
    """Invariant formatting, so a log reads the same wherever it was written."""
    if isinstance(v, float):
        return ("%.6f" % v).rstrip("0").rstrip(".") or "0"
    if v is None:
        return "(none)"
    if isinstance(v, str) and v == "":
        return "(empty)"
    return str(v)


def _line(kind, text):
    with _gate:
        if not _open:
            return
        secs = time.perf_counter() - _t0
        # ONE READING OF THE CLOCK, formatted twice. Calling strftime and then
        # time.time() separately can straddle a second boundary and stamp a
        # line 0.999 seconds away from when it happened.
        # A bound on two clock reads, not a measurement. [estimate]
        now = time.time()
        stamp = time.strftime("%H:%M:%S", time.localtime(now)) + \
            ("%.3f" % (now - int(now)))[1:]
        _raw("%s  %9.3f  %-5s %s" % (stamp, secs, kind, text))


def _raw(line):
    """
    One line to the file, opened and closed each time.

    NOT A HELD HANDLE, on purpose. A handle held for the life of the program is
    a file that is empty when the program is killed, missing its last buffer
    when it crashes, and locked against the user opening it in Notepad while it
    runs -- and the lines that matter most are the ones just before a crash.
    """
    global _lost
    try:
        _rotate_if_big()
        data = (line + "\n").encode("utf-8")
        with open(_path, "ab") as fh:
            fh.write(data)
    except Exception as e:
        _lost += 1
        _mark_loss()
        if not _degraded:
            _fail("%s: %s" % (type(e).__name__, e))


def _mark_loss():
    try:
        if _marker:
            with open(_marker, "wb") as fh:
                fh.write(b"")
    except Exception:
        pass


def _fail(reason):
    global _degraded, _why, _open
    _degraded = True
    _why = reason
    _open = False


def _rotate_if_big():
    """
    Roll the files over, and leave a note at both ends of the seam.

    A rotation that happens silently looks exactly like a program that stopped
    logging, so both files say what happened.
    """
    global _lost, _why
    try:
        if not _path or not os.path.exists(_path):
            return
        if os.path.getsize(_path) < ROTATE_AT:
            return

        note = time.strftime("%H:%M:%S")
        stem = os.path.join(os.path.dirname(_path), "planetlab")
        try:
            data = ("%s  ---  this file reached %d KB and was rolled to "
                    "planetlab.1.log; the session continues in planetlab.log\n"
                    % (note, ROTATE_AT // 1024)).encode("utf-8")
            with open(_path, "ab") as fh:
                fh.write(data)
        except Exception:
            pass

        oldest = "%s.%d.log" % (stem, KEEP)
        if os.path.exists(oldest):
            os.remove(oldest)
        for i in range(KEEP - 1, 0, -1):
            src = "%s.%d.log" % (stem, i)
            dst = "%s.%d.log" % (stem, i + 1)
            if os.path.exists(src):
                if os.path.exists(dst):
                    os.remove(dst)
                os.replace(src, dst)
        os.replace(_path, stem + ".1.log")
        data = ("%s  ---  continued from planetlab.1.log\n" % note).encode("utf-8")
        with open(_path, "ab") as fh:
            fh.write(data)
    except Exception as e:
        # Rotation failing must not stop logging. A large file is a far smaller
        # problem than a lost one.
        _lost += 1
        _mark_loss()
        if not _degraded:
            _why = "rotation: %s" % e


def install_excepthook():
    """
    Nothing gets to die quietly.

    Python prints an unhandled exception to stderr, and a program launched by
    double-clicking a .cmd has no stderr anybody reads. Both hooks are
    installed: the interpreter's, and threading's, which is separate and which
    is where this program's generation and render workers live.
    """
    prev = sys.excepthook

    def hook(kind, value, tb):
        crash("unhandled on the main thread", value)
        try:
            prev(kind, value, tb)
        except Exception:
            pass
    sys.excepthook = hook

    # threading.excepthook arrived in 3.8. Before that a worker's exception is
    # printed by the threading module itself and cannot be intercepted here,
    # so say so rather than appearing to cover it.
    if hasattr(threading, "excepthook"):
        prev_t = threading.excepthook

        def thook(args):
            crash("unhandled on thread " +
                  (args.thread.name if args.thread else "?"), args.exc_value)
            try:
                prev_t(args)
            except Exception:
                pass
        threading.excepthook = thook
    else:
        info("python is older than 3.8: an exception on a worker thread will "
             "not reach this log")
