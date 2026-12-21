<script setup lang="ts">
import {computed,ref,shallowRef} from 'vue'
import {Activity,Pause,Play} from 'lucide-vue-next'
import {fmt,time,type Profile,type Sample} from './bridge'
const props=defineProps<{profile:Profile,history:Sample[],tick:number,left:number}>()
const mins=ref(5), frozen=shallowRef<Sample[]|null>(null), cursor=ref<number|null>(null)
const right=ref(1)
const indices=computed(()=>[props.left,right.value===props.left?0:right.value].filter((i,k)=>props.profile.signals[i]&&(!k||i!==props.left)))
const plot=computed(()=>{
  const all=frozen.value||(props.tick ? props.history : [])
  const end=all.at(-1)?.t??Date.now()
  const start=end-mins.value*60000
  let first=all.length
  while(first>0&&all[first-1].t>=start) first--
  const samples=all.slice(first)
  const span=Math.max(1,end-(samples[0]?.t??end))
  const t0=samples[0]?.t??start
  const lines=indices.value.map((i,axis)=>{
    let max=-Infinity,min=Infinity
    const chunks:string[]=[]
    const bucket=Math.max(1,Math.ceil(samples.length/700))
    const points:number[]=[]
    for(let a=0;a<samples.length;a+=bucket){
      let lo=Infinity,hi=-Infinity,l=a,h=a
      for(let j=a;j<Math.min(samples.length,a+bucket);j++){
        const v=samples[j].v[i]
        if(v==null) continue
        if(v<lo){lo=v;l=j}
        if(v>hi){hi=v;h=j}
      }
      if(lo===Infinity){points.push(-1);continue}
      min=Math.min(min,lo);max=Math.max(max,hi)
      points.push(Math.min(l,h))
      if(l!==h)points.push(Math.max(l,h))
    }
    if(!Number.isFinite(min)){min=0;max=1}
    const pad=Math.max((max-min)*0.32,Math.abs(max)*0.002,0.001)
    // Separate coincident traces while keeping independent labelled scales.
    const range=(max-min+2*pad)
    min-=pad+(indices.value.length>1&&axis===0?range*.5:0)
    max+=pad+(axis===1?range*.5:0)
    const y=(v:number)=>(max-v)/(max-min)*100
    let pen=false
    for(const j of points){
      if(j<0){pen=false;continue}
      chunks.push((pen?'L':'M')+((samples[j].t-t0)/span*1000).toFixed(1)+' '+y(samples[j].v[i]!).toFixed(2))
      pen=true
    }
    return {i,y,s:props.profile.signals[i],path:chunks.join(''),ticks:Array.from({length:7},(_,k)=>fmt(max-(max-min)*k/6,max-min<.1?4:2))}
  })
  return {lines,samples,span,t0,ticks:Array.from({length:7},(_,k)=>{const t=t0+span*k/6;return span<6500?time(t).slice(3)+'.'+String(Math.floor(t%1000)).padStart(3,'0'):time(t)})}
})
const hovered=computed(()=>{
  if(cursor.value==null||!plot.value.samples.length)return null
  const {span,t0,samples}=plot.value
  const t=t0+cursor.value*span
  let a=0,b=samples.length-1
  while(a<b){let m=(a+b)>>1;if(samples[m].t<t)a=m+1;else b=m}
  return {x:(samples[a].t-t0)/span*100,...samples[a]}
})
function hover(e:MouseEvent){
  const r=(e.currentTarget as HTMLElement).getBoundingClientRect()
  cursor.value=(e.clientX-r.left)/r.width
}
</script>
<template>
<section class="trend surface">
 <div class="flex">
  <h3><Activity/>实时趋势</h3><span class="spacer"/>
  <button class="flat" :title="frozen?'继续显示':'冻结曲线，采集继续'" @click="frozen=frozen?null:history.slice()"><Play v-if="frozen"/><Pause v-else/></button>
  <div class="group"><button v-for="m in [1,5,15,60]" :class="{on:mins===m}" @click="mins=m">{{m===60?'1 小时':m+' 分钟'}}</button></div>
 </div>
 <div class="plot" @mousemove="hover" @mouseleave="cursor=null">
  <div v-for="(_,k) in plot.ticks" class="gridline" :style="{top:k*100/6+'%'}"></div>
  <div v-for="(t,k) in plot.ticks" class="gridline vertical" :style="{left:k*100/6+'%'}"><span>{{t}}</span></div>
  <template v-for="(line,k) in plot.lines">
   <div class="axis" :class="{second:k}"><span class="axislabel">{{line.s.unit||line.s.name}}</span><span v-for="v in line.ticks">{{v}}</span></div>
   <svg viewBox="0 0 1000 100" preserveAspectRatio="none"><path :d="line.path" fill="none" :stroke="k?'var(--blue)':'var(--brand)'" stroke-width="2" vector-effect="non-scaling-stroke"/></svg>
  </template>
  <div v-if="!plot.samples.length" class="empty">等待数据</div>
  <div v-if="hovered" class="cross" :style="{left:hovered.x+'%'}">
    <template v-for="(line,k) in plot.lines"><i v-if="hovered.v[line.i]!=null" :style="{top:line.y(hovered.v[line.i]! )+'%',background:k?'var(--blue)':'var(--brand)'}"></i></template>
    <div class="tip" :class="{flip:hovered.x>65}">{{time(hovered.t)}}<div v-for="(line,k) in plot.lines"><span :style="{color:k?'var(--blue)':'var(--brand)'}">■ </span>{{line.s.name}}　<b>{{fmt(hovered.v[line.i])}} {{line.s.unit}}</b></div></div>
  </div>
 </div>
 <div class="legends">
  <label v-for="(line,k) in plot.lines"><i :style="{background:k?'var(--blue)':'var(--brand)'}"></i>
  <select v-if="k" :value="line.i" @change="right=Number(($event.target as HTMLSelectElement).value)"><option v-for="(s,i) in profile.signals" :value="i" :disabled="i===left">{{s.name}}（右轴 {{s.unit}}）</option></select>
  <span v-else>{{line.s.name}}（左轴 {{line.s.unit}}）</span></label>
 </div>
