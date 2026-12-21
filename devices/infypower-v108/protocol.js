// InfyPower V1.08. Classic 29-bit CAN, monitor F0, device type 0A.
// The order of the query rules in device.json is 04, 09, 0A, 0C.
function createProtocol(sdk){
 const nodes=new Map(),reads=[]
 let running=sdk.preview,scanning=false,cursor=0,round=0,next=0,busy=false,sending=false,writing=false,note='',last=-Infinity
 const pack=n=>n.toString(16).padStart(8,'0').toUpperCase()
 function state(n,now){
  const online=now-n.status<12000,fresh=online&&now-n.sample<12000
  return {...n,online,fresh,age:Math.floor((now-n.status)/1000),off:!!(n.flags&0x100),
    ready:fresh&&now-n.limits<60000&&n.maxV>=n.minV&&n.maxV>0&&n.maxA>0&&n.watts>0&&!(n.flags&0x7EBE3D)}
 }
 function expire(now){
  for(const n of nodes.values())if(n.deadline&&now>=n.deadline){
   n.deadline=0;n.result='应答超时，结果未知'
  }
 }
 function pending(){return [...nodes.values()].some(n=>n.deadline)}
 function publish(){
  const now=sdk.now();last=now;expire(now)
  sdk.publish({running,scanning,note,readOnly:sdk.readOnly,preview:sdk.preview,busy:busy||!!pending(),
    modules:[...nodes.values()].map(n=>state(n,now)).sort((a,b)=>a.address-b.address)})
 }
 function onFrame(f){
  const id=f.canId,a=id&255,cmd=(id>>>16)&63,err=id>>>26
  if(!running||!Number.isInteger(id)||id<0||id>0x1fffffff||!f.extended||f.remote||!/^([0-9a-f]{2}){8}$/i.test(f.hex)||
     (id&0x03C0FF00)!==0x0280F000||a>59||![4,9,10,12,28].includes(cmd))return
  const now=sdk.now();expire(now)
  let n=nodes.get(a)
  if(!n){
   if(cmd!==4||err)return
   n={address:a};nodes.set(a,n)
  }
  if(err){
   if(cmd===28&&n.deadline){n.result='模块拒绝 · 错误 '+err;n.deadline=0}
   return
  }
  const d=new DataView(Uint8Array.from(f.hex.match(/../g),s=>parseInt(s,16)).buffer)
  switch(cmd){
   case 4:
    if(now-n.status>=12000){n={address:a};nodes.set(a,n)}
    n.status=now;n.group=d.getUint8(2);n.temperature=d.getInt8(4);n.flags=d.getUint32(4)&0xffffff;break
   case 9:n.sample=now;n.voltage=d.getUint32(0)/1000;n.current=d.getUint32(4)/1000;break
   case 10:n.limits=now;n.maxV=d.getUint16(0);n.minV=d.getUint16(2);n.maxA=d.getUint16(4)/10;n.watts=d.getUint16(6)*10;break
   case 12:n.external=d.getUint16(0)/10;n.available=d.getUint16(2)/10;break
   case 28:
    if(!n.deadline)return
    n.deadline=0;n.setV=d.getUint32(0)/1000;n.setA=d.getUint32(4)/1000
    n.result=d.getUint32(0)===n.mv&&d.getUint32(4)===n.ma?'设定值已确认':'回报值有差异，请核对'
  }
 }
 function check(a,mv,ma){
  const n=nodes.get(a)
  if(!n||!state(n,sdk.now()).ready||!Number.isSafeInteger(mv)||!Number.isSafeInteger(ma)||mv<=0||ma<=0||
    mv<n.minV*1000||mv>n.maxV*1000||ma>Math.round(n.maxA*1000)||mv*ma>n.watts*1000000)
     throw Error('地址 '+a+' 状态或能力不满足要求')
  return n
 }
 async function set({addresses,mv,ma}){
  if(sdk.readOnly||!running||scanning||pending()||!Array.isArray(addresses)||!addresses.length||addresses.length>60||
     new Set(addresses).size!==addresses.length)throw Error('不可写入，请检查地址与轮询状态')
  const frames=addresses.map(a=>{
   check(a,mv,ma)
   return {id:0x029C00F0+(a<<8),extended:true,hex:pack(mv)+pack(ma)}
  })
  await sdk.authorize(frames,'模块地址 '+addresses.join('、')+'\n每台 '+mv/1000+' V，限流 '+ma/1000+' A。请核对型号、电流下限、母线与负载。')
  writing=true
  try{
   while(sending)await new Promise(resolve=>setTimeout(resolve,10))
   for(const a of addresses)check(a,mv,ma)
   for(const a of addresses)nodes.get(a).result='等待发送'
   for(const a of addresses){
    const n=check(a,mv,ma)
    Object.assign(n,{mv,ma,setA:null,setV:null,result:'等待应答',deadline:sdk.now()+1500})
    try{await sdk.next()}catch(e){n.result='未发送或结果未知';n.deadline=0;throw e}
   }
  }finally{
   writing=false
   for(const n of nodes.values())if(n.result==='等待发送')n.result='未发送'
   await sdk.discard()
  }
 }
 async function onCommand(action,args){
  if(busy||sdk.preview||!sdk.connected)return
  busy=true;publish()
  try{
   if(action==='start'&&!running){
    await sdk.start()
    nodes.clear();reads.length=0;cursor=round=0;running=scanning=true;note='扫描地址 0–59'
   }else if(action==='stop'&&running){
    await sdk.stop();running=scanning=false;nodes.clear();reads.length=0;note=''
   }else if(action==='set')await set(args)
  }catch(e){note=e.message}finally{busy=false;publish()}
 }
 function select(now){
  if(scanning&&cursor<60)return [0,cursor++]
  scanning=false
  if(!reads.length){
   const active=[...nodes.values()].filter(n=>state(n,now).online)
   if(!active.length){scanning=true;cursor=0;note='未发现模块，重新扫描';return}
   note='持续轮询中'
   const stride=Math.ceil(active.length/12)
   active.forEach((n,i)=>{
    reads.push([0,n.address],[1,n.address])
    if(i%stride===round%stride)reads.push([n.limits==null||now-n.limits>20000?2:3,n.address])
   })
   round++
  }
  return reads.shift()
 }
 async function onTick(now){
  if(now-last>=200||sdk.preview)publish()
  if(!running||sdk.preview||sending||writing||now<next)return
  const task=select(now)
  if(!task)return
  sending=true
  try{await sdk.query(...task)}
  catch(e){running=scanning=false;note=e.message;publish()}
  finally{sending=false;next=now+45}
 }
 return {onInit:publish,onFrame,onTick,onCommand}
}
