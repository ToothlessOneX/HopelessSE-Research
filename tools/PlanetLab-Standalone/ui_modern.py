"""
Modern 2026 dark-studio UI widgets for PlanetLab, built on pure Tkinter.

Zero external dependencies (stdlib tkinter + ctypes only). Replaces Win98-era
ttk.Scale, ttk.Checkbutton, ttk.Notebook, and boxy ttk.Button controls with
crisp Canvas-drawn rounded sliders, pill toggle switches, segmented tab bars,
rounded CTA buttons, hover tooltips, KPI metric cards, and Windows 11 dark
titlebar + Per-Monitor DPI awareness.
"""
import sys
import tkinter as tk
from tkinter import ttk

# 2026 Obsidian / Cyan Studio Palette
BG = "#0b0f17"
SURFACE = "#111824"
CARD = "#162030"
FIELD = "#1b2638"
BORDER = "#24344a"
BORDER_HI = "#334b6b"
TEXT = "#eef3f9"
MUTED = "#899ab4"
ACCENT = "#38d9ec"
ACCENT_HOVER = "#6ae7f7"
ACCENT_DIM = "#1b4e5c"
ACCENT_INK = "#06161e"
CANVAS_BG = "#080c13"
SUCCESS = "#34d399"
WARN = "#f5b041"
DANGER = "#f87171"

FONT_UI = "Segoe UI" if sys.platform.startswith("win") else "Helvetica"
FONT_MONO = "Cascadia Mono" if sys.platform.startswith("win") else "Courier"


def enable_dpi_awareness():
    """Call BEFORE tk.Tk() on Windows so text and canvas are razor-sharp on HiDPI."""
    if not sys.platform.startswith("win"):
        return
    try:
        import ctypes
        try:
            ctypes.windll.shcore.SetProcessDpiAwareness(2)  # Per-Monitor v1/v2
        except Exception:
            ctypes.windll.user32.SetProcessDPIAware()
    except Exception:
        pass


def enable_dark_titlebar(root):
    """Apply Windows 11 immersive dark titlebar & obsidian caption tint."""
    if not sys.platform.startswith("win"):
        return
    try:
        import ctypes
        root.update_idletasks()
        hwnd = ctypes.windll.user32.GetParent(root.winfo_id())
        if not hwnd:
            hwnd = root.winfo_id()
        dwm = ctypes.windll.dwmapi
        val = ctypes.c_int(1)
        # DWMWA_USE_IMMERSIVE_DARK_MODE (20 on Win11/20H1+, 19 on older Win10)
        for attr in (20, 19):
            dwm.DwmSetWindowAttribute(hwnd, attr, ctypes.byref(val), ctypes.sizeof(val))
        # DWMWA_CAPTION_COLOR = 35 (COLORREF is 0x00BBGGRR -> #0b0f17 = 0x00170f0b)
        cap = ctypes.c_int(0x00170F0B)
        dwm.DwmSetWindowAttribute(hwnd, 35, ctypes.byref(cap), ctypes.sizeof(cap))
    except Exception:
        pass


def _rounded_rect(cv, x1, y1, x2, y2, r, **kw):
    """Draw a smooth rounded rectangle on a Tkinter Canvas."""
    r = max(1, min(r, (x2 - x1) / 2.0, (y2 - y1) / 2.0))
    pts = [
        x1 + r, y1,
        x2 - r, y1,
        x2, y1,
        x2, y1 + r,
        x2, y2 - r,
        x2, y2,
        x2 - r, y2,
        x1 + r, y2,
        x1, y2,
        x1, y2 - r,
        x1, y1 + r,
        x1, y1,
    ]
    return cv.create_polygon(pts, smooth=True, splinesteps=12, **kw)


