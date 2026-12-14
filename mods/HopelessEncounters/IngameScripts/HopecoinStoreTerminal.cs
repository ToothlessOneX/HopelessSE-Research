// =====================================================================
//  HOPECOIN STORE TERMINAL
//  A programmable block script for HopelessEncounters.
//
//  An LCD you can actually buy things from.
//
//  HOW IT WORKS, AND WHY IT LOOKS LIKE THIS
//    An LCD in Space Engineers has no input. None. It is a screen, and
//    nothing you do to it reaches a script. So the input is buttons: a
//    button panel runs this programmable block with an argument, and the
//    script moves a cursor and redraws.
//
//    A programmable block also cannot move money. It runs in the Ingame
//    sandbox and has never heard of the mod. So it writes a request into
//    the CustomData of a block named [HOPE-TX], the mod picks it up
//    within a second, does the deal against the BLOCK OWNER'S wallet,
//    and writes the answer back into the same place.
//
//    Two mailboxes, one each way:
//      [HOPE]     the mod writes the catalogue and your balance here
//      [HOPE-TX]  this script writes requests, the mod replies here
//
//  SETUP
//    1. Name a block [HOPE]     - the mod fills it with the catalogue.
//    2. Name another [HOPE-TX]  - this script posts orders through it.
//       Whoever OWNS that block is who pays. Set its ownership carefully.
//    3. Name an LCD [HOPE:STORE] and point it at the shop.
//    4. Wire a button panel to this block with these arguments:
//
//         up      down      previous / next item
//         more    less      change how many
//         buy     sell      do it
//         page               cycle: they sell / they buy / player shops
//
//    5. Fly within trade range of a station. The shop fills itself in.
//
//  A NOTE ON TRUST
//    The mod charges the owner of the [HOPE-TX] block, never whoever
//    pressed the button. On a shared grid that is worth knowing before
//    somebody empties your wallet buying ice.
// =====================================================================

const string DATA_TAG = "[HOPE]";
const string TX_TAG = "[HOPE-TX]";
const string SCREEN_TAG = "[HOPE:STORE]";

// Quantities the "more" and "less" buttons step through.
static readonly int[] STEPS = { 1, 5, 10, 25, 50, 100, 250, 500, 1000, 5000, 10000 };

int _cursor;
int _step = 2;              // index into STEPS
int _page;                  // 0 station sells, 1 station buys, 2 shops
static readonly string[] PAGE_NAME = { "THEY SELL", "THEY BUY", "PLAYER SHOPS" };
int _nonce;
int _pending;
string _status = "Starting up.";
string _lastAck = "";

readonly List<Row> _rows = new List<Row>();
readonly Dictionary<string, string> _fields = new Dictionary<string, string>();
readonly List<IMyTerminalBlock> _scratch = new List<IMyTerminalBlock>();
readonly List<IMyTextPanel> _panels = new List<IMyTextPanel>();

struct Row
{
    public string Item;
    public bool TheySell;   // an Offer: you can buy it
    public long Unit;       // sparks
    public long Stock;
    public bool IsShop;     // a player's shop rather than the NPC station
    public string Shop;     // whose
}

public Program()
{
    Runtime.UpdateFrequency = UpdateFrequency.Update100;
    if (!string.IsNullOrEmpty(Storage))
    {
        var p = Storage.Split(';');
        if (p.Length > 0) int.TryParse(p[0], out _cursor);
        if (p.Length > 1) int.TryParse(p[1], out _step);
        if (p.Length > 2) int.TryParse(p[2], out _nonce);
    }
}

public void Save() { Storage = _cursor + ";" + _step + ";" + _nonce; }

public void Main(string argument, UpdateType source)
{
    string data = ReadTag(DATA_TAG);
    if (data == null)
    {
        Draw("No " + DATA_TAG + " block.\n\nRename a block on this grid so its\n" +
             "name contains " + DATA_TAG + ", then wait one\nmining interval.");
        return;
    }

    Parse(data);
    CheckReply();

    if (!string.IsNullOrEmpty(argument)) Command(argument.Trim().ToLowerInvariant());

    Clamp();
    Draw(null);
    Save();
}

