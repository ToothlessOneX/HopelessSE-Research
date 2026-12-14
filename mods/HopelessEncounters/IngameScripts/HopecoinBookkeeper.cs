// =====================================================================
//  HOPECOIN BOOKKEEPER
//  A programmable block script for HopelessEncounters.
//
//  WHAT IT IS
//    A ledger console for your own grid. It shows what you are holding,
//    what your mining rig is earning, what your cargo is worth at the
//    nearest station's prices, and what has changed since it last ran.
//
//  WHY IT NEEDS THE MOD
//    A programmable block runs in the Ingame sandbox. It cannot see a
//    mod's types, cannot call MyAPIGateway, and has no idea the ledger
//    exists. So the mod writes a snapshot into the CustomData of any
//    block whose name contains [HOPE], and this script reads it. That
//    one string is the entire seam between the two worlds.
//
//  SETUP
//    1. Rename any block on the grid to include [HOPE] - a beacon, an
//       antenna, an LCD, this programmable block. The mod fills its
//       CustomData every mining interval.
//    2. Name any LCD to include [HOPE] to have a report drawn on it.
//       Add a page tag to pick which one:  [HOPE:WALLET]  [HOPE:CARGO]
//       [HOPE:RIG]  [HOPE:LEDGER].  A plain [HOPE] LCD gets the summary.
//    3. Load this script and hit Run. It updates itself from then on.
//
//  IF NOTHING APPEARS
//    Check the block is named right, then wait one mining interval - the
//    mod publishes on the same clock it pays rewards on. Echo says what
//    the script can and cannot see.
// =====================================================================

// ---- settings. Edit these, they are read at compile time. ------------

const string TAG = "[HOPE]";        // what marks a data block and a screen
const bool SHOW_EMPTY_CARGO = false; // list item types you hold none of
const int LEDGER_LINES = 8;          // transactions on the ledger page

// ---- state that survives a recompile via Storage ---------------------

long _lastBalance = -1;
long _lastEarned = -1;
double _lastSeen = -1.0;

readonly Dictionary<string, long> _prices = new Dictionary<string, long>();
readonly Dictionary<string, long> _stock = new Dictionary<string, long>();
readonly Dictionary<string, string> _fields = new Dictionary<string, string>();
readonly List<string> _rigs = new List<string>();
readonly List<string> _txs = new List<string>();

readonly List<IMyTerminalBlock> _scratch = new List<IMyTerminalBlock>();
readonly List<IMyTextPanel> _panels = new List<IMyTextPanel>();
readonly List<IMyPowerProducer> _producers = new List<IMyPowerProducer>();
readonly List<MyInventoryItem> _items = new List<MyInventoryItem>();

int _spin;

public Program()
{
    Runtime.UpdateFrequency = UpdateFrequency.Update100;   // about every 1.6s
    LoadStorage();
}

public void Save()
{
    Storage = _lastBalance + ";" + _lastEarned + ";" + _lastSeen.ToString("F1");
}

void LoadStorage()
{
    if (string.IsNullOrEmpty(Storage)) return;

    var parts = Storage.Split(';');
    if (parts.Length > 0) long.TryParse(parts[0], out _lastBalance);
    if (parts.Length > 1) long.TryParse(parts[1], out _lastEarned);
    if (parts.Length > 2) double.TryParse(parts[2], out _lastSeen);
}

public void Main(string argument, UpdateType source)
{
    _spin++;

    string raw = ReadSnapshot();
    if (raw == null)
    {
        Report("No [HOPE] data block found.\n\n" +
               "Rename a block on this grid so its name contains " + TAG +
               ".\nThe mod fills its CustomData every mining interval.");
        return;
    }

    if (!Parse(raw))
    {
        Report("Found a " + TAG + " block, but its CustomData is not a\n" +
               "Hopecoin snapshot yet.\n\n" +
               "Wait one mining interval. If it stays empty, the mod is not\n" +
               "running on this world or the grid is not one of yours.");
        return;
    }

    DrawAll();
    Save();
}

// ---- reading the seam ------------------------------------------------

