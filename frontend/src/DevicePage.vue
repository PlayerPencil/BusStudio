<script setup lang="ts">
import {computed,ref,onMounted,onUnmounted,watch} from 'vue'
import {send} from './bridge'
import VueSource from 'vue/dist/vue.global.prod.js?raw'
const p=defineProps<{infy?:any,profile:any,values:(number|null)[],cells:number[],connected:boolean,last:string}>()
const frame=ref<HTMLIFrameElement>()
const error=ref('')
const csp="default-src 'none'; script-src 'unsafe-inline' 'unsafe-eval'; style-src 'unsafe-inline'; img-src data: blob:; font-src data:; connect-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'"
const bootstrap=`
const handlers=new Set();let latest;
window.BusStudio=Object.freeze({infy(action,args={}){parent.postMessage({kind:"bus:infy",action,args},"*")},subscribe(fn){handlers.add(fn);if(latest)fn(latest);return ()=>handlers.delete(fn)}});
addEventListener("message",event=>{
 if(event.source!==parent||event.data?.kind!=="bus:sample")return;
 latest=event.data;
 document.documentElement.dataset.theme=latest.theme;
 document.documentElement.style.colorScheme=latest.theme;
 for(const [key,value] of Object.entries(latest.colors))document.documentElement.style.setProperty(key,value);
 handlers.forEach(fn=>fn(latest));
});
addEventListener("error",event=>parent.postMessage({kind:"bus:error",text:event.message},"*"));
addEventListener("unhandledrejection",event=>parent.postMessage({kind:"bus:error",text:String(event.reason)},"*"));
`
const inline=(s:string)=>'<scr'+'ipt>'+s.replace(/<\/script/gi,'<\\/script')+'</scr'+'ipt>'
const source=computed(()=>{
 const {html,css,js}=p.profile.page
 return '<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="'+csp+'">'+
 '<style>*{box-sizing:border-box}body{margin:0;font:14px "Microsoft YaHei UI",sans-serif;color:var(--ink);background:var(--bg)}'+css+'</style>'+
 inline(bootstrap)+inline(VueSource)+'</head><body>'+html+inline(js)+'</body></html>'
})
function push(){
 const root=document.documentElement,style=getComputedStyle(root)
 const colors=Object.fromEntries(['panel','bg','line','ink','muted','brand','blue','amber','red','soft','green'].map(x=>['--'+x,style.getPropertyValue('--'+x)]))
 const values=Object.fromEntries(p.profile.signals.map((s:any,i:number)=>[s.id,p.values[i]??null]))
 frame.value?.contentWindow?.postMessage({kind:'bus:sample',infy:p.infy,theme:root.classList.contains('dark')?'dark':'light',connected:p.connected,values,colors,cells:[...p.cells],source:p.profile.sourceKind,time:p.last},'*')
}
const changes=new MutationObserver(push)
function feedback(e:MessageEvent){
 if(e.source===frame.value?.contentWindow&&e.data?.kind==='bus:infy'&&p.profile.driver==='infypower-v108'&&p.connected&&p.infy?.token){
   const {action,args}=e.data
   if(!['start','stop','set'].includes(action))return
   if(action==='set'&&(!Array.isArray(args?.addresses)||args.addresses.length>60||!args.addresses.every(Number.isInteger)||!Number.isInteger(args.mv)||!Number.isInteger(args.ma)))return
   send('infy',{action,id:p.profile.id,token:p.infy.token,...(action==='set'?{addresses:args.addresses,mv:args.mv,ma:args.ma}:{})})
 }
 if(e.source===frame.value?.contentWindow&&e.data?.kind==='bus:error')error.value=String(e.data.text).slice(0,200)
}
onMounted(()=>{changes.observe(document.documentElement,{attributes:true,attributeFilter:['class']});window.addEventListener('message',feedback)})
onUnmounted(()=>{changes.disconnect();window.removeEventListener('message',feedback)})
watch(()=>[p.values,p.connected,p.last,p.infy],push)
</script>
<template><div class="device-frame"><p v-if="error">页面脚本错误 · {{error}}</p>
<iframe title="设备页面" ref="frame" sandbox="allow-scripts" referrerpolicy="no-referrer" :srcdoc="source" @load="push"/></div></template>
<style scoped>.device-frame{height:100%;display:flex;flex-direction:column}iframe{width:100%;flex:1;border:none}p{color:var(--red)}</style>