// ---- input -----------------------------------------------------------

void Command(string arg)
{
    switch (arg)
    {
        case "up": _cursor--; break;
        case "down": _cursor++; break;

        case "more": _step++; break;
        case "less": _step--; break;

        case "page":
            _page = (_page + 1) % PAGE_NAME.Length;
            _cursor = 0;
            break;

        case "buy": Order(true); break;
        case "sell": Order(false); break;

        default:
            _status = "Unknown button '" + arg + "'.";
            break;
    }
}

void Clamp()
{
    if (_step < 0) _step = 0;
    if (_step >= STEPS.Length) _step = STEPS.Length - 1;

    int n = CountRows();
    if (n == 0) { _cursor = 0; return; }

    // Wrap rather than stop. A cursor that sticks at the bottom of a list
    // feels broken when the only input you have is a button.
    if (_cursor < 0) _cursor = n - 1;
    if (_cursor >= n) _cursor = 0;
}

// ---- talking to the mod ----------------------------------------------

void Order(bool buying)
{
    if (_pending != 0)
    {
        _status = "Still waiting on the last order.";
        return;
    }

    Row row;
    if (!Selected(out row)) { _status = "Nothing selected."; return; }

    if (buying && !row.TheySell) { _status = "They are not selling that."; return; }
    if (!buying && row.TheySell) { _status = "They are not buying that."; return; }

    var tx = FindTag(TX_TAG);
    if (tx == null)
    {
        _status = "No " + TX_TAG + " block - nothing can be ordered.";
        return;
    }

    int qty = STEPS[_step];
    if (qty > row.Stock) qty = (int)row.Stock;
    if (qty <= 0) { _status = "None left."; return; }

    _nonce++;
    _pending = _nonce;

    // A shop and a station take different verbs. The mod resolves WHICH
    // shop from where the player is standing, so the row only has to say
    // that it is one.
    string verb = row.IsShop ? (buying ? "shopbuy" : "shopsell")
                             : (buying ? "buy" : "sell");

    tx.CustomData = "REQ|" + _nonce + "|" + verb + "|" + row.Item + "|" + qty;

    _status = (buying ? "Buying " : "Selling ") + qty + "x " + row.Item +
              (row.IsShop ? " from " + row.Shop : "") + "...";
}

void CheckReply()
{
    if (_pending == 0) return;

    var tx = FindTag(TX_TAG);
    if (tx == null) { _pending = 0; return; }

    string data = tx.CustomData;
    if (string.IsNullOrEmpty(data) || !data.StartsWith("ACK|", StringComparison.Ordinal)) return;

    var p = data.Split('|');
    if (p.Length < 4) return;

    int acked;
    if (!int.TryParse(p[1], out acked) || acked != _pending) return;

    _status = p[3];
    _lastAck = p[2] == "ok" ? "" : "REFUSED: ";
    _pending = 0;

    // Clear the mailbox so the next order starts from an empty slate and
    // a stale ACK cannot be mistaken for a fresh one.
    tx.CustomData = "";
}

// ---- reading the catalogue -------------------------------------------

IMyTerminalBlock FindTag(string tag)
{
    _scratch.Clear();
    GridTerminalSystem.GetBlocksOfType(_scratch,
        b => b.IsSameConstructAs(Me) &&
             b.CustomName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0);

    return _scratch.Count > 0 ? _scratch[0] : null;
}

string ReadTag(string tag)
{
    _scratch.Clear();
    GridTerminalSystem.GetBlocksOfType(_scratch,
        b => b.IsSameConstructAs(Me) &&
             b.CustomName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0 &&
             !string.IsNullOrEmpty(b.CustomData));

    for (int i = 0; i < _scratch.Count; i++)
        if (_scratch[i].CustomData.StartsWith("HOPE ", StringComparison.Ordinal))
            return _scratch[i].CustomData;

    return null;
}