string ReadSnapshot()
{
    _scratch.Clear();
    GridTerminalSystem.GetBlocksOfType(_scratch,
        b => b.IsSameConstructAs(Me) &&
             b.CustomName.IndexOf(TAG, StringComparison.OrdinalIgnoreCase) >= 0 &&
             !string.IsNullOrEmpty(b.CustomData));

    // Prefer whichever block actually holds a snapshot - a tagged LCD is
    // just as valid a mailbox as a tagged beacon.
    for (int i = 0; i < _scratch.Count; i++)
        if (_scratch[i].CustomData.StartsWith("HOPE ")) return _scratch[i].CustomData;

    return _scratch.Count > 0 ? _scratch[0].CustomData : null;
}

bool Parse(string raw)
{
    if (!raw.StartsWith("HOPE ")) return false;

    _fields.Clear();
    _prices.Clear();
    _stock.Clear();
    _rigs.Clear();
    _txs.Clear();

    var lines = raw.Split('\n');
    for (int i = 0; i < lines.Length; i++)
    {
        string line = lines[i].Trim();
        if (line.Length == 0) continue;

        int eq = line.IndexOf('=');
        if (eq <= 0) continue;

        string key = line.Substring(0, eq);
        string val = line.Substring(eq + 1);

        if (key == "rig") { _rigs.Add(val); continue; }
        if (key == "tx") { _txs.Add(val); continue; }

        if (key == "price")
        {
            // item|side|sparks|amount
            var p = val.Split('|');
            if (p.Length < 4) continue;

            long sparks, amount;
            if (!long.TryParse(p[2], out sparks)) continue;
            long.TryParse(p[3], out amount);

            string k = p[1] + ":" + p[0];
            _prices[k] = sparks;
            _stock[k] = amount;
            continue;
        }

        _fields[key] = val;
    }
    return _fields.ContainsKey("balance");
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

double Real(string key)
{
    double v;
    return double.TryParse(Field(key, "0"), out v) ? v : 0.0;
}

// ---- money -----------------------------------------------------------

string Money(long sparks)
{
    long per = Num("sparksPerCoin");
    if (per <= 0) per = 100000000L;

    double coins = (double)sparks / per;
    string s;

    // Big numbers do not need eight decimals, and small ones are useless
    // without them.
    if (Math.Abs(coins) >= 1000.0) s = coins.ToString("N0");
    else if (Math.Abs(coins) >= 1.0) s = coins.ToString("0.##");
    else s = coins.ToString("0.########");

    return s + " " + Field("ticker", "HOPE");
}

string Delta(long now, long then)
{
    if (then < 0 || now == then) return "";
    long d = now - then;
    return (d > 0 ? "  +" : "  ") + Money(d);
}

// ---- what the mod cannot tell us: this grid ---------------------------

double GridPowerMW()
{
    _producers.Clear();
    GridTerminalSystem.GetBlocksOfType(_producers, p => p.IsSameConstructAs(Me));

    double mw = 0.0;
    for (int i = 0; i < _producers.Count; i++)
    {
        var p = _producers[i];
        if (p == null || !p.Enabled || !p.IsFunctional) continue;
        mw += p.CurrentOutput;
    }
    return mw;
}

/// Every item on the construct, by "Type/Subtype", plus how full it is.
Dictionary<string, long> Cargo(out double fill)
{
    var totals = new Dictionary<string, long>();
    double used = 0.0, max = 0.0;

    _scratch.Clear();
    GridTerminalSystem.GetBlocksOfType(_scratch, b => b.IsSameConstructAs(Me) && b.HasInventory);

    for (int b = 0; b < _scratch.Count; b++)
    {
        var block = _scratch[b];
        for (int n = 0; n < block.InventoryCount; n++)
        {
            var inv = block.GetInventory(n);
            if (inv == null) continue;

            used += (double)inv.CurrentVolume;
            max += (double)inv.MaxVolume;

            _items.Clear();
            inv.GetItems(_items);

            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                string key = Short(it.Type.TypeId) + "/" + it.Type.SubtypeId;

                long have;
                totals.TryGetValue(key, out have);
                totals[key] = have + (long)it.Amount;
            }
        }
    }

    fill = max > 0.0 ? used / max : 0.0;
    return totals;
}

static string Short(string typeId)
{
    // "MyObjectBuilder_Ingot" -> "Ingot", to match how the mod names items.
    int i = typeId.LastIndexOf('_');
    return i >= 0 && i < typeId.Length - 1 ? typeId.Substring(i + 1) : typeId;
}