</section>
</template>
<style scoped>
.trend{display:flex;flex-direction:column;min-height:254px}
.plot{margin:34px 64px 30px;position:relative;flex:1;cursor:crosshair;font-size:12px;font-variant-numeric:tabular-nums}
.gridline{color:var(--muted);position:absolute;border-top:1px solid var(--line);width:100%}
.vertical{height:100%;width:0;border-top:none;border-left:1px dashed color-mix(in srgb,var(--line) 70%,transparent)}
.vertical span{position:absolute;bottom:-22px;transform:translateX(-50%);white-space:nowrap}
.plot svg{position:absolute;width:100%;height:100%;overflow:visible}
.axis{color:var(--muted);position:absolute;top:-8px;bottom:-8px;right:calc(100% + 8px);display:flex;flex-direction:column;justify-content:space-between;text-align:right;line-height:16px}
.second{left:calc(100% + 8px);right:auto;text-align:left}
.axislabel{position:absolute;bottom:calc(100% + 5px);width:100%;font-weight:bold}
.cross{position:absolute;height:100%;border-left:1px dashed var(--muted);pointer-events:none}
.cross i{position:absolute;width:12px;height:12px;transform:translate(-55%,-50%);border:2px solid var(--panel);border-radius:50%}
.tip{position:absolute;top:-12px;left:14px;white-space:nowrap;background:var(--panel);border:1px solid var(--line);border-radius:8px;padding:8px 12px;box-shadow:0 4px 12px #0002;line-height:1.65}
.flip{right:14px;left:auto}
.legends,.legends label{display:flex;align-items:center;justify-content:center;gap:24px;font-size:13px}
.legends label{gap:10px}
.legends i{width:26px;height:3px}
.legends select{border:none;background:transparent;padding:2px;max-width:260px}
.empty{display:grid;place-items:center;height:100%;color:var(--muted)}
</style>
