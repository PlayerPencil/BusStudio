function createProtocol(sdk){
 let running=false,value=null,next=0,pending=false
 const report=message=>sdk.publish({value,running,message,preview:sdk.preview})
 return {
  onInit(){report('')},
  onFrame(frame){
   if(/^[0-9a-f]{4}$/i.test(frame.hex)){value=parseInt(frame.hex,16);report('收到计数值')}
  },
  async onCommand(action){
   if(action!=='start'&&action!=='stop')return
   try{await sdk[action]();running=action==='start';report(running?'每秒查询一次':'已停止')}
   catch(e){report(e.message)}
  },
  async onTick(now){
   if(!running||pending||now<next)return
   pending=true;next=now+1000
   try{await sdk.query(0)}catch(e){running=false;report(e.message)}finally{pending=false}
  }
 }
}