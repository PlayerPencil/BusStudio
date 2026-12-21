// Inspect the exact window captured by the front end, excluding absent readings.
self.onmessage=({data})=>{
  const a:Float64Array=data.pairs
  let lo=Infinity,hi=-Infinity,avg=0,rms=0,n=0
  const csv=['时间 (UTC),数值']
  for(let i=0;i<a.length;i+=2){
    const x=a[i+1]
    if(Number.isFinite(x)){
      ++n;lo=Math.min(lo,x);hi=Math.max(hi,x)
      avg=avg*((n-1)/n)+x/n
      rms=Math.hypot(rms*Math.sqrt((n-1)/n),x/Math.sqrt(n))
    }
    if(data.exporting)csv.push(new Date(a[i]).toISOString()+','+(Number.isFinite(x)?x:''))
  }
  self.postMessage({request:data.request,stats:n?[lo,hi,avg,rms]:[],n,total:a.length/2,
    file:data.exporting?new Blob(['\uFEFF'+csv.join('\r\n')],{type:'text/csv;charset=utf-8'}):null})
}
export {}
