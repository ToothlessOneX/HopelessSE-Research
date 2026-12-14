// Sqlite (2026-11-01, v0.19.0): our own small wrapper on Windows' own SQLite, winsqlite3.dll (System32, Windows 10 1709 and later), so the
// plugin ships no SQLite DLL and needs no outside package (owner: no dependencies; route A chosen 2026-11-01 14:12).
// x64 only (the game is x64; on x64 there is one calling convention). Off the game (Linux, mono) the tests map "winsqlite3" to
// libsqlite3.so.0 with a dllmap in HopelessBiosphere.dll.config; the plugin ships no config, so in the game it is winsqlite3.dll only.
// If the DLL is missing, Open throws DllNotFoundException and Game/FishWorld falls back to the binary file (and logs why).
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HopelessBiosphere.Core
{
    public sealed class Sqlite : IDisposable
    {
        const string L = "winsqlite3"; const CallingConvention C = CallingConvention.Cdecl;
        [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_libversion();
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr tail);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_step(IntPtr st);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_reset(IntPtr st);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_finalize(IntPtr st);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_clear_bindings(IntPtr st);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_int64(IntPtr st, int i, long v);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_double(IntPtr st, int i, double v);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_text(IntPtr st, int i, byte[] v, int n, IntPtr destructor);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_blob(IntPtr st, int i, byte[] v, int n, IntPtr destructor);
        [DllImport(L, CallingConvention = C)] static extern long sqlite3_column_int64(IntPtr st, int i);
        [DllImport(L, CallingConvention = C)] static extern double sqlite3_column_double(IntPtr st, int i);
        [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_column_text(IntPtr st, int i);
        [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_column_blob(IntPtr st, int i);
        [DllImport(L, CallingConvention = C)] static extern int sqlite3_column_bytes(IntPtr st, int i);
        static readonly IntPtr TRANSIENT = new IntPtr(-1);   // SQLITE_TRANSIENT: SQLite copies the value at once
        const int ROW = 100, DONE = 101, OPEN_RW = 0x2, OPEN_CREATE = 0x4, OPEN_FULLMUTEX = 0x10000;

        IntPtr _db;
        public static string Version() => Utf8(sqlite3_libversion());
        static string Utf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return null; int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n]; Marshal.Copy(p, b, 0, n); return Encoding.UTF8.GetString(b);
        }
        static byte[] Z(string s) { var b = Encoding.UTF8.GetBytes(s); Array.Resize(ref b, b.Length + 1); return b; }   // zero-ended UTF-8

        public Sqlite(string path)
        {
            int rc = sqlite3_open_v2(Z(path), out _db, OPEN_RW | OPEN_CREATE | OPEN_FULLMUTEX, IntPtr.Zero);
            if (rc != 0) { string m = _db != IntPtr.Zero ? Utf8(sqlite3_errmsg(_db)) : "code " + rc; if (_db != IntPtr.Zero) sqlite3_close_v2(_db); _db = IntPtr.Zero; throw new Exception("sqlite open " + path + ": " + m); }
            sqlite3_busy_timeout(_db, 2000);
        }
        internal void Check(int rc, string what) { if (rc != 0 && rc != ROW && rc != DONE) throw new Exception("sqlite " + what + ": " + Utf8(sqlite3_errmsg(_db)) + " (code " + rc + ")"); }
        public void Exec(string sql) { using (var s = Prepare(sql)) while (s.Step()) { } }
        public Stmt Prepare(string sql) { IntPtr st; Check(sqlite3_prepare_v2(_db, Z(sql), -1, out st, IntPtr.Zero), "prepare " + sql); return new Stmt(this, st); }
        public void Dispose() { if (_db != IntPtr.Zero) { sqlite3_close_v2(_db); _db = IntPtr.Zero; } }

        public sealed class Stmt : IDisposable
        {
            readonly Sqlite _o; IntPtr _s;
            internal Stmt(Sqlite o, IntPtr s) { _o = o; _s = s; }
            public Stmt Bind(int i, long v) { _o.Check(sqlite3_bind_int64(_s, i, v), "bind"); return this; }
            public Stmt Bind(int i, double v) { _o.Check(sqlite3_bind_double(_s, i, v), "bind"); return this; }
            public Stmt Bind(int i, string v) { var b = Encoding.UTF8.GetBytes(v ?? ""); _o.Check(sqlite3_bind_text(_s, i, b, b.Length, TRANSIENT), "bind"); return this; }
            public Stmt Bind(int i, byte[] v) { _o.Check(sqlite3_bind_blob(_s, i, v, v.Length, TRANSIENT), "bind"); return this; }
            /// <summary>true: a row is ready; false: done.</summary>
            public bool Step() { int rc = sqlite3_step(_s); if (rc == ROW) return true; if (rc == DONE) return false; _o.Check(rc, "step"); return false; }
            public void Run() { while (Step()) { } Reset(); }
            public void Reset() { sqlite3_reset(_s); sqlite3_clear_bindings(_s); }
            public long Long(int i) => sqlite3_column_int64(_s, i);
            public double Double(int i) => sqlite3_column_double(_s, i);
            public string Text(int i) => Utf8(sqlite3_column_text(_s, i));
            public byte[] Blob(int i) { int n = sqlite3_column_bytes(_s, i); var b = new byte[n]; if (n > 0) Marshal.Copy(sqlite3_column_blob(_s, i), b, 0, n); return b; }
            public void Dispose() { if (_s != IntPtr.Zero) { sqlite3_finalize(_s); _s = IntPtr.Zero; } }
        }
    }
}
