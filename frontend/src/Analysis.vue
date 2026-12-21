<script setup lang="ts">
import {ref,onUnmounted,onMounted,watch} from 'vue'
import {Download,RefreshCw} from 'lucide-vue-next'
import {fmt,time,type Profile,type Sample} from './bridge'
const props=defineProps<{profile:Profile,history:Sample[],runtime:boolean}>()
const signal=ref(0),duration=ref(60),stats=ref<number[]>([]),note=ref(''),busy=ref(false),windowLabel=ref('')
const worker=new Worker(new URL('./analysis.worker.ts',import.meta.url),{type:'module'})
let request=0
worker.onerror=()=>{note.value='无法加载统计模块';busy.value=false}
worker.onmessage=({data})=>{
 if(data.request!==request)return
 stats.value=data.stats
 note.value='有效样本 '+data.n+' / '+data.total
 busy.value=false
 if(data.file){
  const link=document.createElement('a')
  const url=URL.createObjectURL(data.file)
  link.href=url;link.download='BusStudio-'+props.profile.signals[signal.value].name.replace(/[^\w\u4E00-\u9FA5.-]/g,'_')+'-'+Date.now()+'.csv'
  link.click();setTimeout(()=>URL.revokeObjectURL(url),60000)
 }
}
function calc(exporting=false){
 const all=props.history
 const end=all.at(-1)?.t??0
 const start=duration.value?end-duration.value*1000:0
 let first=all.length
 while(first>0&&all[first-1].t>=start)first--
 const pairs=new Float64Array((all.length-first)*2)
 for(let i=first,k=0;i<all.length;i++){
  pairs[k++]=all[i].t;pairs[k++]=all[i].v[signal.value]??NaN
 }
 windowLabel.value=pairs.length?time(pairs[0])+' – '+time(end):'等待数据'
 busy.value=true
 worker.postMessage({request:++request,pairs,exporting},[pairs.buffer])
}
let timer=0
watch([signal,duration],()=>calc())
onMounted(()=>{calc();timer=window.setInterval(()=>{if(!busy.value)calc()},1000)})
onUnmounted(()=>{clearInterval(timer);worker.terminate()})
</script>
<template>
<div class="analysis">
 <div class="flex">
  <strong>区间统计</strong>
  <select aria-label="统计信号" v-model="signal"><option v-for="(s,i) in profile.signals" :value="i">{{s.name}} {{s.unit}}</option></select>
  <select aria-label="统计区间" v-model="duration"><option v-for="m in [1,5,15,60,0]" :value="m*60">{{m?'最近 '+m+' 分钟':'全部缓存'}}</option></select>
  <span class="spacer"/><button title="刷新" :disabled="busy" @click="calc()"><RefreshCw/></button>
  <button v-if="!runtime" :disabled="busy||!history.length" @click="calc(true)"><Download/>导出当前信号 CSV</button>
 </div>
 <div class="measures"><div v-for="(s,i) in ['最小值','最大值','平均值','均方根']"><small>{{s}}</small><b>{{fmt(stats[i],6)}}</b></div></div>
 <small>{{windowLabel}}　{{note}}　仅统计当前页面会话的显示样本，每秒刷新，缺失值不参与运算。</small>
</div>
</template>
<style scoped>
.analysis{margin:16px 0}.flex{flex-wrap:wrap}.measures{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;background:var(--bg);padding:14px;margin:12px 0;border-radius:8px}b{display:block;margin-top:4px;font-size:19px}.analysis select{max-width:240px}
</style>