// ---- pages -----------------------------------------------------------

void DrawAll()
{
    long balance = Num("balance");

    double fill;
    var cargo = Cargo(out fill);

    string summary = PageSummary(balance, cargo, fill);
    string wallet = PageWallet(balance);
    string cargoPage = PageCargo(cargo, fill);
    string rig = PageRig();
    string ledger = PageLedger();

    Echo(summary);

    _panels.Clear();
    GridTerminalSystem.GetBlocksOfType(_panels,
        p => p.IsSameConstructAs(Me) &&
             p.CustomName.IndexOf(TAG, StringComparison.OrdinalIgnoreCase) >= 0);

    long holdValue = CargoValue(cargo);
    _tick++;

    for (int i = 0; i < _panels.Count; i++)
    {
        var panel = _panels[i];
        string name = panel.CustomName.ToUpperInvariant();

        // Each tag picks a screen; a panel tagged only [HOPE] gets BOOKS,
        // which is the one worth having if you only hang one.
        //
        // Wrapped, with the printed page as the fallback: a surface that
        // refuses sprite mode should still show something. A blank screen
        // and a broken script look identical from across the room.
        try
        {
            if (name.Contains("[HOPE:WALLET]")) DrawWallet(panel, balance);
            else if (name.Contains("[HOPE:CARGO]")) DrawCargo(panel, cargo, fill, holdValue);
            else if (name.Contains("[HOPE:RIG]")) DrawRig(panel);
            else if (name.Contains("[HOPE:LEDGER]")) DrawLedger(panel);
            else DrawSummary(panel, balance, fill, holdValue);
        }
        catch
        {
            string text = summary;
            if (name.Contains("[HOPE:WALLET]")) text = wallet;
            else if (name.Contains("[HOPE:CARGO]")) text = cargoPage;
            else if (name.Contains("[HOPE:RIG]")) text = rig;
            else if (name.Contains("[HOPE:LEDGER]")) text = ledger;

            panel.ContentType = ContentType.TEXT_AND_IMAGE;
            panel.WriteText(text);
        }
    }

    _lastBalance = balance;
}

string Header(string title)
{
    string spin = "|/-\\".Substring(_spin % 4, 1);
    return Field("name", "Hopecoin") + " - " + title + "  " + spin + "\n" +
           "--------------------------------\n";
}

string PageSummary(long balance, Dictionary<string, long> cargo, double fill)
{
    var sb = new StringBuilder();
    sb.Append(Header("BOOKS"));

    sb.AppendLine("Balance   " + Money(balance) + Delta(balance, _lastBalance));

    double mine = 0.0;
    long earned = 0;
    for (int i = 0; i < _rigs.Count; i++)
    {
        var p = _rigs[i].Split('|');
        if (p.Length < 3) continue;

        double mw;
        long e;
        if (double.TryParse(p[1], out mw)) mine += mw;
        if (long.TryParse(p[2], out e)) earned += e;
    }

    double net = Real("netmw");
    if (_rigs.Count > 0)
    {
        sb.AppendLine("Mined     " + Money(earned) + Delta(earned, _lastEarned));
        sb.AppendLine("Rigs      " + _rigs.Count + ", " + mine.ToString("F2") +
                      " MW of " + net.ToString("F2") + " MW");
        sb.AppendLine("Per hour  " + Money(PerHour(mine, net)));
        _lastEarned = earned;
    }
    else
    {
        sb.AppendLine("No rigs. Sit in this ship and run /hope rig.");
    }

    long value = CargoValue(cargo);
    if (value > 0) sb.AppendLine("Hold      " + Money(value) + " at " +
                                 Field("station", "the nearest station"));
    sb.AppendLine("Cargo     " + fill.ToString("P0") + " full");

    if (Field("chain", "ok") != "ok")
        sb.AppendLine("\n!! LEDGER CHAIN BROKEN - tell the server owner");

    return sb.ToString();
}

/// What one interval pays us, scaled to an hour, at the current share.
long PerHour(double mineMW, double networkMW)
{
    if (mineMW <= 0.0 || networkMW <= 0.0) return 0L;

    double interval = Real("intervalSec");
    if (interval <= 0.0) return 0L;

    double share = mineMW / networkMW;
    if (share > 1.0) share = 1.0;

    return (long)(Num("reward") * share * (3600.0 / interval));
}