void Parse(string raw)
{
    _fields.Clear();
    _rows.Clear();

    var lines = raw.Split('\n');
    for (int i = 0; i < lines.Length; i++)
    {
        string line = lines[i].Trim();
        int eq = line.IndexOf('=');
        if (eq <= 0) continue;

        string key = line.Substring(0, eq);
        string val = line.Substring(eq + 1);

        if (key == "price")
        {
            var p = val.Split('|');
            if (p.Length < 4) continue;

            long unit, stock;
            if (!long.TryParse(p[2], out unit)) continue;
            long.TryParse(p[3], out stock);

            _rows.Add(new Row
            {
                Item = p[0],
                TheySell = p[1] == "sell",
                Unit = unit,
                Stock = stock,
                IsShop = false,
                Shop = null
            });
            continue;
        }

        if (key == "shop")
        {
            // name|item|side|sparks|qty
            var p = val.Split('|');
            if (p.Length < 5) continue;

            long unit, stock;
            if (!long.TryParse(p[3], out unit)) continue;
            long.TryParse(p[4], out stock);

            _rows.Add(new Row
            {
                Item = p[1],
                TheySell = p[2] == "sell",
                Unit = unit,
                Stock = stock,
                IsShop = true,
                Shop = p[0]
            });
            continue;
        }

        _fields[key] = val;
    }
}

/// Whether a row belongs on the page currently showing.
bool OnPage(Row r)
{
    if (_page == 2) return r.IsShop;
    if (r.IsShop) return false;
    return _page == 0 ? r.TheySell : !r.TheySell;
}

int CountRows()
{
    int n = 0;
    for (int i = 0; i < _rows.Count; i++) if (OnPage(_rows[i])) n++;
    return n;
}

bool Selected(out Row row)
{
    row = default(Row);
    int n = 0;

    for (int i = 0; i < _rows.Count; i++)
    {
        if (!OnPage(_rows[i])) continue;
        if (n == _cursor) { row = _rows[i]; return true; }
        n++;
    }
    return false;
}

string Field(string key, string fallback)
{
    string v;
    return _fields.TryGetValue(key, out v) ? v : fallback;
}

long Num(string key)
{
    long v;
    return long.TryParse(Field(key, "0"), out v) ? v : 0L;
}

string Money(long sparks)
{
    long per = Num("sparksPerCoin");
    if (per <= 0) per = 100000000L;

    double coins = (double)sparks / per;
    string s = Math.Abs(coins) >= 1000.0 ? coins.ToString("N0")
             : Math.Abs(coins) >= 1.0 ? coins.ToString("0.##")
             : coins.ToString("0.######");

    return s + " " + Field("ticker", "HOPE");
}

// ---- drawing ---------------------------------------------------------