class Tooltip:
    """Floating dark-card tooltip triggered on widget hover."""

    def __init__(self, widget, text, delay_ms=260):
        self._widget = widget
        self._text = text
        self._delay = delay_ms
        self._after = None
        self._tip = None
        widget.bind("<Enter>", self._enter, add="+")
        widget.bind("<Leave>", self._leave, add="+")
        widget.bind("<ButtonPress>", self._leave, add="+")

    def _enter(self, _e=None):
        self._cancel()
        if self._text:
            self._after = self._widget.after(self._delay, self._show)

    def _leave(self, _e=None):
        self._cancel()
        self._hide()

    def _cancel(self):
        if self._after is not None:
            try:
                self._widget.after_cancel(self._after)
            except Exception:
                pass
            self._after = None

    def _show(self):
        if self._tip is not None or not self._text:
            return
        try:
            x = self._widget.winfo_rootx() + 18
            y = self._widget.winfo_rooty() + self._widget.winfo_height() + 6
            tw = tk.Toplevel(self._widget)
            tw.wm_overrideredirect(True)
            tw.wm_geometry("+%d+%d" % (x, y))
            tw.configure(bg=BORDER_HI)
            inner = tk.Frame(tw, bg=CARD, padx=10, pady=7)
            inner.pack(padx=1, pady=1)
            tk.Label(inner, text=self._text, bg=CARD, fg=TEXT,
                     font=(FONT_UI, 9), wraplength=280, justify="left").pack()
            self._tip = tw
        except Exception:
            self._tip = None

    def _hide(self):
        if self._tip is not None:
            try:
                self._tip.destroy()
            except Exception:
                pass
            self._tip = None


class HelpBadge(tk.Label):
    """Subtle circular '?' badge that reveals full documentation on hover."""

    def __init__(self, parent, note, bg=SURFACE):
        tk.Label.__init__(self, parent, text="?", bg=FIELD, fg=MUTED,
                          font=(FONT_UI, 7, "bold"), width=2, cursor="question_arrow")
        self.bind("<Enter>", lambda _e: self.configure(fg=ACCENT, bg=BORDER))
        self.bind("<Leave>", lambda _e: self.configure(fg=MUTED, bg=FIELD))
        Tooltip(self, note, delay_ms=120)


class PillButton(tk.Canvas):
    """Modern rounded button with primary / secondary / ghost variants."""

    def __init__(self, parent, text, command=None, variant="secondary",
                 height=34, width=None, radius=8, bg=SURFACE):
        self._text = text
        self._cmd = command
        self._variant = variant
        self._radius = radius
        self._hover = False
        self._pressed = False
        self._disabled = False
        self._parent_bg = bg

        w = width if width is not None else max(72, len(text) * 8 + 26)
        tk.Canvas.__init__(self, parent, height=height, width=w, bg=bg,
                           highlightthickness=0, bd=0, cursor="hand2")
        self.bind("<Configure>", lambda _e: self._draw())
        self.bind("<Enter>", self._on_enter)
        self.bind("<Leave>", self._on_leave)
        self.bind("<Button-1>", self._on_press)
        self.bind("<ButtonRelease-1>", self._on_release)
        self._draw()

    def configure(self, cnf=None, **kw):
        if "state" in kw:
            st = kw.pop("state")
            self._disabled = (st == "disabled")
            self.configure(cursor="" if self._disabled else "hand2")
            self._draw()
        if "text" in kw:
            self._text = kw.pop("text")
            self._draw()
        if kw or cnf:
            return tk.Canvas.configure(self, cnf or {}, **kw)
        return None

    config = configure

    def _palette(self):
        if self._disabled:
            return FIELD, BORDER, MUTED
        if self._variant == "primary":
            fill = ACCENT_HOVER if self._hover else ACCENT
            return fill, fill, ACCENT_INK
        if self._variant == "ghost":
            fill = CARD if self._hover else self._parent_bg
            outline = BORDER_HI if self._hover else BORDER
            return fill, outline, TEXT
        # secondary
        fill = BORDER if self._hover else CARD
        outline = BORDER_HI if self._hover else BORDER
        return fill, outline, TEXT

    def _draw(self):
        self.delete("all")
        w = max(2, self.winfo_width())
        h = max(2, self.winfo_height())
        if w <= 2:
            w = int(self["width"])
        if h <= 2:
            h = int(self["height"])
        fill, outline, fg = self._palette()
        _rounded_rect(self, 1, 1, w - 1, h - 1, self._radius,
                      fill=fill, outline=outline, width=1)
        weight = "bold" if self._variant == "primary" else "normal"
        self.create_text(w / 2.0, h / 2.0, text=self._text, fill=fg,
                         font=(FONT_UI, 9, weight))

    def _on_enter(self, _e):
        if not self._disabled:
            self._hover = True
            self._draw()

    def _on_leave(self, _e):
        self._hover = False
        self._pressed = False
        self._draw()

    def _on_press(self, _e):
        if not self._disabled:
            self._pressed = True

    def _on_release(self, e):
        was = self._pressed
        self._pressed = False
        if was and not self._disabled and self._cmd:
            if 0 <= e.x <= self.winfo_width() and 0 <= e.y <= self.winfo_height():
                self._cmd()