string PageWallet(long balance)
{
    var sb = new StringBuilder();
    sb.Append(Header("WALLET"));

    sb.AppendLine("Balance    " + Money(balance) + Delta(balance, _lastBalance));
    sb.AppendLine();
    sb.AppendLine("Issued     " + Money(Num("issued")));
    sb.AppendLine("Cap        " + Money(Num("cap")));

    long cap = Num("cap");
    if (cap > 0)
    {
        double pct = (double)Num("issued") / cap;
        sb.AppendLine("Mined out  " + pct.ToString("P2"));
        sb.AppendLine(Bar(pct, 28));
    }

    sb.AppendLine();
    sb.AppendLine("Height     " + Field("height", "0"));
    sb.AppendLine("Reward     " + Money(Num("reward")) + " per " +
                  (Real("intervalSec") / 60.0).ToString("F0") + " min");

    string halving = Field("halvingIn", null);
    if (halving != null)
    {
        double n;
        double.TryParse(halving, out n);
        sb.AppendLine("Halving    in " + halving + " (" +
                      (n * Real("intervalSec") / 3600.0).ToString("F1") + "h)");
    }

    sb.AppendLine("Fee        " + (Real("fee") * 100.0).ToString("0.##") + "% per trade");
    return sb.ToString();
}

static string Bar(double fraction, int width)
{
    if (fraction < 0.0) fraction = 0.0;
    if (fraction > 1.0) fraction = 1.0;

    int filled = (int)Math.Round(fraction * width);
    var sb = new StringBuilder("[");

    for (int i = 0; i < width; i++) sb.Append(i < filled ? '#' : '.');
    return sb.Append(']').ToString();
}

string PageCargo(Dictionary<string, long> cargo, double fill)
{
    var sb = new StringBuilder();
    sb.Append(Header("HOLD"));

    sb.AppendLine("Cargo " + fill.ToString("P0") + " full");
    sb.AppendLine(Bar(fill, 28));
    sb.AppendLine();

    string station = Field("station", null);
    if (station == null)
    {
        sb.AppendLine("No station in range, so nothing is priced.");
        sb.AppendLine("Fly within " + Field("traderange", "2500") + "m of one.");
        sb.AppendLine();
    }
    else
    {
        sb.AppendLine("Priced at " + station + ":");
    }

    long total = 0;
    var keys = new List<string>(cargo.Keys);
    keys.Sort();

    for (int i = 0; i < keys.Count; i++)
    {
        string item = keys[i];
        long qty = cargo[item];
        if (qty <= 0 && !SHOW_EMPTY_CARGO) continue;

        long unit;
        bool sellable = _prices.TryGetValue("buy:" + item, out unit);
        long worth = sellable ? unit * qty : 0;
        total += worth;

        sb.AppendLine(string.Format("{0,-22} {1,8} {2}",
            Trim(item, 22), qty, sellable ? Money(worth) : ""));
    }

    if (total > 0)
    {
        sb.AppendLine();
        sb.AppendLine("Sellable here: " + Money(total));

        double fee = Real("fee");
        if (fee > 0.0) sb.AppendLine("After fee:     " + Money((long)(total * (1.0 - fee))));
    }
    return sb.ToString();
}

long CargoValue(Dictionary<string, long> cargo)
{
    long total = 0;
    foreach (var pair in cargo)
    {
        long unit;
        if (_prices.TryGetValue("buy:" + pair.Key, out unit)) total += unit * pair.Value;
    }
    return total;
}

static string Trim(string s, int width)
{
    return s.Length <= width ? s : s.Substring(0, width - 1) + ".";
}

