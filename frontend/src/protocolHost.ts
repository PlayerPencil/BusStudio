import {shallowRef} from 'vue'
import {send} from './bridge'
import bootstrap from './protocolRuntime.js?raw'

type Runner={frame:HTMLIFrameElement,token?:string,state:any,ready:boolean,config:any,queued:any[]}
const runners=new Map<string,Runner>()
export const deviceState=shallowRef<any>()
let active='',notice=(text:string)=>{}
function remove(id:string){
 runners.get(id)?.frame.remove()
 runners.delete(id)
 if(active===id)deviceState.value=undefined
}
function post(r:Runner,data:any){
 if(r.ready)r.frame.contentWindow?.postMessage(data,'*')
 else if(r.queued.length<32)r.queued.push(data)
}
export function protocolInit(m:any,notify:(s:string)=>void){
 active=m.profile?.id||'';notice=notify
 const live=new Set(m.profiles.filter((p:any)=>p.connected).map((p:any)=>p.id))
 for(const id of runners.keys())if(!live.has(id)||id===active&&m.sdkToken!==runners.get(id)?.token)remove(id)
 deviceState.value=undefined
 if(!m.profile?.sdk||!m.page?.protocol)return
 const old=runners.get(active)
 if(old){deviceState.value=old.state;return}
 const frame=document.createElement('iframe')
 frame.hidden=true;frame.sandbox.add('allow-scripts');frame.dataset.protocol='loading'
 const script=(s:string)=>'<script>'+s.replace(/<\/script/gi,'<\\/script')+'</script>'
 const config={connected:!!m.connected,preview:!!m.previewMode,readOnly:!!m.runtime||!m.profile.sdk.write,
  source:m.config.kind,config:m.config,options:m.profile.sdk.options||{},fixtures:m.previewFrames||[]}
 const r:Runner={frame,token:m.sdkToken,ready:false,state:undefined,config,queued:[]}
 runners.set(active,r)
 frame.srcdoc=`<!doctype html><meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">`+script(bootstrap)+script(m.page.protocol)
 document.body.appendChild(frame)
}
export function protocolEvent(m:any){
 const r=runners.get(m.id)
 if(!r||m.token!==r.token)return
 if(m.type==='sdkEnd'){remove(m.id);return}
 if(m.type==='sdkReply')post(r,{kind:'reply',req:m.req,ok:m.ok,error:m.error})
 else post(r,{kind:'tick',frames:m.frames.filter((f:any)=>f.dir==='RX')})
}
export function protocolCommand(id:string,action:string,args:any){
 const r=runners.get(id)
 if(id===active&&r?.token&&typeof action==='string')post(r,{kind:'command',action,args})
}
window.addEventListener('message',e=>{
 const m=e.data
 if(!m||m.channel!=='sdk-v1')return
 for(const [id,r] of runners){
  if(!e.source||r.frame.contentWindow!==e.source)continue
  if(m.kind==='boot'&&!r.ready){
   r.ready=true;post(r,{kind:'init',config:r.config})
   r.queued.splice(0).forEach(v=>post(r,v))
  }else if(m.kind==='ready')r.frame.dataset.protocol='ready'
  else if(m.kind==='error'){
   r.frame.dataset.protocol='error';notice('协议脚本错误 · '+String(m.message).slice(0,240))
  }else if(m.kind==='state'){
   r.state=m.value
   if(id===active)deviceState.value=r.state
  }else if(m.kind==='request'&&r.token&&Number.isSafeInteger(m.req)){
   const {req,op,rule,index,frames,summary}=m
   if(!['query','next','authorize','start','stop','discard'].includes(op))return
   if(id!==active&&op!=='query'&&op!=='discard'){
    post(r,{kind:'reply',req,ok:false,error:'设备已切换'});return
   }
   send('sdk',{id,token:r.token,req,op,rule,index,frames,summary})
  }
  return
 }
})
