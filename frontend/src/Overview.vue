<script setup lang="ts">
import {ref,computed} from 'vue'
import {Zap,CircleGauge,Thermometer,BatteryMedium,Layers,ChartColumn,Activity} from 'lucide-vue-next'
import Trend from './Trend.vue'
import DevicePage from './DevicePage.vue'
import {fmt,type Profile,type Sample} from './bridge'
const p=defineProps<{deviceState?:any,profile:Profile,values:(number|null)[],cells:number[],history:Sample[],tick:number,connected:boolean,source:string,last:string,recording:boolean}>()
const pages=import.meta.glob('./pages/*.vue',{eager:true,import:'default'}) as Record<string,import('vue').Component>

const custom=computed(()=>pages['./pages/'+p.profile.id+'.vue'])
const left=ref(0)
const shades=['var(--brand)','var(--blue)','var(--amber)','var(--brand)']
const icons=[Zap,CircleGauge,Thermometer,BatteryMedium]
function spark(i:number){
 const vals=p.history.slice(-40).map(s=>s.v[i]).filter((v):v is number=>v!=null)
 const lo=Math.min(...vals),hi=Math.max(...vals)
 return vals.map((v,k)=>k*76/(vals.length-1||1)+','+(20-16*(v-lo)/(hi-lo||1))).join(' ')
}
const stats=computed(()=>{
 const arr=p.cells
 const lo=Math.min(...arr), hi=Math.max(...arr)
 return {min:lo,max:hi,avg:arr.reduce((a,b)=>a+b,0)/arr.length,diff:hi-lo,base:lo-Math.max((hi-lo)*2,0.005)}
})
const series=computed(()=>{
 const all=p.tick&&p.history.slice(-600)||[]
 const nums=all.map(s=>s.v[left.value]).filter((v):v is number=>v!=null)
 return nums.length?[Math.min(...nums),Math.max(...nums),nums.reduce((a,b)=>a+b,0)/nums.length]:[null,null,null]
})
</script>
<template>
<DevicePage v-if="profile.page" v-bind="p"/><component v-else-if="custom" :is="custom" v-bind="p"/>
<div v-else class="dashboard">
 <div class="metrics" :style="{'--cols':Math.min(4,profile.signals.length)}">
  <button v-for="(s,i) in profile.signals" :title="s.name+' · 设为左轴'" class="metric surface" :class="{chosen:left===i}" @click="left=i">
   <div><component :is="icons[i%4]"/>{{s.name}}</div>
   <div class="measure"><b>{{fmt(values[i])}}</b> {{s.unit}}
   <svg v-if="i<12" viewBox="0 0 76 24"><polyline :points="spark(i)" fill="none" :stroke="shades[i%4]" stroke-width="2" stroke-linejoin="round"/></svg></div>
  </button>
 </div>
 <Trend :profile="profile" :history="history" :tick="tick" :left="left"/>
 <div class="lower">
  <section v-if="cells.length" class="surface cells">
   <div class="flex"><h3><ChartColumn/>单体电压</h3><span class="spacer"/><span class="summary">平均 {{stats.avg.toFixed(3)}} V　最大 {{stats.max.toFixed(3)}} V　最小 {{stats.min.toFixed(3)}} V　极差 {{stats.diff.toFixed(3)}} V</span></div>
   <div class="bars"><div v-for="(v,i) in cells" :style="{height:(v-stats.base)/(stats.max-stats.base)*90+'%'}" :title="'单体 '+(i+1)+'：'+v+' V'"><b>{{v.toFixed(3)}}</b><span>{{String(i+1).padStart(2,'0')}}</span></div></div>
  </section>
  <section v-else class="surface">
   <h3><Activity/>{{profile.signals[left]?.name}}统计 <small>最近 600 个显示样本</small></h3>
   <div class="stats"><div v-for="(x,i) in series">{{['最小值','最大值','平均值'][i]}}<b>{{fmt(x)}} {{profile.signals[left]?.unit}}</b></div></div>
  </section>
  <section class="surface system">
   <h3><Layers/>系统状态</h3>
   <div><b>通信通道</b><span><i class="dot" :class="{online:connected}"></i>{{connected?source:'未连接'}}</span></div>
   <div><b>采集记录</b><span><i class="dot" :class="{online:recording}"></i>{{recording?'记录中':'未记录'}}</span></div>
   <div><b>最近更新</b><span>{{last||'等待数据'}}</span></div>
  </section>
 </div>
</div>
</template>
<style scoped>
.dashboard{display:grid;grid-template-rows:auto minmax(254px,1fr) minmax(174px,31%);gap:var(--gap);height:100%}
.metrics{display:grid;grid-template-columns:repeat(var(--cols),minmax(0,1fr));padding:0;max-height:28vh;overflow:auto;gap:var(--gap)}
.metric{display:block;text-align:left;min-width:0;padding:clamp(11px,1.5vh,20px) clamp(14px,1.6vw,28px);overflow:hidden}
.metric div{display:flex;gap:9px;align-items:center;white-space:nowrap;font-size:14px;color:var(--muted);font-weight:500}
.metric .measure{font-size:15px;gap:7px;margin:8px 0 0}
.measure b{color:var(--ink);font-weight:600;font-size:clamp(23px,2.2vw,36px);line-height:1.12;letter-spacing:-.5px}
.measure svg{width:35%;min-width:0;margin-left:auto}
.metric div:first-child svg{color:var(--brand)}.metric:nth-child(2) div:first-child svg{color:var(--blue)}.metric:nth-child(3) div:first-child svg{color:var(--amber)}.chosen{border-color:color-mix(in srgb,var(--brand) 44%,var(--line))}
.system>div b{font-weight:400;color:var(--muted)}.system>div span{font-size:13px}.summary{color:var(--muted)}
.lower{display:grid;grid-template-columns:minmax(0,1.75fr) minmax(270px,1fr);gap:var(--gap)}
.cells,.system{display:flex;flex-direction:column}
.system .dot{margin-right:6px}.system h3{margin-bottom:8px}
.system>div{flex:1;display:flex;align-items:center;justify-content:space-between;gap:8px;border-top:1px solid var(--line);min-height:28px}
.system>div b{white-space:nowrap}
.summary{font-size:clamp(11px,.9vw,14px)}
.bars{display:flex;align-items:flex-end;gap:1.2%;flex:1;margin:28px 5px 16px;border-bottom:1px solid var(--line);background:repeating-linear-gradient(to top,transparent 0,transparent calc(33% - 1px),var(--line) 33%)}
.bars div{position:relative;flex:1;min-width:0;text-align:center;border-radius:4px 4px 0 0;background:linear-gradient(var(--brand),color-mix(in srgb,var(--brand) 54%,var(--panel)));font-size:clamp(9px,.75vw,12px)}
.bars b,.bars span{position:absolute;left:50%;transform:translateX(-50%)}
.bars b{bottom:calc(100% + 4px)}
.bars span{top:calc(100% + 4px)}
.stats{display:flex;height:80%;align-items:center;justify-content:space-around}
.stats b{display:block;font-size:19px;margin-top:6px}
@media(max-width:1150px){.metric .measure{margin-left:0}.summary{font-size:10px}.lower{grid-template-columns:minmax(0,1fr) 265px}.bars b{font-size:8px}}
@media(max-width:1030px){.lower{grid-template-columns:1fr}.lower .surface{min-height:168px}.dashboard{grid-template-rows:auto minmax(250px,1fr) auto;height:auto}.metric div{font-size:13px}.metric .measure{font-size:14px}.measure b{font-size:19px}}
</style>