string PageRig()
{
    var sb = new StringBuilder();
    sb.Append(Header("RIGS"));

    double net = Real("netmw");
    double here = GridPowerMW();

    sb.AppendLine("This grid  " + here.ToString("F2") + " MW");
    sb.AppendLine("Network    " + net.ToString("F2") + " MW");
    sb.AppendLine("Idle below " + Field("minrigmw", "0.05") + " MW");
    sb.AppendLine();

    if (_rigs.Count == 0)
    {
        sb.AppendLine("You have no registered rigs.");
        sb.AppendLine();
        sb.AppendLine("Sit in a ship you own and run:");
        sb.AppendLine("   /hope rig");
        return sb.ToString();
    }

    for (int i = 0; i < _rigs.Count; i++)
    {
        var p = _rigs[i].Split('|');
        if (p.Length < 3) continue;

        double mw;
        double.TryParse(p[1], out mw);

        long earned;
        long.TryParse(p[2], out earned);

        double share = net > 0.0 ? mw / net : 0.0;

        sb.AppendLine(Trim(p[0].Length == 0 ? "(unnamed)" : p[0], 30));
        sb.AppendLine(string.Format("   {0,6:F2} MW   {1,6:P1} of network", mw, share));
        sb.AppendLine("   earned " + Money(earned));
        sb.AppendLine("   " + Bar(share, 24));
    }
    return sb.ToString();
}

string PageLedger()
{
    var sb = new StringBuilder();
    sb.Append(Header("LEDGER"));

    if (Field("chain", "ok") != "ok")
        sb.AppendLine("!! CHAIN BROKEN - the ledger has been altered\n");

    if (_txs.Count == 0)
    {
        sb.AppendLine("Nothing yet. Mine, trade or get paid and it");
        sb.AppendLine("will show up here.");
        return sb.ToString();
    }

    int from = _txs.Count - LEDGER_LINES;
    if (from < 0) from = 0;

    for (int i = from; i < _txs.Count; i++)
    {
        var p = _txs[i].Split('|');
        if (p.Length < 4) continue;

        long amount;
        long.TryParse(p[2], out amount);

        sb.AppendLine(string.Format("{0,-9} {1,14}", Trim(p[1], 9), Money(amount)));
        sb.AppendLine("   " + Trim(p[3], 29));
    }
    return sb.ToString();
}

void Report(string message)
{
    Echo(message);

    _panels.Clear();
    GridTerminalSystem.GetBlocksOfType(_panels,
        p => p.IsSameConstructAs(Me) &&
             p.CustomName.IndexOf(TAG, StringComparison.OrdinalIgnoreCase) >= 0);

    for (int i = 0; i < _panels.Count; i++)
    {
        _panels[i].ContentType = ContentType.TEXT_AND_IMAGE;
        _panels[i].WriteText("Hopecoin Bookkeeper\n----------------\n\n" + message);
    }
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

// ---- the screens -----------------------------------------------------
//
// One method per function, each answering a single question at a glance.
// Priority is deliberate: the thing a player walked over to find out is
// drawn largest, and everything else is support.

/// BOOKS - the default. "Am I making money, and is anything wrong?"
void DrawSummary(IMyTextSurface s, long balance, double fill, long value)
{
    Prepare(s);
    var c = Frame(s);

    bool broken = Field("chain", "ok") != "ok";

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, "BOOKS", broken ? Bad : Accent);

        // The balance is the answer to the question. Nothing else on this
        // screen is allowed to compete with it.
        //
        // 1.5 rather than 1.9, and the delta on its own line: at 1.9 a
        // four-figure balance ran under the delta and the two overlapped.
        // Found by rendering the layout rather than by reading the code,
        // which is the only way that class of fault ever shows up.
        Label(f, c, Money(balance), 0.05f, 0.15f, 1.5f, Ink);

        long change = balance - _lastBalance;
        if (change != 0)
            Label(f, c, (change > 0 ? "+" : "") + Money(change) + " since last look",
                  0.05f, 0.29f, 0.5f, change > 0 ? Good : Warn);

        double mine = MyPower();
        double net = Real("netmw");

        if (_rigs.Count > 0)
        {
            double share = net > 0.0 ? mine / net : 0.0;
            Meter(f, c, "SHARE OF THE NETWORK", share, 0.42f, Good,
                  (share * 100.0).ToString("F1") + "%");

            Label(f, c, _rigs.Count + " rig(s), " + mine.ToString("F2") + " MW of " +
                  net.ToString("F2"), 0.05f, 0.52f, 0.45f, Dim);
            Label(f, c, Money(PerHour(mine, net)) + " /hr", 0.95f, 0.52f,
                  0.55f, Good, TextAlignment.RIGHT);
        }
        else
        {
            Box(f, c, 0.05f, 0.42f, 0.90f, 0.10f, Track);
            Label(f, c, "NO RIGS REGISTERED", 0.5f, 0.435f, 0.6f, Warn,
                  TextAlignment.CENTER);
            Label(f, c, "sit in this ship and run /hope rig", 0.5f, 0.487f,
                  0.42f, Dim, TextAlignment.CENTER);
        }

        Meter(f, c, "CARGO", fill, 0.62f, fill > 0.9 ? Warn : Accent,
              fill.ToString("P0"));

        if (value > 0)
            Label(f, c, "Hold is worth " + Money(value) + " at " +
                  Field("station", "the nearest station"),
                  0.05f, 0.74f, 0.45f, Dim);

        // A broken chain is the one thing worth shouting about.
        if (broken)
        {
            Box(f, c, 0.04f, 0.86f, 0.92f, 0.10f, Bad);
            Label(f, c, "LEDGER CHAIN BROKEN", 0.5f, 0.885f, 0.62f, Back,
                  TextAlignment.CENTER);
        }
        else
        {
            Label(f, c, "supply " + Money(Num("minted")) + " of " + Money(Num("cap")),
                  0.05f, 0.90f, 0.42f, Dim);
        }
    }
}