void Draw(string problem)
{
    var sb = new StringBuilder();

    if (problem != null)
    {
        sb.AppendLine("HOPECOIN STORE");
        sb.AppendLine("------------------------------");
        sb.AppendLine();
        sb.AppendLine(problem);
    }
    else
    {
        string station = Field("station", null);
        int rows = CountRows();

        sb.AppendLine(station == null ? "HOPECOIN STORE" : station.ToUpperInvariant());
        sb.AppendLine("------------------------------");
        sb.AppendLine("Wallet " + Money(Num("balance")));

        if (rows == 0)
        {
            sb.AppendLine(PAGE_NAME[_page] + "        [page] to flip");
            sb.AppendLine();
            sb.AppendLine(_page == 2
                ? "No player shops in range."
                : "Nothing here on this page.");
            sb.AppendLine("Trade range is " + Field("traderange", "2500") + "m.");
        }
        else
        {
            sb.AppendLine(PAGE_NAME[_page] + "        [page] to flip");
            sb.AppendLine();

            int shown = 0, n = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (!OnPage(r)) continue;

                bool here = n == _cursor;
                n++;

                // A window that follows the cursor, so a long catalogue
                // does not need a scrollbar we have no way to draw.
                if (n <= _cursor - 3 || shown >= 8) continue;
                shown++;

                sb.AppendLine(string.Format("{0}{1,-16}{2,7} {3}",
                    here ? ">" : " ", Trim(r.Item, 16), r.Stock, Money(r.Unit)));

                if (r.IsShop && here)
                    sb.AppendLine("   " + (r.TheySell ? "sells" : "buys") + " - " + Trim(r.Shop, 22));
            }

            Row sel;
            if (Selected(out sel))
            {
                int qty = STEPS[_step];
                if (qty > sel.Stock) qty = (int)sel.Stock;

                sb.AppendLine();
                sb.AppendLine("------------------------------");
                sb.AppendLine("Qty " + STEPS[_step] + (qty < STEPS[_step] ? " (only " + qty + " left)" : ""));
                sb.AppendLine("Cost " + Money(sel.Unit * qty));

                double fee = 0.0;
                double.TryParse(Field("fee", "0"), out fee);
                if (fee > 0.0)
                    sb.AppendLine("Fee  " + Money((long)(sel.Unit * qty * fee)));
            }
        }

        sb.AppendLine();
        sb.AppendLine("------------------------------");
        sb.Append(_lastAck);
        sb.AppendLine(_pending != 0 ? "Working..." : _status);
    }

    Echo(sb.ToString());

    _panels.Clear();
    GridTerminalSystem.GetBlocksOfType(_panels,
        p => p.IsSameConstructAs(Me) &&
             p.CustomName.IndexOf(SCREEN_TAG, StringComparison.OrdinalIgnoreCase) >= 0);

    _tick++;

    for (int i = 0; i < _panels.Count; i++)
    {
        try { DrawTerminal(_panels[i], problem); }
        catch
        {
            _panels[i].ContentType = ContentType.TEXT_AND_IMAGE;
            _panels[i].WriteText(sb.ToString());
        }
    }
}

static string Trim(string s, int width)
{
    if (s.Length <= width) return s;

    // Drop the "Component/" half first - the subtype is the useful part.
    int slash = s.IndexOf('/');
    if (slash > 0 && s.Length - slash - 1 <= width) return s.Substring(slash + 1);

    return s.Substring(0, width - 1) + ".";
}

// ======================================================================
//  Drawing
//
//  The screens used to be WriteText: monospace lines on a TEXT_AND_IMAGE
//  panel. That is readable and it is not a display. A trading terminal
//  that a player walks up to should tell them the important number before
//  they have finished reading, and text cannot do that - every line has
//  the same weight, so the balance and the cargo percentage compete.
//
//  So these draw instead. ContentType.SCRIPT plus DrawFrame gives real
//  sprites: filled rectangles, coloured text at any scale, and clipping.
//
//  Two facts about the surface decide all the geometry, and getting them
//  wrong is the usual reason a sprite script looks fine on one block and
//  is off the edge on another:
//
//    SurfaceSize is the visible area.
//    TextureSize is the drawing area, which is LARGER on wide panels.
//
//  The visible region is centred inside the texture, so everything is
//  offset by half the difference. Compute it once per panel, never assume
//  512x512, and a corner LCD and a wide panel both come out right.
// ======================================================================

/// Heartbeat, owned by the renderer so it works in any host script.
int _tick;

static string Clip(string s, int n)
{
    if (string.IsNullOrEmpty(s)) return "";
    return s.Length <= n ? s : s.Substring(0, n - 1) + ".";
}

/// One panel's geometry, worked out once per draw.
struct Canvas
{
    public IMyTextSurface Surface;
    public Vector2 Origin;      // top-left of the VISIBLE area, in texture space
    public Vector2 Size;        // visible size
    public float Scale;         // 1.0 on a standard panel, less on a small one

    public float X(float f) { return Origin.X + Size.X * f; }
    public float Y(float f) { return Origin.Y + Size.Y * f; }
}

