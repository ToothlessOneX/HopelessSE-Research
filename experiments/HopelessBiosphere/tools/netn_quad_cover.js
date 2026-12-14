// netn_quad_cover.js (HopelessBiosphere, 2026-11-02) - ground cover of the forest floor from the NPS Northeast Temperate Network
// forest monitoring data package 2006-2026 (IRMA DataStore Reference 2315861, public). Run in a browser tab on https://irma.nps.gov
// (the files are fetched there; this session's shell cannot reach the site). Cover classes 0-9 are read as the class midpoints
// (0, <1 -> 0.5, 1-2 -> 1.5, 2-5 -> 3.5, 5-10 -> 7.5, 10-25 -> 17.5, 25-50 -> 37.5, 50-75 -> 62.5, 75-95 -> 85, 95-100 -> 97.5);
// a character with no row in a quadrat is 0; QA/QC visits are left out. Per park: mean substrate cover per 1 m2 quadrat
// (QuadCharacter_NETN.csv, file 761427) and the vascular understory per quadrat (sum over species, capped at 100; QuadSpecies_NETN.csv,
// file 761429). (saved tool)
function parse(t){const L=t.split(/\r?\n/).filter(x=>x.length);const h=L[0].split(',').map(s=>s.replace(/"/g,''));return L.slice(1).map(l=>{const v=[];let cur='',q=false;for(const ch of l){if(ch=='"'){q=!q;continue}if(ch==','&&!q){v.push(cur);cur='';continue}cur+=ch}v.push(cur);const o={};h.forEach((k,i)=>o[k]=v[i]);return o})}
const mid=[0,0.5,1.5,3.5,7.5,17.5,37.5,62.5,85,97.5], Q=['UC','UR','MR','BR','BC','BL','ML','UL'];
async function netn(){
  const qc=parse(await (await fetch('/DataStore/DownloadFile/761427?Reference=2315861')).text());
  const qs=parse(await (await fetch('/DataStore/DownloadFile/761429?Reference=2315861')).text());
  const ev={}, lab={}, sub={}, quad={}, out={};
  for(const r of qc){ if(r.IsQAQC=='TRUE') continue; (ev[r.ParkUnit]=ev[r.ParkUnit]||new Set()).add(r.EventID); lab[r.CharacterCode]=r.CharacterLabel;
    for(const q of Q){const c=parseInt(r[q]); if(!isNaN(c)) sub[r.ParkUnit+'|'+r.CharacterCode]=(sub[r.ParkUnit+'|'+r.CharacterCode]||0)+mid[c];}}
  for(const r of qs){ if(r.IsQAQC=='TRUE') continue; (ev[r.ParkUnit]=ev[r.ParkUnit]||new Set()).add(r.EventID);
    for(const q of Q){const c=parseInt(r[q]); if(!isNaN(c)&&c>0){const k=r.ParkUnit+'|'+r.EventID+'|'+q; quad[k]=(quad[k]||0)+mid[c];}}}
  for(const p in ev){ const n=ev[p].size*8; out[p]={events:ev[p].size}; for(const k in sub){const [pp,c]=k.split('|'); if(pp==p) out[p][lab[c]]=+(sub[k]/n).toFixed(1);}
    let s=0,over=0; for(const e of ev[p]) for(const q of Q){const v=Math.min(100,quad[p+'|'+e+'|'+q]||0); s+=v; if(v>50) over++;} out[p].understoryMean=+(s/n).toFixed(1); out[p].quadsUnderstoryOver50=+(100*over/n).toFixed(1); }
  return out;
}
netn();
