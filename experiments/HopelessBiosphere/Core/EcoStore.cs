// EcoStore (2026-11-01, v0.20; v0.20.1 open only per read or write, rollback journal): every food-web cell of a world in one SQLite file,
// through our own winsqlite3 wrapper (Core/Sqlite). Open it with DB Browser for SQLite to look.
//   meta(k, v)     format = HSECO1, sim_days, scanned:<planet id> = 1 when that planet's water is fully gridded
//   cell(planet, j, i, hab, template, temp_c, lat, depth_m, fresh, day, nut, b, w)
//        b, w: the pools' biomass (g/m2 wet) and weights, little-endian float32, in the template's pool order (Data/eco_templates.csv)
//   v_cell (view): planet, j, i, template, temp_c, depth_m, days behind
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HopelessBiosphere.Core
{
    public sealed class EcoStore : IDisposable
    {
        readonly Sqlite _db; readonly Sqlite.Stmt _put, _all, _getMeta, _setMeta, _count; public readonly string Path, SqliteVersion; bool _closed;
        public EcoStore(string path)
        {
            Path = path; SqliteVersion = Sqlite.Version(); _db = new Sqlite(path);
            // v0.20.1: rollback journal (no -wal/-shm files left beside it) and the file is open only while one read or write runs: the game
            // checks every file of the world folder before it saves and failed on our open file (owner 2026-11-01 19:23, log: "Couldn't access file")
            _db.Exec("pragma journal_mode=delete"); _db.Exec("pragma synchronous=full");
            _db.Exec("create table if not exists meta(k text primary key, v text)");
            _db.Exec("create table if not exists cell(planet integer, j integer, i integer, hab text, template text, temp_c real, lat real, depth_m real, fresh integer, day real, nut real, b blob, w blob, primary key(planet, j, i)) without rowid");
            _db.Exec("create view if not exists v_cell as select planet, j, i, template, temp_c, depth_m, (select cast(v as real) from meta where k='sim_days') - day as days_behind from cell");
            _getMeta = _db.Prepare("select v from meta where k=?"); _setMeta = _db.Prepare("insert or replace into meta(k, v) values(?, ?)");
            string f = Meta("format"); if (f == null) SetMeta("format", "HSECO1"); else if (f != "HSECO1") throw new Exception("not a HopelessBiosphere food-web file (" + f + ")");
            _put = _db.Prepare("insert or replace into cell values(?,?,?,?,?,?,?,?,?,?,?,?,?)");
            _all = _db.Prepare("select planet, j, i, hab, template, temp_c, lat, depth_m, fresh, day, nut, b, w from cell");
            _count = _db.Prepare("select count(*) from cell");
        }
        public string Meta(string k) { _getMeta.Bind(1, k); string v = _getMeta.Step() ? _getMeta.Text(0) : null; _getMeta.Reset(); return v; }
        public void SetMeta(string k, string v) { _setMeta.Bind(1, k).Bind(2, v).Run(); }
        public double SimDays
        {
            get { double d; var v = Meta("sim_days"); return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN; }
            set { SetMeta("sim_days", value.ToString("R", CultureInfo.InvariantCulture)); }
        }
        public Dictionary<string, string> AllMeta()
        {
            var d = new Dictionary<string, string>(); using (var st = _db.Prepare("select k, v from meta")) while (st.Step()) d[st.Text(0)] = st.Text(1); return d;
        }
        public int Count() { _count.Step(); int n = (int)_count.Long(0); _count.Reset(); return n; }

        static byte[] Pack(float[] a) { var b = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, b, 0, b.Length); return b; }   // x86/x64 are little-endian
        static float[] Unpack(byte[] b, int n) { var a = new float[n]; Buffer.BlockCopy(b, 0, a, 0, Math.Min(b.Length, n * 4)); return a; }

        /// <summary>Write cells in one transaction (all or none).</summary>
        public void Write(IList<EcoCell> cells, double simDays)
        {
            _db.Exec("begin");
            try
            {
                foreach (var c in cells)
                    _put.Bind(1, (long)c.Planet).Bind(2, (long)c.J).Bind(3, (long)c.I).Bind(4, c.Hab).Bind(5, c.T.Hab).Bind(6, (double)c.TempC).Bind(7, (double)c.Lat)
                        .Bind(8, (double)c.Depth).Bind(9, c.Fresh ? 1L : 0L).Bind(10, c.Day).Bind(11, (double)c.Nut).Bind(12, Pack(c.B)).Bind(13, Pack(c.W)).Run();
                SimDays = simDays; _db.Exec("commit");
            }
            catch { try { _db.Exec("rollback"); } catch { } throw; }
        }

        /// <summary>Every stored cell whose template still exists with the same pool count (a changed template starts that cell fresh).</summary>
        public List<EcoCell> ReadAll(EcoWeb web, out int dropped)
        {
            var res = new List<EcoCell>(); dropped = 0;
            while (_all.Step())
            {
                EcoTemplate t; string tn = _all.Text(4);
                var b = _all.Blob(11); var w = _all.Blob(12);
                if (!web.Templates.TryGetValue(tn, out t) || b.Length != t.N * 4 || w.Length != t.N * 4) { dropped++; continue; }
                res.Add(new EcoCell { Planet = _all.Long(0), J = (int)_all.Long(1), I = (int)_all.Long(2), Hab = _all.Text(3), T = t, TempC = (float)_all.Double(5), Lat = (float)_all.Double(6),
                    Depth = (float)_all.Double(7), Fresh = _all.Long(8) != 0, Day = _all.Double(9), Nut = (float)_all.Double(10), B = Unpack(b, t.N), W = Unpack(w, t.N) });
            }
            _all.Reset(); return res;
        }

        public void Dispose()
        {
            if (_closed) return; _closed = true;
            foreach (var s in new[] { _put, _all, _getMeta, _setMeta, _count }) s?.Dispose();
            try { _db.Exec("pragma wal_checkpoint(truncate)"); } catch { }
            _db.Dispose();
        }
    }
}
