// EcoSaveCheck (v0.20.1): the food-web store never holds a file in the world folder (the game checks every file there before it saves;
// v0.20.0 kept HopelessBiosphere_eco.db open and the owner's world failed to save, 2026-11-01 19:23). Uses the plugin's real
// FishWorld.SwitchWorld / SaveNow with a temporary world folder and real SQLite. (saved test)
//  1 after a save: the world file opens with FileShare.None (no handle held), and no -wal/-shm/-journal/.new file is left
//  2 the world loads back with the same cells
//  3 a v0.20.0 world (WAL mode, data still in the -wal file, as after a game exit) loads with its data, and the -wal/-shm are removed
// usage: mono EcoSaveCheck.exe <eco_templates.csv> <fish_eco.csv> <scratch dir>
using System; using System.IO; using System.Linq; using System.Reflection; using System.Collections.Generic; using HopelessBiosphere.Core;
class EcoSaveCheck {
  static int fail; static void Check(bool ok, string w) { Console.WriteLine((ok ? "PASS " : "FAIL ") + w); if (!ok) fail++; }
  static int Main(string[] a) {
    var W = typeof(HopelessBiosphere.Plugin).Assembly.GetType("HopelessBiosphere.FishWorld"); var F = BindingFlags.Static | BindingFlags.NonPublic;
    W.GetMethod("Load", F).Invoke(null, null); var web = (EcoWeb)W.GetField("Web", F).GetValue(null);
    var sw = W.GetMethod("SwitchWorld", F); var save = W.GetMethod("SaveNow", F);
    string world = Path.Combine(a[2], "world_test"); if (Directory.Exists(world)) Directory.Delete(world, true); Directory.CreateDirectory(world);
    sw.Invoke(null, new object[] { world });
    var cells = web.Templates.Values.Select((t, k) => { var c = web.NewCell(t, r => 1f, t.TDesign, 30); c.Planet = 5; c.J = k; c.I = 1; c.Hab = t.Hab; for (int d = 0; d < 20; d++) web.Step(c, 1, true); return c; }).ToArray();
    var dict = (Dictionary<long, EcoCell>)W.GetField("_cells", F).GetValue(null); var key = W.GetMethod("Key", F);
    foreach (var c in cells) dict[(long)key.Invoke(null, new object[] { c.Planet, c.J, c.I })] = c;
    W.GetField("_list", F).SetValue(null, dict.Values.ToArray()); web.SimDays = 20;
    save.Invoke(null, new object[] { false });
    string db = Path.Combine(world, "HopelessBiosphere_eco.db"); bool excl = false;
    try { using (var fs = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) excl = fs.Length > 0; } catch (Exception e) { Console.WriteLine("   " + e.Message); }
    var extra = Directory.GetFiles(world).Select(Path.GetFileName).Where(n => n != "HopelessBiosphere_eco.db").ToArray();
    // on Windows a handle blocks FileShare.None; mono on Linux does not track SQLite's native handles, so also list the open ones
    var open = new List<string>(); if (Directory.Exists("/proc/self/fd")) foreach (var fd in Directory.GetFiles("/proc/self/fd")) { try { var t = new Mono.Unix.UnixSymbolicLinkInfo(fd).ContentsPath; if (t.StartsWith(world)) open.Add(t); } catch { } }
    Check(open.Count == 0, "1b no open handle into the world folder after a save (" + open.Count + ")");
    Check(excl && extra.Length == 0, "1 after a save the world file opens exclusively (no handle held); other files in the world folder: " + (extra.Length == 0 ? "none" : string.Join(", ", extra)));
    sw.Invoke(null, new object[] { null }); sw.Invoke(null, new object[] { world });
    var back = ((Dictionary<long, EcoCell>)W.GetField("_cells", F).GetValue(null)).Values.ToList();
    bool same = back.Count == cells.Length && cells.All(c => { var b = back.First(x => x.J == c.J); return b.B.SequenceEqual(c.B) && b.Day == c.Day && b.T == c.T; });
    excl = false; try { using (var fs = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) excl = true; } catch { }
    Check(same && excl, "2 the world loads back: " + back.Count + " cells equal; and loading holds no handle either");
    // 3 a v0.20.0 world: WAL mode, data left in -wal (copy the files while the connection is open, as a game exit leaves them)
    sw.Invoke(null, new object[] { null });
    string w2 = Path.Combine(a[2], "world_v200"); if (Directory.Exists(w2)) Directory.Delete(w2, true); Directory.CreateDirectory(w2);
    string src = Path.Combine(a[2], "v200_src.db"); foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(src + x)) File.Delete(src + x);
    var old = new Sqlite(src); old.Exec("pragma journal_mode=wal"); old.Dispose();
    var st = new EcoStore(src); st.Write(cells, 77);   // EcoStore now sets rollback journal: force WAL again to copy what v0.20.0 left
    st.Dispose();
    var s2 = new Sqlite(src); s2.Exec("pragma journal_mode=wal"); s2.Exec("pragma wal_autocheckpoint=0"); s2.Exec("update meta set v='88' where k='sim_days'");
    foreach (var x in new[] { "", "-wal", "-shm" }) if (File.Exists(src + x)) File.Copy(src + x, Path.Combine(w2, "HopelessBiosphere_eco.db" + x), true);
    bool walThere = File.Exists(Path.Combine(w2, "HopelessBiosphere_eco.db-wal")); s2.Dispose();
    sw.Invoke(null, new object[] { w2 });
    var back2 = ((Dictionary<long, EcoCell>)W.GetField("_cells", F).GetValue(null)).Values.ToList(); var left = Directory.GetFiles(w2).Select(Path.GetFileName).ToArray();
    Check(walThere && back2.Count == cells.Length && Math.Abs(web.SimDays - 88) < 1e-9 && left.Length == 1, "3 a v0.20.0 world with data in -wal: " + back2.Count + " cells, sim day " + web.SimDays + " (88 was only in the -wal); files left: " + string.Join(", ", left));
    sw.Invoke(null, new object[] { null });
    Console.WriteLine(fail == 0 ? "ECO SAVE PASS" : "ECO SAVE FAIL (" + fail + ")"); return fail; } }