/// WALLET - "what is my money doing?"
void DrawWallet(IMyTextSurface s, long balance)
{
    Prepare(s);
    var c = Frame(s);

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, "WALLET", Accent);

        Label(f, c, Money(balance), 0.05f, 0.16f, 1.5f, Ink);
        Label(f, c, Field("owner", "you"), 0.05f, 0.34f, 0.5f, Dim);

        long minted = Num("minted"), cap = Num("cap");
        double issued = cap > 0 ? (double)minted / cap : 0.0;
        Meter(f, c, "ISSUED OF ALL THERE WILL EVER BE", issued, 0.46f, Accent,
              issued.ToString("P2"));

        Label(f, c, "reward now", 0.05f, 0.60f, 0.45f, Dim);
        Label(f, c, Money(Num("reward")), 0.95f, 0.60f, 0.5f, Ink, TextAlignment.RIGHT);

        Label(f, c, "halves in", 0.05f, 0.67f, 0.45f, Dim);
        Label(f, c, Field("tohalving", "-") + " payouts", 0.95f, 0.67f, 0.5f,
              Ink, TextAlignment.RIGHT);

        Label(f, c, "height", 0.05f, 0.74f, 0.45f, Dim);
        Label(f, c, Field("height", "0"), 0.95f, 0.74f, 0.5f, Ink, TextAlignment.RIGHT);

        Label(f, c, "Nothing converts to or from SE credits.",
              0.05f, 0.88f, 0.40f, Dim);
    }
}

/// RIGS - "which of my ships are earning, and which have gone dark?"
void DrawRig(IMyTextSurface s)
{
    Prepare(s);
    var c = Frame(s);

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, "RIGS", _rigs.Count > 0 ? Accent : Warn);

        if (_rigs.Count == 0)
        {
            Label(f, c, "None registered.", 0.05f, 0.30f, 0.8f, Warn);
            Label(f, c, "A rig earns by power DRAWN, not installed.",
                  0.05f, 0.42f, 0.45f, Dim);
            Label(f, c, "It needs " + Real("minmw").ToString("F2") + " MW to count.",
                  0.05f, 0.49f, 0.45f, Dim);
            Label(f, c, "Sit aboard and run  /hope rig", 0.05f, 0.60f, 0.55f, Ink);
            return;
        }

        double net = Real("netmw");
        double mine = MyPower();
        double share = net > 0.0 ? mine / net : 0.0;

        Meter(f, c, "TOTAL SHARE", share, 0.14f, Good, (share * 100.0).ToString("F1") + "%");
        Label(f, c, Money(PerHour(mine, net)) + " per hour at this rate",
              0.05f, 0.24f, 0.45f, Dim);

        Label(f, c, "RIG", 0.06f, 0.32f, 0.42f, Dim);
        Label(f, c, "MW      EARNED", 0.94f, 0.32f, 0.42f, Dim, TextAlignment.RIGHT);

        for (int i = 0; i < _rigs.Count; i++)
        {
            var p = _rigs[i].Split('|');
            if (p.Length < 3) continue;

            double mw;
            long earned;
            double.TryParse(p[1], out mw);
            long.TryParse(p[2], out earned);

            bool dark = mw < Real("minmw");
            ListRow(f, c, i, 0.39f, 0.072f,
                Clip(p[0], 18) + (dark ? "  DARK" : ""),
                mw.ToString("F2") + "   " + Money(earned),
                dark ? Warn : Ink);
        }
    }
}

