(() => {
  const {ref,computed,shallowRef}=Vue
  Vue.createApp({
    setup(){
      const unit=ref('℃'), field=ref('temp'), connected=ref(false), stamp=ref(''), source=ref('')
      const temp=ref(null),rh=ref(null),dew=ref(null)
      const history=shallowRef([]), frozen=shallowRef(null), cursor=ref(null)
      const names={temp:'温度',rh:'湿度',dew:'露点'}
      const clamp=n=>Math.min(100,Math.max(0,n))
      const convert=n=>unit.value==='℃'?n:n*1.8+32
      const format=(v,thermal=true)=>Number.isFinite(v)?(thermal?convert(v):v).toFixed(1):'—'
      const suffix=computed(()=>field.value==='rh'?'%':unit.value)
      const samples=computed(()=>frozen.value||history.value)
      const chart=computed(()=>{
        const values=samples.value.map(p=>p[field.value])
        const valid=values.filter(Number.isFinite)
        const min=Math.min(...valid),max=Math.max(...valid)
        const pad=valid.length?Math.max(0.5,(max-min)*0.15):0
        const high=valid.length?max+pad:1,span=valid.length?max-min+2*pad:1
        let pen=false,path=''
        values.forEach((v,i)=>{
          if(v==null){pen=false;return}
          const x=1000*i/Math.max(1,values.length-1),y=(high-v)*100/span
          path+=(pen?'L':'M')+x+' '+y+'h1'
          pen=true
        })
        return {count:valid.length,high,span,path,stats:valid.length?[min,valid.reduce((a,b)=>a+b,0)/valid.length,max]:[null,null,null]}
      })
      function hover(event){
        const r=event.currentTarget.getBoundingClientRect()
        cursor.value=clamp((event.clientX-r.left)/r.width*100)
      }
      const point=computed(()=>{
        const n=samples.value.length-1
        if(cursor.value==null||n<0)return null
        const i=Math.round(n*cursor.value/100)
        return {...samples.value[i],x:100*i/Math.max(1,n)}
      })
      BusStudio.subscribe(s=>{
        connected.value=!!s.connected
        source.value=s.source
        stamp.value=connected.value?s.time:''
        const t=s.values?.temp,h=s.values?.rh
        temp.value=connected.value&&Number.isFinite(t)?t:null
        rh.value=connected.value&&Number.isFinite(h)&&h>=0&&h<=100?h:null
        dew.value=null
        if(temp.value!=null&&t>=-45&&t<=60&&rh.value>0){
          const a=Math.log(h/100)+17.62*t/(243.12+t)
          dew.value=243.12*a/(17.62-a)
        }
        if(!connected.value){history.value=[];frozen.value=null;return}
        const prev=history.value.at(-1)
        if(prev&&prev.stamp===stamp.value&&prev.temp===temp.value&&prev.rh===rh.value)return
        history.value=[...history.value.slice(-299),{temp:temp.value,rh:rh.value,dew:dew.value,stamp:stamp.value}]
      })
      return {temp,rh,dew,unit,field,connected,source,stamp,history,frozen,cursor,names,clamp,convert,format,suffix,samples,chart,hover,point}
    }
  }).mount('#climate')
})()
