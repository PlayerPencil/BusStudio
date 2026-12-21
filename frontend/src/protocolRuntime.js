// Executes only inside the isolated protocol frame. No native session token enters this realm.
;(()=>{
 let plugin,seq=0,booted=false
 const pending=new Map()
 const emit=(kind,data={})=>parent.postMessage({...data,kind,channel:'sdk-v1'},'*')
 const fail=err=>emit('error',{message:String(err?.message||err)})
 window.addEventListener('error',e=>fail(e.message))
 window.addEventListener('unhandledrejection',e=>fail(e.reason))
 function invoke(method,...args){
   try{Promise.resolve(plugin?.[method]?.(...args)).catch(fail)}catch(err){fail(err)}
 }
 window.addEventListener('message',e=>{
  if(e.source!==parent)return
  const m=e.data
  if(m.kind==='init'&&!booted){
   booted=true
   const {fixtures,...meta}=m.config
   function request(op,args={}){
    if(!meta.connected||meta.preview)return Promise.reject(Error('预览或未连接'))
    if(pending.size>=8)return Promise.reject(Error('请求过多'))
    return new Promise((resolve,reject)=>{
     const req=++seq
     pending.set(req,{resolve,reject});emit('request',{op,req,...args})
    })
   }
   const sdk=Object.freeze({...meta,now:()=>performance.now(),publish:value=>emit('state',{value}),
    start:()=>request('start'),stop:()=>request('stop'),query:(rule,index=0)=>request('query',{rule,index}),
    authorize:(frames,summary)=>request('authorize',{frames,summary}),next:()=>request('next'),discard:()=>request('discard')})
   plugin=createProtocol(sdk)
   if(!plugin||typeof plugin!=='object')throw Error('createProtocol 必须返回回调对象')
   invoke('onInit')
   if(meta.preview){for(const f of fixtures)invoke('onFrame',f);invoke('onTick',sdk.now())}
   emit('ready')
  }else if(m.kind==='reply'){
   const wait=pending.get(m.req);if(!wait)return
   pending.delete(m.req);if(m.ok)wait.resolve();else wait.reject(Error(m.error))
  }else if(m.kind==='tick'){
   for(const f of m.frames)invoke('onFrame',f)
   invoke('onTick',performance.now())
  }else if(m.kind==='command')invoke('onCommand',m.action,m.args)
 })
 window.addEventListener('load',()=>emit('boot'))
})()