Canvas Frame(IMyTextSurface surface)
{
    var c = new Canvas();
    c.Surface = surface;
    c.Size = surface.SurfaceSize;
    c.Origin = (surface.TextureSize - c.Size) * 0.5f;

    // Text sized against the panel rather than a constant, so a small
    // block is legible and a big one is not comically large.
    c.Scale = Math.Min(c.Size.X, c.Size.Y) / 512f;
    if (c.Scale < 0.35f) c.Scale = 0.35f;
    if (c.Scale > 1.6f) c.Scale = 1.6f;
    return c;
}

void Box(MySpriteDrawFrame f, Canvas c, float x, float y, float w, float h, Color col)
{
    f.Add(new MySprite(SpriteType.TEXTURE, "SquareSimple",
        new Vector2(c.X(x) + c.Size.X * w * 0.5f, c.Y(y) + c.Size.Y * h * 0.5f),
        new Vector2(c.Size.X * w, c.Size.Y * h), col));
}

void Label(MySpriteDrawFrame f, Canvas c, string text, float x, float y,
           float scale, Color col, TextAlignment align = TextAlignment.LEFT)
{
    f.Add(new MySprite(SpriteType.TEXT, text,
        new Vector2(c.X(x), c.Y(y)), null, col, "Monospace",
        align, scale * c.Scale));
}

/// A labelled progress bar. Track, fill, and the number written on it.
void Meter(MySpriteDrawFrame f, Canvas c, string label, double fraction,
           float y, Color col, string readout)
{
    if (fraction < 0.0) fraction = 0.0;
    if (fraction > 1.0) fraction = 1.0;

    Label(f, c, label, 0.05f, y, 0.5f, Dim);
    float barY = y + 0.038f;

    Box(f, c, 0.05f, barY, 0.90f, 0.030f, Track);
    if (fraction > 0.001)
    {
        Box(f, c, 0.05f, barY, 0.90f * (float)fraction, 0.030f, col);

        // A lit cap at the head of the fill. Reads as a level indicator
        // rather than a coloured stripe, and shows movement between ticks.
        Box(f, c, 0.05f + 0.90f * (float)fraction - 0.006f, barY - 0.006f,
            0.008f, 0.042f, Ink);
    }

    Label(f, c, readout, 0.95f, y, 0.5f, col, TextAlignment.RIGHT);
}

/// A tapered wedge. The one shape that stops these looking like a table
/// of numbers on a black rectangle.
void Wedge(MySpriteDrawFrame f, Canvas c, float x, float y, float w, float h,
           Color col, float rotation)
{
    f.Add(new MySprite(SpriteType.TEXTURE, "SquareTapered",
        new Vector2(c.X(x) + c.Size.X * w * 0.5f, c.Y(y) + c.Size.Y * h * 0.5f),
        new Vector2(c.Size.X * w, c.Size.Y * h), col, null, TextAlignment.CENTER,
        rotation));
}

/// The ground every screen is drawn on.
///
/// Dark plate, a faint engineering grid over it, a lit rail down the left
/// edge and tapered corners. None of it carries information - it is there
/// so the screen reads as a piece of equipment rather than a console dump,
/// and so the lit rail tells you from across the room that the thing is
/// powered and running.
void Backdrop(MySpriteDrawFrame f, Canvas c, Color accent)
{
    Box(f, c, 0f, 0f, 1f, 1f, Back);

    // The grid texture is nearly invisible on purpose. At this alpha it
    // reads as surface texture; any brighter and it fights the text.
    f.Add(new MySprite(SpriteType.TEXTURE, "Grid",
        new Vector2(c.X(0.5f), c.Y(0.5f)),
        new Vector2(c.Size.X, c.Size.Y), new Color(accent, 0.06f)));

    Box(f, c, 0f, 0f, 0.012f, 1f, accent);                 // lit rail
    Wedge(f, c, 0.012f, 0f, 0.05f, 0.05f, accent, 0f);     // top corner
    Wedge(f, c, 0.95f, 0.95f, 0.05f, 0.05f, accent, MathHelper.Pi);
}