/// CARGO - "what am I carrying and what is it worth?"
void DrawCargo(IMyTextSurface s, Dictionary<string, long> cargo, double fill, long value)
{
    Prepare(s);
    var c = Frame(s);

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, "HOLD", fill > 0.9 ? Warn : Accent);

        Meter(f, c, "CAPACITY", fill, 0.14f, fill > 0.9 ? Warn : Accent, fill.ToString("P0"));

        Label(f, c, "worth", 0.05f, 0.26f, 0.45f, Dim);
        Label(f, c, Money(value), 0.95f, 0.245f, 0.75f, Good, TextAlignment.RIGHT);
        Label(f, c, "at " + Field("station", "the nearest station"),
              0.05f, 0.32f, 0.40f, Dim);

        var keys = new List<string>(cargo.Keys);
        keys.Sort();

        int row = 0;
        for (int i = 0; i < keys.Count && row < 8; i++)
        {
            long qty = cargo[keys[i]];
            if (qty <= 0) continue;

            ListRow(f, c, row, 0.40f, 0.070f, Clip(ItemLabel(keys[i]), 20), qty.ToString("N0"), Ink);
            row++;
        }

        if (row == 0) Label(f, c, "Empty.", 0.05f, 0.42f, 0.6f, Dim);
        else if (keys.Count > row)
            Label(f, c, "+" + (keys.Count - row) + " more", 0.05f, 0.94f, 0.4f, Dim);
    }
}

/// LEDGER - "what has actually happened?"
void DrawLedger(IMyTextSurface s)
{
    Prepare(s);
    var c = Frame(s);

    bool broken = Field("chain", "ok") != "ok";

    using (var f = s.DrawFrame())
    {
        Chrome(f, c, "LEDGER", broken ? Bad : Accent);

        if (broken)
        {
            Box(f, c, 0.04f, 0.13f, 0.92f, 0.09f, Bad);
            Label(f, c, "CHAIN VERIFICATION FAILED", 0.5f, 0.152f, 0.55f, Back,
                  TextAlignment.CENTER);
        }
        else
        {
            Label(f, c, "chain verified to height " + Field("height", "0"),
                  0.05f, 0.14f, 0.45f, Good);
        }

        if (_txs.Count == 0)
        {
            Label(f, c, "Nothing yet.", 0.05f, 0.30f, 0.7f, Dim);
            Label(f, c, "Mine, trade or get paid and it shows up here.",
                  0.05f, 0.39f, 0.42f, Dim);
            return;
        }

        // Newest first: the last thing that happened is the thing somebody
        // walked over to check.
        int shown = 0;
        for (int i = _txs.Count - 1; i >= 0 && shown < 9; i--)
        {
            var p = _txs[i].Split('|');
            if (p.Length < 4) continue;

            long amount;
            long.TryParse(p[2], out amount);

            string kind = p[1];
            bool incoming = kind == "Reward" || kind == "Sale" || kind == "Receive" ||
                            kind == "Grant";

            ListRow(f, c, shown, 0.24f, 0.078f,
                Clip(kind + "  " + p[3], 26),
                (incoming ? "+" : "-") + Money(amount),
                incoming ? Good : Ink);
            shown++;
        }
    }
}

// ---- small helpers the screens lean on -------------------------------

double MyPower()
{
    double mw = 0.0;
    for (int i = 0; i < _rigs.Count; i++)
    {
        var p = _rigs[i].Split('|');
        if (p.Length < 2) continue;
        double v;
        if (double.TryParse(p[1], out v)) mw += v;
    }
    return mw;
}

/// "Component/SteelPlate" reads better as "SteelPlate" on a small screen.
/// Distinct from Short(), which strips the MyObjectBuilder_ prefix off a
/// type id - different string, different job, easy to conflate.
static string ItemLabel(string item)
{
    if (string.IsNullOrEmpty(item)) return "";
    int slash = item.IndexOf('/');
    return slash >= 0 && slash + 1 < item.Length ? item.Substring(slash + 1) : item;
}