class ToggleSwitch(tk.Frame):
    """Sleek pill toggle switch backed by a tk.BooleanVar."""

    def __init__(self, parent, text, variable, note="", command=None, bg=SURFACE):
        tk.Frame.__init__(self, parent, bg=bg)
        self.var = variable
        self._cmd = command
        self._disabled = False
        self._bg = bg

        row = tk.Frame(self, bg=bg)
        row.pack(fill="x")

        self._cv = tk.Canvas(row, width=38, height=20, bg=bg,
                             highlightthickness=0, bd=0, cursor="hand2")
        self._cv.pack(side="left")

        self._lbl = tk.Label(row, text=text, bg=bg, fg=TEXT,
                             font=(FONT_UI, 9), cursor="hand2")
        self._lbl.pack(side="left", padx=(8, 4))

        if note:
            HelpBadge(row, note, bg=bg).pack(side="right")

        for w in (self._cv, self._lbl):
            w.bind("<Button-1>", self._toggle)
        self.var.trace_add("write", lambda *_: self._draw())
        self._draw()

    def configure(self, cnf=None, **kw):
        if "state" in kw:
            st = kw.pop("state")
            self._disabled = (st == "disabled")
            cur = "" if self._disabled else "hand2"
            self._cv.configure(cursor=cur)
            self._lbl.configure(cursor=cur, fg=MUTED if self._disabled else TEXT)
            self._draw()
        if kw or cnf:
            return tk.Frame.configure(self, cnf or {}, **kw)
        return None

    config = configure

    def _toggle(self, _e=None):
        if self._disabled:
            return
        self.var.set(not bool(self.var.get()))
        if self._cmd:
            self._cmd()

    def _draw(self):
        self._cv.delete("all")
        on = bool(self.var.get())
        if self._disabled:
            track = FIELD
            knob = MUTED
        else:
            track = ACCENT if on else FIELD
            knob = ACCENT_INK if on else TEXT
        outline = track if on else BORDER_HI
        _rounded_rect(self._cv, 1, 1, 37, 19, 9, fill=track, outline=outline, width=1)
        cx = 27 if on else 11
        self._cv.create_oval(cx - 6, 4, cx + 6, 16, fill=knob, outline="")


