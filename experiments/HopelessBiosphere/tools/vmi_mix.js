// vmi_mix.js (HopelessBiosphere, 2026-11-03) - species cover in one biome from any NPS Vegetation Mapping Inventory "open format" field-data
// package (tPlotEvents, tPlotEventSpecies, tSpecies; same tables in every park). Run in a browser tab on https://irma.nps.gov (the fetch stays in
// the page). Plot events are chosen by their alliance (Alliance_Scientific, where the park has it) or their NVC association name (xVegAssociation_lu)
// matching a regular expression of lead genera. Output: plot count, the alliances/associations, each species' mean cover (Real_Cover summed over
// strata / plots) and constancy. (saved tool; used for desert v0.49.0: Joshua Tree NP)
// Joshua Tree NP (IRMA 2312919): vmiMix({ev:726841, sp:726842, names:726846, assoc:726868}, /^(Larrea|Ambrosia|Encelia|Yucca brevifolia|...)/)
// Santa Monica Mountains (IRMA 2312924, chaparral): see samo_chaparral.js (ids 726943, 726944, 726948, 726966; stratum "All" only).
function parse(t){const L=t.split(/\r?\n/).filter(x=>x.length);const h=L[0].split(',').map(s=>s.replace(/"/g,''));return L.slice(1).map(l=>{const v=[];let cur='',q=false;for(const ch of l){if(ch=='"'){q=!q;continue}if(ch==','&&!q){v.push(cur);cur='';continue}cur+=ch}v.push(cur);const o={};h.forEach((k,i)=>o[k]=v[i]);return o})}
async function vmiMix(ids, lead){
  const g=async id=>(await (await fetch('/DataStore/DownloadFile/'+id)).text());
  const EV=parse(await g(ids.ev)), SP=parse(await g(ids.sp)), SN=parse(await g(ids.names)), VA=ids.assoc?parse(await g(ids.assoc)):[];
  const name={}; for(const s of SN) name[s.Spp_Code]=s.Field_Name; const an={}; for(const v of VA) an[v.NVC_Elcode]=v.NVC_Association;
  const sel={}, groups={};
  for(const e of EV){ const a=(e.Alliance_Scientific && e.Alliance_Scientific!='N/A') ? e.Alliance_Scientific : (an[e.NVC_Elcode]||''); if(lead.test(a)){ sel[e.Plot_Event]=1; groups[a]=(groups[a]||0)+1; } }
  const N=Object.keys(sel).length, cov={}, con={}, seen={};
  for(const s of SP){ if(!sel[s.Plot_Event]) continue; const c=parseFloat(s.Real_Cover); if(isNaN(c)) continue; const n=name[s.Spp_Code]||s.Spp_Code;
    cov[n]=(cov[n]||0)+c; const k=s.Plot_Event+'|'+n; if(!seen[k]){ seen[k]=1; con[n]=(con[n]||0)+1; } }
  return {plots:N, groups:Object.entries(groups).sort((a,b)=>b[1]-a[1]).slice(0,25),
    species:Object.keys(cov).sort((a,b)=>cov[b]-cov[a]).slice(0,60).map(k=>k+' meancov '+(cov[k]/N).toFixed(3)+' const '+(100*con[k]/N).toFixed(0)+'%')};
}