/// The strip along the top of every screen: who we are, what page, and a
/// heartbeat so a frozen script is obvious at a glance.
void Chrome(MySpriteDrawFrame f, Canvas c, string title, Color accent)
{
    Backdrop(f, c, accent);

    Box(f, c, 0.012f, 0f, 0.988f, 0.105f, accent);
    Wedge(f, c, 0.90f, 0f, 0.14f, 0.105f, Back, 0f);

    Label(f, c, title, 0.055f, 0.012f, 0.75f, Back);

    // Heartbeat as a moving pip rather than a spinning slash: an ASCII
    // spinner is invisible at a glance, a pip that travels is not.
    string spin = "|/-\\".Substring(_tick % 4, 1);
    Box(f, c, 0.055f + (_tick % 8) * 0.014f, 0.088f, 0.010f, 0.010f, Back);

    Label(f, c, Field("ticker", "HOPE") + " " + spin, 0.955f, 0.020f, 0.55f,
          Ink, TextAlignment.RIGHT);
}

/// A row in a list, with an alternating band so the eye can track across.
/// Named ListRow rather than Row because the store terminal already has a
/// Row struct, and a helper that shadows a data type is a trap.
void ListRow(MySpriteDrawFrame f, Canvas c, int index, float top, float height,
             string left, string right, Color col)
{
    float y = top + index * height;
    if (y + height > 0.97f) return;

    if ((index & 1) == 1) Box(f, c, 0.04f, y, 0.92f, height * 0.92f, Stripe);

    Label(f, c, left, 0.06f, y + height * 0.12f, 0.5f, col);
    Label(f, c, right, 0.94f, y + height * 0.12f, 0.5f, col, TextAlignment.RIGHT);
}

// The palette. Deliberately few colours, and each one means something:
// accent for chrome, good for money coming in, warn for attention,
// bad for a fault the player must act on.
static readonly Color Back   = new Color(8, 12, 18);
static readonly Color Track  = new Color(28, 38, 50);
static readonly Color Stripe = new Color(18, 26, 36);
static readonly Color Ink    = new Color(226, 238, 250);
static readonly Color Dim    = new Color(128, 150, 172);
static readonly Color Good   = new Color(96, 214, 140);
static readonly Color Accent = new Color(94, 168, 232);
static readonly Color Warn   = new Color(240, 190, 90);
static readonly Color Bad    = new Color(238, 104, 104);

/// Put a surface into sprite mode. Idempotent and cheap, but it must be
/// done before DrawFrame or the panel keeps rendering its old text.
void Prepare(IMyTextSurface s)
{
    if (s.ContentType != ContentType.SCRIPT) s.ContentType = ContentType.SCRIPT;
    if (s.Script != "") s.Script = "";
}

// ---- the terminal screen ---------------------------------------------
//
// This one is a control surface, not a report. Somebody is standing at it
// pressing buttons, so the drawing has one job above all others: make the
// SELECTED row and the QUANTITY unmistakable, because those are the two
// things that decide what happens when they press Buy.
//
// Text could not do that. Every line had the same weight and the cursor
// was a ">" character competing with the item names beside it.

