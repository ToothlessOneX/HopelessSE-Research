// samo_chaparral.js (HopelessBiosphere, 2026-11-03) - chaparral composition from the NPS Vegetation Mapping Inventory field plots of
// Santa Monica Mountains NRA (IRMA DataStore 2312924, public, 4887 plot events 2002-2005). Run in a browser tab on https://irma.nps.gov (the
// fetch stays in the page). Chaparral plots = plot events whose NVC association (xVegAssociation_lu) is a Shrubland led by Adenostoma,
// Ceanothus, Arctostaphylos, Quercus berberidifolia, Cercocarpus, Heteromeles, Rhus ovata or Prunus ilicifolia (coastal sage scrub left out).
// Output: plot count, the associations, and each species' mean cover (Real_Cover of the "All" stratum, summed / plots) and constancy;
// ground covers (rock, sand, litter). (saved tool)
function parse(t){const L=t.split(/\r?\n/).filter(x=>x.length);const h=L[0].split(',').map(s=>s.replace(/"/g,''));return L.slice(1).map(l=>{const v=[];let cur='',q=false;for(const ch of l){if(ch=='"'){q=!q;continue}if(ch==','&&!q){v.push(cur);cur='';continue}cur+=ch}v.push(cur);const o={};h.forEach((k,i)=>o[k]=v[i]);return o})}
async function samoChaparral(){
  const g=async id=>(await (await fetch('/DataStore/DownloadFile/'+id)).text());
  const EV=parse(await g(726943)), SP=parse(await g(726944)), SN=parse(await g(726948)), VA=parse(await g(726966));   // tPlotEvents, tPlotEventSpecies, tSpecies, xVegAssociation_lu
  const name={}; for(const s of SN) name[s.Spp_Code]=s.Field_Name; const an={}; for(const v of VA) an[v.NVC_Elcode]=v.NVC_Association;
  const chap=/^(Adenostoma|Ceanothus|Arctostaphylos|Quercus berberidifolia|Cercocarpus|Heteromeles|Rhus ovata|Prunus ilicifolia|Quercus john-tuckeri|Malosma laurina - Ceanothus)/;
  const sel={}, assoc={};
  for(const e of EV){ const a=an[e.NVC_Elcode]||''; if(chap.test(a)&&/Shrubland|Chaparral/.test(a)){ sel[e.Plot_Event]=1; assoc[a]=(assoc[a]||0)+1; } }
  const N=Object.keys(sel).length, cov={}, con={};
  for(const s of SP){ if(!sel[s.Plot_Event]||s.Stratum!='All') continue; const c=parseFloat(s.Real_Cover); if(isNaN(c)) continue; const n=name[s.Spp_Code]||s.Spp_Code; cov[n]=(cov[n]||0)+c; con[n]=(con[n]||0)+1; }
  const ground={}; for(const k of ['Large_Rocks','Small_Rocks','Sand','Litter']){ const a=EV.filter(e=>sel[e.Plot_Event]).map(e=>parseFloat(e[k])).filter(x=>!isNaN(x)); ground[k]='n'+a.length+' mean '+(a.reduce((s,x)=>s+x,0)/Math.max(1,a.length)).toFixed(1); }
  return {plots:N, assoc:Object.entries(assoc).sort((a,b)=>b[1]-a[1]).slice(0,20), ground,
    species:Object.keys(cov).sort((a,b)=>cov[b]-cov[a]).slice(0,60).map(k=>k+' meancov '+(cov[k]/N).toFixed(2)+' const '+(100*con[k]/N).toFixed(0)+'%')};
}
samoChaparral();