class ModernSlider(tk.Frame):
    """Canvas-drawn studio slider with glowing cyan fill, value pill, double-click
    reset, and compact '?' hover tooltip."""

    def __init__(self, parent, text, lo, hi, initial, fmt="%.2f", note="",
                 on_change=None, bg=SURFACE):
        tk.Frame.__init__(self, parent, bg=bg)
        self.var = tk.DoubleVar(value=initial)
        self._lo = float(lo)
        self._hi = float(hi)
        self._default = float(initial)
        self._fmt = fmt
        self._on_change = on_change
        self._hover = False
        self._dragging = False
        self._bg = bg

        head = tk.Frame(self, bg=bg)
        head.pack(fill="x", pady=(0, 3))
        tk.Label(head, text=text, bg=bg, fg=TEXT, font=(FONT_UI, 9)).pack(side="left")

        if note:
            HelpBadge(head, note, bg=bg).pack(side="right", padx=(6, 0))

        self._val_lbl = tk.Label(head, text=fmt % initial, bg=FIELD, fg=ACCENT,
                                 font=(FONT_MONO, 8, "bold"), padx=6, pady=1)
        self._val_lbl.pack(side="right")

        self._cv = tk.Canvas(self, height=20, bg=bg, highlightthickness=0,
                             bd=0, cursor="hand2")
        self._cv.pack(fill="x")
        self._cv.bind("<Configure>", lambda _e: self._draw())
        self._cv.bind("<Button-1>", self._press)
        self._cv.bind("<B1-Motion>", self._drag)
        self._cv.bind("<ButtonRelease-1>", self._release)
        self._cv.bind("<Double-Button-1>", self._reset)
        self._cv.bind("<Enter>", lambda _e: self._set_hover(True))
        self._cv.bind("<Leave>", lambda _e: self._set_hover(False))

        self.var.trace_add("write", self._changed)
        self._draw()

    def _set_hover(self, state):
        self._hover = state
        self._draw()

    def _frac(self):
        span = max(self._hi - self._lo, 1e-9)
        return max(0.0, min(1.0, (float(self.var.get()) - self._lo) / span))

    def _set_from_x(self, x):
        w = max(24, self._cv.winfo_width())
        pad = 9.0
        f = max(0.0, min(1.0, (x - pad) / max(1.0, w - 2.0 * pad)))
        self.var.set(self._lo + f * (self._hi - self._lo))

    def _press(self, e):
        self._dragging = True
        self._set_from_x(e.x)

    def _drag(self, e):
        if self._dragging:
            self._set_from_x(e.x)

    def _release(self, _e):
        self._dragging = False
        self._draw()

    def _reset(self, _e):
        self.var.set(self._default)

    def _draw(self):
        cv = self._cv
        cv.delete("all")
        w = max(40, cv.winfo_width())
        cy = 10
        pad = 9
        tx1, tx2 = pad, w - pad
        f = self._frac()
        kx = tx1 + f * (tx2 - tx1)

        # Base trough
        _rounded_rect(cv, tx1, cy - 3, tx2, cy + 3, 3, fill=FIELD, outline=BORDER, width=1)
        # Filled active track
        if kx > tx1 + 2:
            _rounded_rect(cv, tx1, cy - 3, kx, cy + 3, 3, fill=ACCENT, outline="")
        # Hover/drag halo
        if self._hover or self._dragging:
            cv.create_oval(kx - 9, cy - 9, kx + 9, cy + 9,
                           fill="", outline=ACCENT_DIM, width=2)
        # Thumb
        r = 6 if (self._hover or self._dragging) else 5
        cv.create_oval(kx - r, cy - r, kx + r, cy + r,
                       fill=ACCENT_HOVER if self._dragging else TEXT,
                       outline=ACCENT, width=2)

    def _changed(self, *_a):
        try:
            self._val_lbl.configure(text=self._fmt % self.var.get())
            self._draw()
        except Exception:
            pass
        if self._on_change:
            self._on_change()

    def get(self):
        return float(self.var.get())

    def set(self, v):
        self.var.set(v)


class SegmentedTabs(tk.Frame):
    """Sleek pill-bar tab switcher replacing ttk.Notebook."""

    def __init__(self, parent, bg=SURFACE):
        tk.Frame.__init__(self, parent, bg=bg)
        self._bar = tk.Frame(self, bg=BG, padx=3, pady=3)
        self._bar.pack(fill="x", pady=(0, 8))
        self._stack = tk.Frame(self, bg=bg)
        self._stack.pack(fill="both", expand=True)
        self._tabs = []
        self._active = None

    def add(self, widget, text):
        idx = len(self._tabs)
        btn = tk.Label(self._bar, text=text, bg=BG, fg=MUTED,
                       font=(FONT_UI, 9, "bold"), padx=6, pady=5, cursor="hand2")
        btn.pack(side="left", fill="x", expand=True, padx=1)
        btn.bind("<Button-1>", lambda _e, i=idx: self.select(i))
        btn.bind("<Enter>", lambda _e, b=btn, i=idx: b.configure(fg=TEXT) if self._active != i else None)
        btn.bind("<Leave>", lambda _e, b=btn, i=idx: b.configure(fg=MUTED) if self._active != i else None)
        self._tabs.append((btn, widget))
        if self._active is None:
            self.select(0)

    def select(self, index):
        if self._active == index:
            return
        for i, (btn, widget) in enumerate(self._tabs):
            if i == index:
                btn.configure(bg=CARD, fg=ACCENT)
                widget.pack(in_=self._stack, fill="both", expand=True)
            else:
                btn.configure(bg=BG, fg=MUTED)
                widget.pack_forget()
        self._active = index