void DrawTerminal(IMyTextSurface s, string problem)
{
    Prepare(s);
    var c = Frame(s);

    bool busy = _pending != 0;
    Color accent = problem != null ? Bad : (busy ? Warn : Accent);

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, PAGE_NAME[_page], accent);

        // Balance, top right under the chrome: you cannot decide to buy
        // without it.
        Label(f, c, "BALANCE", 0.05f, 0.125f, 0.42f, Dim);
        Label(f, c, Money(Num("balance")), 0.95f, 0.118f, 0.72f, Ink, TextAlignment.RIGHT);

        if (problem != null)
        {
            Box(f, c, 0.04f, 0.24f, 0.92f, 0.10f, Bad);
            Label(f, c, Clip(problem, 30), 0.5f, 0.263f, 0.5f, Back, TextAlignment.CENTER);
            return;
        }

        // Which page, drawn as three segments rather than a word, so the
        // player can see at a glance that there are others to cycle to.
        for (int i = 0; i < 3; i++)
            Box(f, c, 0.05f + i * 0.312f, 0.195f, 0.29f, 0.012f,
                i == _page ? accent : Track);

        if (_rows.Count == 0)
        {
            Label(f, c, "Nothing here.", 0.05f, 0.30f, 0.7f, Dim);
            Label(f, c, "Move closer to a station, or cycle the page.",
                  0.05f, 0.39f, 0.42f, Dim);
            DrawFooter(f, c, busy);
            return;
        }

        // A window that follows the cursor. Eight rows, and the selected
        // one is always inside them.
        const int WINDOW = 8;
        int first = _cursor - 3;
        if (first > _rows.Count - WINDOW) first = _rows.Count - WINDOW;
        if (first < 0) first = 0;

        const float TOP = 0.235f, H = 0.068f;

        for (int i = 0; i < WINDOW && first + i < _rows.Count; i++)
        {
            var r = _rows[first + i];
            bool here = (first + i) == _cursor;
            float y = TOP + i * H;

            // The selection is a filled bar, not a character. That is the
            // whole reason this screen is drawn rather than printed.
            if (here) Box(f, c, 0.04f, y, 0.92f, H * 0.94f, accent);
            else if ((i & 1) == 1) Box(f, c, 0.04f, y, 0.92f, H * 0.94f, Stripe);

            Color ink = here ? Back : Ink;
            Color sub = here ? Back : Dim;

            Label(f, c, Clip(r.Item, 20), 0.06f, y + H * 0.10f, 0.48f, ink);
            Label(f, c, Money(r.Unit), 0.94f, y + H * 0.10f, 0.48f, ink, TextAlignment.RIGHT);
            Label(f, c, r.Stock.ToString("N0"), 0.70f, y + H * 0.10f, 0.42f, sub,
                  TextAlignment.RIGHT);

            if (r.IsShop)
                Label(f, c, Clip(r.Shop, 16), 0.06f + 0.30f, y + H * 0.10f, 0.36f, sub);
        }

        // Above the page segments, not on them. At 0.205 the text sat
        // across the segment bar and both became hard to read.
        if (_rows.Count > WINDOW)
            Label(f, c, (_cursor + 1) + " of " + _rows.Count, 0.95f, 0.165f, 0.36f,
                  Dim, TextAlignment.RIGHT);

        // The order being staged. Big, because it is what the button does.
        Row sel;
        if (Selected(out sel))
        {
            int want = STEPS[_step];
            int qty = want;
            if (qty > sel.Stock) qty = (int)sel.Stock;

            long cost = sel.Unit * qty;
            long balance = Num("balance");
            bool afford = _page == 1 || cost <= balance;

            Box(f, c, 0.04f, 0.795f, 0.92f, 0.115f, Track);

            Label(f, c, (_page == 1 ? "SELL " : "BUY ") + qty +
                        (qty < want ? " (all there is)" : ""),
                  0.06f, 0.812f, 0.5f, afford ? Ink : Bad);

            Label(f, c, Money(cost), 0.94f, 0.806f, 0.62f,
                  afford ? (_page == 1 ? Good : Ink) : Bad, TextAlignment.RIGHT);

            if (!afford)
                Label(f, c, "short " + Money(cost - balance), 0.94f, 0.868f, 0.36f,
                      Bad, TextAlignment.RIGHT);
        }

        DrawFooter(f, c, busy);
    }
}

/// The line that says what the script is doing and what it last heard
/// back. Small, permanent, and the first thing to read when something
/// has not worked.
void DrawFooter(MySpriteDrawFrame f, Canvas c, bool busy)
{
    string msg = busy ? "Working..." : (_lastAck.Length > 0 ? _lastAck : _status);
    Label(f, c, Clip(msg, 42), 0.05f, 0.935f, 0.38f, busy ? Warn : Dim);
}
