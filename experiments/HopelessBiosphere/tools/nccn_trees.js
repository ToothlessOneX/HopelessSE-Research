// nccn_trees.js (HopelessBiosphere, 2026-11-03) - temperate rain forest composition from the NPS NCCN Forest Vegetation Monitoring
// data package 2005-2018 (IRMA DataStore 2306277, public). Run in a browser tab on https://irma.nps.gov (the fetch stays in the page,
// nothing is saved to disk). Plots: OLYM.1-* (Olympic NP west-side valleys and coast, 0-300 m: Queets, Bogachiel, Quinault, Coast) and
// LEWI.* (Cape Disappointment Sitka spruce, 0-300 m); 1 ha each. Last survey per plot, events and trees not excluded.
// Output: live (status L) basal area and stem share by species, stems and basal area per ha; live height and DBH quantiles by species
// (all surveys); trunk moss abundance; snag heights. Also the Abies share in the west-side 600-900 m plots (OLYM.3-023/027/057). (saved tool)
function parse(t){const L=t.split(/\r?\n/).filter(x=>x.length);const h=L[0].split(',').map(s=>s.replace(/"/g,''));return L.slice(1).map(l=>{const v=[];let cur='',q=false;for(const ch of l){if(ch=='"'){q=!q;continue}if(ch==','&&!q){v.push(cur);cur='';continue}cur+=ch}v.push(cur);const o={};h.forEach((k,i)=>o[k]=v[i]);return o})}
async function nccnTrees(){
  const g=async id=>(await (await fetch('/DataStore/DownloadFile/'+id+'?Reference=2306277')).text());
  const OBS=parse(await g(722323));   // NCCN_ForestVegetation_TreeObservations.csv
  const q=a=>{a.sort((x,y)=>x-y);return 'n'+a.length+' p10 '+a[Math.floor(a.length*.1)]+' med '+a[a.length>>1]+' p90 '+a[Math.floor(a.length*.9)]+' max '+a[a.length-1]};
  function comp(sel){
    const T=OBS.filter(r=>sel.test(r.Location_code)&&r.Event_excluded!='Yes'&&r.Is_excluded!='Yes');
    const last={}; for(const r of T){ if(!last[r.Location_code]||+r.Survey_year>+last[r.Location_code]) last[r.Location_code]=r.Survey_year; }
    const ba={},n={}; let BA=0,N=0;
    for(const r of T){ if(r.Survey_year!=last[r.Location_code]||r.Tree_status!='L') continue; const d=parseFloat(r.DBH_cm); if(isNaN(d)) continue;
      const b=Math.PI*(d/200)**2; ba[r.Scientific_name]=(ba[r.Scientific_name]||0)+b; n[r.Scientific_name]=(n[r.Scientific_name]||0)+1; BA+=b; N++; }
    const P=Object.keys(last).length;
    return {plots:P, liveTrees:N, BAperHa:(BA/P).toFixed(1), stemsPerHa:(N/P).toFixed(1),
      top:Object.keys(ba).sort((a,b)=>ba[b]-ba[a]).map(k=>k+' BA '+(100*ba[k]/BA).toFixed(1)+'% stems '+n[k])};
  }
  const R=OBS.filter(r=>/^(OLYM\.1|LEWI)/.test(r.Location_code)&&r.Event_excluded!='Yes'); const hc={},dc={},moss={};
  for(const r of R){ const s=r.Scientific_name.split(' ').slice(0,2).join(' ');
    const h=parseFloat(r.Height_m), d=parseFloat(r.DBH_cm);
    if(r.Tree_status=='L'&&!isNaN(h)) (hc[s]=hc[s]||[]).push(h);
    if(r.Tree_status=='L'&&!isNaN(d)) (dc[s]=dc[s]||[]).push(d);
    if(r.Moss_abundance) moss[r.Moss_abundance]=(moss[r.Moss_abundance]||0)+1; }
  return {olym1:comp(/^OLYM\.1/), lewi:comp(/^LEWI/), olym3west:comp(/^OLYM\.3-(023|027|057)/),
    heights:Object.keys(hc).map(k=>k+' H '+q(hc[k])), dbh:Object.keys(dc).map(k=>k+' DBH '+q(dc[k])), trunkMossPct:moss,
    snagHeight:q(R.filter(r=>r.Tree_status=='S').map(r=>parseFloat(r.Height_m)).filter(x=>!isNaN(x)))};
}
nccnTrees();
