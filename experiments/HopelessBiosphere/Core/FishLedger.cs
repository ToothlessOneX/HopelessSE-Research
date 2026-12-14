// FishLedger (2026-11-01, v0.19.0): the fish of every cell the player has met, kept in one SQLite file per world
// (HopelessBiosphere_fish.db in the world's save folder), so only the cells near the player are in memory and the rest wait on disk
// and are brought up to date in the background or when the player comes back (Game/FishWorld).
// Tables (open the file with DB Browser for SQLite to look):
//   meta(k, v)                       'format' = HSLEDGER1, 'sim_days' = the world's fish calendar
//   cell(planet, i, j, habitat, fresh, depth_m, temp_c, area_m2, forage_kg, day)   one row per 500 m cell; day = the sim day it is up to
//   pop(planet, i, j, species, ages)  ages = the number of fish in each age class, little-endian float32 (row = Data/fish_eco.csv row)
//   v_cell (view)                     per cell: species count, fish from age 1 and the days it is behind, for reading by hand
// Suitability, bands and capacity are not stored: FishEco.Seed rebuilds them from the cell's description, then the stored numbers
// replace the seeded ones (as the HSFISH file did). float32: 7 digits, enough for fish counts (measured in Tests/FishLedgerCheck).
// WAL journal: a crash during a write leaves the last finished write (SQLite's own rollback). Used from one thread at a time.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HopelessBiosphere.Core
{
    public sealed class FishLedger : IDisposable
    {
        readonly Sqlite _db; readonly Sqlite.Stmt _getCell, _getPop, _putCell, _delPop, _putPop, _oldest, _setMeta, _getMeta, _count;
        public readonly string Path, SqliteVersion;
        public FishLedger(string path)
        {
            Path = path; SqliteVersion = Sqlite.Version(); _db = new Sqlite(path);
            _db.Exec("pragma journal_mode=wal"); _db.Exec("pragma synchronous=normal");
            _db.Exec("create table if not exists meta(k text primary key, v text)");
            _db.Exec("create table if not exists cell(planet integer, i integer, j integer, habitat text, fresh integer, depth_m real, temp_c real, area_m2 real, forage_kg real, day real, primary key(planet, i, j)) without rowid");
            _db.Exec("create table if not exists pop(planet integer, i integer, j integer, species integer, ages blob, primary key(planet, i, j, species)) without rowid");
            _db.Exec("create index if not exists cell_day on cell(day)");
            _db.Exec("create view if not exists v_cell as select c.planet, c.i, c.j, c.habitat, c.depth_m, c.temp_c, (select count(*) from pop p where p.planet=c.planet and p.i=c.i and p.j=c.j) as species, " +
                     "(select cast(v as real) from meta where k='sim_days') - c.day as days_behind from cell c");
            _getMeta = _db.Prepare("select v from meta where k=?"); _setMeta = _db.Prepare("insert or replace into meta(k, v) values(?, ?)");
            string fmt = Meta("format"); if (fmt == null) SetMeta("format", "HSLEDGER1"); else if (fmt != "HSLEDGER1") throw new Exception("not a HopelessBiosphere fish ledger (" + fmt + ")");
            _getCell = _db.Prepare("select habitat, fresh, depth_m, temp_c, area_m2, forage_kg, day from cell where planet=? and i=? and j=?");
            _getPop = _db.Prepare("select species, ages from pop where planet=? and i=? and j=?");
            _putCell = _db.Prepare("insert or replace into cell values(?,?,?,?,?,?,?,?,?,?)");
            _delPop = _db.Prepare("delete from pop where planet=? and i=? and j=?");
            _putPop = _db.Prepare("insert into pop values(?,?,?,?,?)");
            _oldest = _db.Prepare("select planet, i, j, day from cell where day < ? order by day limit ?");
            _count = _db.Prepare("select count(*) from cell");
        }

        public string Meta(string k) { _getMeta.Bind(1, k); string v = _getMeta.Step() ? _getMeta.Text(0) : null; _getMeta.Reset(); return v; }
        public void SetMeta(string k, string v) { _setMeta.Bind(1, k).Bind(2, v).Run(); }
        public double SimDays
        {
            get { var v = Meta("sim_days"); double d; return v != null && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0; }
            set { SetMeta("sim_days", value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }
        }
        public int Count() { _count.Step(); int n = (int)_count.Long(0); _count.Reset(); return n; }

        /// <summary>The stored cell, seeded through eco then given its stored numbers; null if the ledger does not have it.</summary>
        public FishPatch Read(FishEco eco, CellKey k)
        {
            _getCell.Bind(1, k.Planet).Bind(2, (long)k.I).Bind(3, (long)k.J);
            if (!_getCell.Step()) { _getCell.Reset(); return null; }
            var p = new FishPatch { Habitat = _getCell.Text(0), Fresh = _getCell.Long(1) != 0, Depth = (float)_getCell.Double(2), TempC = (float)_getCell.Double(3), AreaM2 = (float)_getCell.Double(4) };
            double bg = _getCell.Double(5), day = _getCell.Double(6); _getCell.Reset();
            eco.Seed(p); p.BgKg = Math.Min(bg, p.BgCap); p.Day = day;
            _getPop.Bind(1, k.Planet).Bind(2, (long)k.I).Bind(3, (long)k.J);
            while (_getPop.Step())
            {
                int row = (int)_getPop.Long(0); var b = _getPop.Blob(1); double[] cur;
                if (!p.Pop.TryGetValue(row, out cur)) continue;                       // only species this place still suits
                int n = Math.Min(cur.Length, b.Length / 4); for (int a = 0; a < n; a++) cur[a] = BitConverter.ToSingle(b, a * 4);
                for (int a = n; a < cur.Length; a++) cur[a] = 0;
            }
            _getPop.Reset(); return p;
        }

        /// <summary>Write cells in one transaction (all or none).</summary>
        public void Write(IEnumerable<KeyValuePair<CellKey, FishPatch>> cells, double simDays)
        {
            _db.Exec("begin");
            try
            {
                foreach (var kv in cells)
                {
                    var k = kv.Key; var p = kv.Value;
                    _putCell.Bind(1, k.Planet).Bind(2, (long)k.I).Bind(3, (long)k.J).Bind(4, p.Habitat).Bind(5, p.Fresh ? 1L : 0L).Bind(6, (double)p.Depth).Bind(7, (double)p.TempC)
                        .Bind(8, (double)p.AreaM2).Bind(9, p.BgKg).Bind(10, p.Day).Run();
                    _delPop.Bind(1, k.Planet).Bind(2, (long)k.I).Bind(3, (long)k.J).Run();
                    foreach (var sp in p.Pop)
                    {
                        var b = new byte[sp.Value.Length * 4]; for (int a = 0; a < sp.Value.Length; a++) Array.Copy(BitConverter.GetBytes((float)sp.Value[a]), 0, b, a * 4, 4);
                        _putPop.Bind(1, k.Planet).Bind(2, (long)k.I).Bind(3, (long)k.J).Bind(4, (long)sp.Key).Bind(5, b).Run();
                    }
                }
                SimDays = simDays;
                _db.Exec("commit");
            }
            catch { try { _db.Exec("rollback"); } catch { } throw; }
        }

        /// <summary>The cells furthest behind (day before 'before'), oldest first.</summary>
        public List<KeyValuePair<CellKey, double>> Oldest(double before, int max)
        {
            var res = new List<KeyValuePair<CellKey, double>>(); _oldest.Bind(1, before).Bind(2, (long)max);
            while (_oldest.Step()) res.Add(new KeyValuePair<CellKey, double>(new CellKey(_oldest.Long(0), (int)_oldest.Long(1), (int)_oldest.Long(2)), _oldest.Double(3)));
            _oldest.Reset(); return res;
        }

        bool _closed;
        public void Dispose()
        {
            if (_closed) return; _closed = true;
            foreach (var s in new[] { _getCell, _getPop, _putCell, _delPop, _putPop, _oldest, _setMeta, _getMeta, _count }) s?.Dispose();
            try { _db.Exec("pragma wal_checkpoint(truncate)"); } catch { }
            _db.Dispose();
        }
    }
}

namespace HopelessBiosphere.Core
{
    /// <summary>A 500 m cell: the planet's entity id and its longitude (I) and latitude (J) steps.</summary>
    public struct CellKey : IEquatable<CellKey>
    {
        public readonly long Planet; public readonly int I, J;
        public CellKey(long planet, int i, int j) { Planet = planet; I = i; J = j; }
        public bool Equals(CellKey o) => Planet == o.Planet && I == o.I && J == o.J;
        public override bool Equals(object o) => o is CellKey && Equals((CellKey)o);
        public override int GetHashCode() => unchecked((Planet.GetHashCode() * 397 ^ I) * 397 ^ J);
        public static bool operator ==(CellKey a, CellKey b) => a.Equals(b);
        public static bool operator !=(CellKey a, CellKey b) => !a.Equals(b);
        public CellKey Offset(int di, int dj) => new CellKey(Planet, I + di, J + dj);
        public override string ToString() => I + "," + J;
    }
}