class ModernProgress(tk.Canvas):
    """Slim rounded cyan progress bar."""

    def __init__(self, parent, height=6, bg=SURFACE):
        tk.Canvas.__init__(self, parent, height=height, bg=bg,
                           highlightthickness=0, bd=0)
        self._val = 0.0
        self.bind("<Configure>", lambda _e: self._draw())
        self._draw()

    def configure(self, cnf=None, **kw):
        if "value" in kw:
            self._val = max(0.0, min(100.0, float(kw.pop("value"))))
            self._draw()
        if kw or cnf:
            return tk.Canvas.configure(self, cnf or {}, **kw)
        return None

    config = configure

    def _draw(self):
        self.delete("all")
        w = max(4, self.winfo_width())
        h = max(4, self.winfo_height())
        r = h / 2.0
        _rounded_rect(self, 0, 0, w, h, r, fill=FIELD, outline="")
        fill_w = w * (self._val / 100.0)
        if fill_w > 2:
            _rounded_rect(self, 0, 0, fill_w, h, r, fill=ACCENT, outline="")


class MetricCard(tk.Frame):
    """Compact telemetry card for live slope / wall-guard / climate badges."""

    def __init__(self, parent, title, value="—", accent=TEXT):
        tk.Frame.__init__(self, parent, bg=CARD, highlightbackground=BORDER,
                          highlightthickness=1, padx=10, pady=6)
        tk.Label(self, text=title.upper(), bg=CARD, fg=MUTED,
                 font=(FONT_UI, 7, "bold")).pack(anchor="w")
        self._val = tk.Label(self, text=value, bg=CARD, fg=accent,
                             font=(FONT_MONO, 10, "bold"))
        self._val.pack(anchor="w", pady=(1, 0))

    def set(self, value, color=TEXT):
        self._val.configure(text=value, fg=color)


def apply_modern_ttk(root):
    """Style remaining ttk widgets (Combobox, Entry, Scrollbar) to match 2026 palette."""
    st = ttk.Style(root)
    try:
        st.theme_use("clam")
    except Exception:
        pass
    st.configure(".", background=SURFACE, foreground=TEXT, fieldbackground=FIELD,
                 bordercolor=BORDER, lightcolor=SURFACE, darkcolor=SURFACE,
                 focuscolor=ACCENT, font=(FONT_UI, 9))
    st.configure("TFrame", background=SURFACE)
    st.configure("TLabel", background=SURFACE, foreground=TEXT)
    st.configure("Note.TLabel", background=SURFACE, foreground=MUTED, font=(FONT_UI, 8))
    st.configure("TEntry", fieldbackground=FIELD, foreground=TEXT,
                 insertcolor=ACCENT, bordercolor=BORDER, padding=(6, 5))
    st.map("TEntry", bordercolor=[("focus", ACCENT)],
           fieldbackground=[("disabled", BG)], foreground=[("disabled", MUTED)])
    st.configure("TCombobox", fieldbackground=FIELD, background=CARD,
                 foreground=TEXT, arrowcolor=ACCENT, bordercolor=BORDER,
                 selectbackground=FIELD, selectforeground=TEXT, padding=(6, 4))
    st.map("TCombobox",
           fieldbackground=[("readonly", FIELD), ("disabled", BG)],
           foreground=[("readonly", TEXT), ("disabled", MUTED)],
           bordercolor=[("focus", ACCENT)])
    root.option_add("*TCombobox*Listbox.background", CARD)
    root.option_add("*TCombobox*Listbox.foreground", TEXT)
    root.option_add("*TCombobox*Listbox.selectBackground", ACCENT)
    root.option_add("*TCombobox*Listbox.selectForeground", ACCENT_INK)
    root.option_add("*TCombobox*Listbox.font", (FONT_UI, 9))
    for bar in ("Vertical.TScrollbar", "Horizontal.TScrollbar"):
        st.configure(bar, background=FIELD, troughcolor=SURFACE, arrowcolor=SURFACE,
                     bordercolor=SURFACE, lightcolor=FIELD, darkcolor=FIELD,
                     borderwidth=0, relief="flat", troughrelief="flat", width=8)
        st.map(bar, background=[("active", BORDER_HI)],
               lightcolor=[("active", BORDER_HI)], darkcolor=[("active", BORDER_HI)])
