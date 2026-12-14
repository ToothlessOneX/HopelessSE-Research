// PartAssembler - at plugin load, joins every <name>.partNN set in the plugin's folder (from split-parts.ps1 / split-parts.py) into
// <name>, checks it against <name>.sha256 ("<sha256>  <name>"), and deletes the parts. No manual step for the owner.
// Rewritten 2026-10-31 by the large-file-handoff-packaging skill's rules: no copy was found (container, D:\Claude, the vault).
// Only .partNN (two digits, three past 100) is joined; any other scheme is left alone and logged.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HopelessBiosphere
{
    static class PartAssembler
    {
        internal static int Joined, Failed;
        static readonly Regex Part = new Regex(@"^(?<name>.+)\.part(?<n>\d{2,3})$", RegexOptions.Compiled);

        internal static void Run(string folder)
        {
            if (!Directory.Exists(folder)) return;
            var sets = new Dictionary<string, List<KeyValuePair<int, string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                var m = Part.Match(Path.GetFileName(f));
                if (!m.Success) { if (Regex.IsMatch(f, @"\.(zip|7z)\.\d{3}$")) Plugin.Log("parts: IGNORED (not .partNN): " + f); continue; }
                string target = Path.Combine(Path.GetDirectoryName(f), m.Groups["name"].Value);
                List<KeyValuePair<int, string>> l; if (!sets.TryGetValue(target, out l)) sets[target] = l = new List<KeyValuePair<int, string>>();
                l.Add(new KeyValuePair<int, string>(int.Parse(m.Groups["n"].Value), f));
            }
            foreach (var kv in sets) Join(kv.Key, kv.Value.OrderBy(p => p.Key).ToList());
            if (sets.Count > 0) Plugin.Log("parts: " + Joined + " joined, " + Failed + " failed (of " + sets.Count + " sets)");
        }

        static void Join(string target, List<KeyValuePair<int, string>> parts)
        {
            string name = Path.GetFileName(target);
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Key != i) { Failed++; Plugin.Log("parts: MISSING PARTS " + name + " ... have [" + string.Join(",", parts.Select(p => p.Key)) + "], need [0.." + parts.Max(p => p.Key) + "]"); return; }
            string side = target + ".sha256", want = null;
            if (File.Exists(side)) { var t = File.ReadAllText(side).Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (t.Length > 0) want = t[0].ToLowerInvariant(); }
            string tmp = target + ".joining";
            string got;
            using (var sha = SHA256.Create())
            {
                using (var w = File.Create(tmp))
                    foreach (var p in parts)
                    {
                        var b = File.ReadAllBytes(p.Value); w.Write(b, 0, b.Length); sha.TransformBlock(b, 0, b.Length, null, 0);
                    }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                got = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
            if (want != null && want != got) { File.Delete(tmp); Failed++; Plugin.Log("parts: SHA256 MISMATCH " + name + " (got " + got + ", want " + want + ")"); return; }
            if (File.Exists(target)) File.Delete(target);
            File.Move(tmp, target);
            foreach (var p in parts) File.Delete(p.Value);
            Joined++;
            Plugin.Log("parts: joined " + name + " from " + parts.Count + " parts, sha256 " + got + (want == null ? " (NOT verified: no .sha256 sidecar)" : " (verified)"));
        }
    }
}
