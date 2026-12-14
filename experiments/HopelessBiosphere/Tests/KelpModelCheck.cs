// KelpModelCheck: reads a built kelp .mwm with Keen's importer and asks the game's own MyMaterialDescriptor.WindScaleAndFreq for each
// part (the value the renderer copies into the shader), and dumps the geometry (positions, normals, uv, part) for the preview. (saved test)
using System; using System.IO; using System.Linq; using System.Collections.Generic; using VRageRender.Import; using VRageMath; using VRageMath.PackedVector;
class KelpModelCheck { static int Main(string[] a) {
  var im = new MyModelImporter(); im.ImportData(a[0], null); var t = im.GetTagData(); int fail = 0;
  var hv = (HalfVector4[])t["Vertices"]; var nb = (Byte4[])t["Normals"]; var uv = (HalfVector2[])t["TexCoords0"];
  var w = new BinaryWriter(File.Create(a[1])); w.Write(hv.Length);
  foreach (var h in hv) { var q = h.ToVector4(); w.Write(q.X * q.W); w.Write(q.Y * q.W); w.Write(q.Z * q.W); }
  foreach (var n in nb) { var v = VRage.Import.VF_Packer.UnpackNormal(n.PackedValue); w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
  foreach (var u in uv) { var v = u.ToVector2(); w.Write(v.X); w.Write(v.Y); }
  var tg = (Byte4[])t["Tangents"]; foreach (var x0 in tg) { var x = x0; var v = VRage.Import.VF_Packer.UnpackTangentSign(ref x); w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }
  var parts = (List<MyMeshPartInfo>)t["MeshParts"]; w.Write(parts.Count);
  foreach (var p in parts) { var ws = p.m_MaterialDesc.WindScaleAndFreq; Console.WriteLine(p.m_MaterialDesc.MaterialName + "  " + p.Technique + "  WindScaleAndFreq (the game's getter) = " + ws + "  tris " + p.m_indices.Count / 3);
    w.Write(ws.X); w.Write(ws.Y); w.Write(p.m_indices.Count); foreach (var i in p.m_indices) w.Write(i); }
  w.Close(); return fail; } }
