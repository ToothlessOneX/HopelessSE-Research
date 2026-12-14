// netn_trees.js (HopelessBiosphere, 2026-11-03) - deciduous forest composition from the NPS NETN forest monitoring data package 2006-2026
// (IRMA DataStore 2315861, public). Run in a browser tab on https://irma.nps.gov. Deciduous parks only (ACAD left out), no QA/QC visits,
// last visit per plot. Live trees (TreeStatusCode A*): basal area and stem share by species (TreesByEvent, file 761440); stand tree
// heights by crown class (StandTreeHeights, 761438); microplot shrub cover share by species, cover classes read as class midpoints
// (MicroplotShrubs, 761425). (saved tool)
function parse(t){const L=t.split(/\r?\n/).filter(x=>x.length);const h=L[0].split(',').map(s=>s.replace(/"/g,''));return L.slice(1).map(l=>{const v=[];let cur='',q=false;for(const ch of l){if(ch=='"'){q=!q;continue}if(ch==','&&!q){v.push(cur);cur='';continue}cur+=ch}v.push(cur);const o={};h.forEach((k,i)=>o[k]=v[i]);return o})}
async function netnTrees(){
  const g=async id=>(await (await fetch('/DataStore/DownloadFile/'+id+'?Reference=2315861')).text());
  const T=parse(await g(761440)).filter(r=>r.ParkUnit!='ACAD'&&r.IsQAQC!='TRUE');
  const last={}; for(const r of T){ if(!last[r.Plot_Name]||r.SampleYear>last[r.Plot_Name]) last[r.Plot_Name]=r.SampleYear; }
  const ba={},n={}; let BA=0,N=0;
  for(const r of T){ if(r.SampleYear!=last[r.Plot_Name]||!/^A/.test(r.TreeStatusCode)) continue; const d=parseFloat(r.DBHcm); if(isNaN(d)) continue;
    const b=Math.PI*(d/200)**2; ba[r.ScientificName]=(ba[r.ScientificName]||0)+b; n[r.ScientificName]=(n[r.ScientificName]||0)+1; BA+=b; N++; }
  const top=Object.keys(ba).sort((a,b)=>ba[b]-ba[a]).slice(0,25).map(k=>k+' BA '+(100*ba[k]/BA).toFixed(1)+'% stems '+(100*n[k]/N).toFixed(1)+'%');
  const H=parse(await g(761438)).filter(r=>r.ParkUnit!='ACAD'&&r.IsQAQC!='TRUE'); const hc={};
  for(const r of H){const v=parseFloat(r.Height); if(!isNaN(v)) (hc[r.CrownClassLabel]=hc[r.CrownClassLabel]||[]).push(v);}
  const hs=Object.keys(hc).map(k=>{const a=hc[k].sort((x,y)=>x-y); return k+' n'+a.length+' median '+a[a.length>>1]+' p10 '+a[Math.floor(a.length*.1)]+' p90 '+a[Math.floor(a.length*.9)]});
  const S=parse(await g(761425)).filter(r=>r.ParkUnit!='ACAD'&&r.IsQAQC!='TRUE'); const mid={'1':0.5,'2':3,'3':7.5,'4':17.5,'5':37.5,'6':62.5,'7':85,'8':97.5}; const sc={}; let st=0;
  for(const r of S){const v=mid[r.CoverClassCode]; if(v){sc[r.ScientificName]=(sc[r.ScientificName]||0)+v; st+=v;}}
  return {plots:Object.keys(last).length, trees:N, top, heights:hs, shrubs:Object.keys(sc).sort((a,b)=>sc[b]-sc[a]).slice(0,20).map(k=>k+' '+(100*sc[k]/st).toFixed(1)+'%')};
}
netnTrees();
