// commons_grid.js (HopelessBiosphere, 2026-11-03) - photo contact sheet for modelling references. Run in a browser tab on
// https://commons.wikimedia.org. For each search term it asks the Commons API for N image files (thumbnails W px wide) and replaces
// the page with a labelled grid, one row per term, so one screenshot shows real photos of every species to model. Maps, drawings,
// herbarium sheets and range maps are dropped by title (\bmap\b, herbar, illustration, drawing, distribution). (saved tool)
async function commonsGrid(terms, N=6, W=170){
  const api='/w/api.php?origin=*&format=json&action=query&generator=search&gsrnamespace=6&prop=imageinfo&iiprop=url&iiurlwidth='+W+'&gsrlimit='+(N*3)+'&gsrsearch=';
  const bad=/\bmap\b|herbar|illustration|drawing|distribution|\.svg|\.pdf|\.tif/i;
  let html='<div style="font:11px sans-serif;background:#fff">';
  for(const t of terms){
    const j=await (await fetch(api+encodeURIComponent(t))).json();
    const p=Object.values((j.query||{}).pages||{}).sort((a,b)=>a.index-b.index).filter(x=>x.imageinfo&&!bad.test(x.title)).slice(0,N);
    html+='<div style="display:flex;align-items:flex-start;gap:3px;margin:2px 0"><div style="width:90px">'+t+'</div>'+
      p.map(x=>'<img title="'+x.title.replace(/"/g,'')+'" style="height:'+Math.round(W*0.8)+'px" src="'+x.imageinfo[0].thumburl+'">').join('')+'</div>';
  }
  document.body.innerHTML=html+'</div>'; return terms.length;
}
// example: commonsGrid(['Picea sitchensis tree','Tsuga heterophylla tree']);
