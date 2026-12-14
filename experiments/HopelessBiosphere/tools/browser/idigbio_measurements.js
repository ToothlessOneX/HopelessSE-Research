// idigbio_measurements.js (2026-11-05). Museum specimen measurements for one species, from iDigBio (Arctos "dynamicProperties":
// weight, total length, tail, hind foot, ear), adults only, as median and 10th / 90th percentiles. Saved tool.
// The cloud shell cannot reach search.idigbio.org; run this in the browser (any page on search.idigbio.org) with the javascript tool.
// 2026-11-05: weight in g and lengths in mm whatever the record's unit. Batch use: wrap the body in async function meas(SPECIES)
// and call it per species (see research/biome_animals.md 'Museum specimen medians').
// usage: set SPECIES, paste, run; the result object is the answer. First use: Lemmus trimucronatus (brown lemming), 3695 records, 82 adults.
const SPECIES = "lemmus trimucronatus";
let recs = [], off = 0, total = 1;
while (off < total) {
  const r = await fetch('https://search.idigbio.org/v2/search/records?rq=' + encodeURIComponent(JSON.stringify({ scientificname: SPECIES, "data.dwc:dynamicProperties": { type: "exists" } })) + '&limit=100&offset=' + off).then(r => r.json());
  total = r.itemCount; for (const it of r.items) recs.push(it.data['dwc:dynamicProperties'] || ''); off += 100;
}
const vals = {}; let adults = 0;
for (const s of recs) {
  let a; try { a = JSON.parse(s); } catch (e) { continue; } if (!Array.isArray(a)) continue;
  const m = {}; for (const x of a) m[x.attribute_type] = x;
  const ls = (m['life stage'] || {}).attribute_value || ''; if (!/adult/i.test(ls) || /sub/i.test(ls)) continue; adults++;
  for (const k of ['weight', 'total length', 'tail length', 'hind foot with claw', 'ear from notch']) if (m[k]) { let v = parseFloat(m[k].attribute_value); const u = (m[k].attribute_units || ''); if (u == 'kg') v *= 1000; if (u == 'cm') v *= 10; if (!isNaN(v))   // 2026-11-05: kg and cm records (big animals)
      (vals[k] = vals[k] || []).push(v); }
}
const q = (a, p) => { a = a.slice().sort((x, y) => x - y); return a[Math.floor(p * (a.length - 1))]; };
const o = { species: SPECIES, records: recs.length, adults }; for (const k in vals) o[k] = { n: vals[k].length, median: q(vals[k], 0.5), p10: q(vals[k], 0.1), p90: q(vals[k], 0.9) }; o
