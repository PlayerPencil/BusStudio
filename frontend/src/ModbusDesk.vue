<script setup lang="ts">
import {ref,computed,watch,onMounted,onBeforeUnmount} from 'vue'
import {Play,Square,RefreshCw,ArrowLeft,ArrowRight,Save,Download} from 'lucide-vue-next'
import {send,type Frame} from './bridge'
const props=defineProps<{slave:boolean,connected:boolean,reply:any,bank:any,frames:Frame[]}>()
const jobs:Record<number,string>={1:'01 读线圈',2:'02 读离散输入',3:'03 读保持寄存器',4:'04 读输入寄存器',5:'05 写单线圈',6:'06 写单寄存器',15:'15 写多线圈',16:'16 写多寄存器'}
const sectors=['','线圈','离散输入','保持寄存器','输入寄存器']
const unit=ref(1),area=ref(3),addr=ref(0),count=ref(16),fn=ref(3),period=ref(1000),format=ref('uint16'),swap=ref(false)
const polling=ref(false),tx=ref(0),good=ref(0),bad=ref(0),stamp=ref(''),ms=ref(0),warn=ref(''),draft=ref(''),dirty=ref(false)
const values=ref<number[]>([]),waiting=ref(''),write=ref('0'),displayUnit=ref(1)
const mode=computed(()=>props.slave?area.value:fn.value)
const bits=computed(()=>[1,2,5,15].includes(mode.value))
const writing=computed(()=>!props.slave&&fn.value>4)
const limit=computed(()=>props.slave?128:bits.value?2000:125)
const valid=computed(()=>Number.isInteger(addr.value)&&addr.value>=0&&Number.isInteger(count.value)&&count.value>0&&count.value<=limit.value&&addr.value+count.value<=65536)
const locked=computed(()=>!!waiting.value||polling.value)
const ids=()=>({area:area.value,address:addr.value,count:count.value})
function requestBank(){
 if(props.slave&&valid.value)send('slave',ids())
}
let refresh=0,next=0,started=0,guard=0
function stop(){polling.value=false;clearTimeout(next)}
function reset(){stop();values.value=[];warn.value='';stamp.value='';dirty.value=false;draft.value='';requestBank()}
watch([mode,addr,count],reset)
watch(()=>props.connected,ok=>{if(!ok){stop();waiting.value='';clearTimeout(guard)}})
onMounted(()=>{if(props.slave){requestBank();refresh=window.setInterval(requestBank,400)}})
onBeforeUnmount(()=>{clearInterval(refresh);stop();clearTimeout(guard)})
watch(()=>props.bank,b=>{
 if(!props.slave||!b||b.address!==addr.value||b.area!==area.value||b.values.length!==count.value)return
 if(displayUnit.value!==b.unit){displayUnit.value=b.unit;unit.value=b.unit}
 values.value=b.values
 if(!dirty.value)draft.value=b.values.join(' ')
})
function parse(s:string){
 const a=s.trim().split(/[\s,，]+/).map(Number)
 if(!s.trim()||a.some(x=>!Number.isInteger(x)||x<0||x>(bits.value?1:65535)))throw Error(bits.value?'位值应为 0 或 1':'请输入 0–65535 或十六进制 0xFFFF')
 return a
}
function apply(){
 try{
  const v=parse(draft.value)
  if(!valid.value||v.length!==count.value)throw Error('请输入 '+count.value+' 个有效值')
  send('slave',{...ids(),values:v});dirty.value=false;warn.value=''
 }catch(e:any){warn.value=e.message}
}
function trigger(repeat=false){
 try{
  if(!props.connected||waiting.value)return
  const v=writing.value?parse(write.value):[]
  const n=writing.value?v.length:count.value
  const cap=writing.value?(fn.value<7?1:fn.value===15?1968:123):limit.value
  if(!Number.isInteger(unit.value)||unit.value<1||unit.value>247||!Number.isInteger(addr.value)||addr.value<0||!Number.isInteger(n)||n<1||n>cap||n+addr.value>65536)throw Error('站号、地址或数量超限，本功能最多 '+cap+' 项')
  if(repeat&&(writing.value||!Number.isInteger(period.value)||period.value<100||period.value>60000))throw Error('仅允许循环读取，间隔 100–60000 ms')
  if(writing.value&&!confirm('确认向站号 '+unit.value+' 写入？\n起始地址 '+addr.value+'，共 '+n+' 项\n'+v.slice(0,16).join(' ')+(n>16?' …':'')))return
  polling.value=repeat;waiting.value=crypto.randomUUID();started=performance.now();tx.value++;warn.value=''
  send('modbus',{unit:unit.value,function:fn.value,address:addr.value,count:n,values:v,request:waiting.value})
  guard=window.setTimeout(()=>{if(waiting.value){waiting.value='';bad.value++;stop();warn.value='请求未完成，请检查连接'}},65000)
 }catch(e:any){warn.value=e.message;stop()}
}
watch(()=>props.reply,r=>{
 if(!r?.request||r.request!==waiting.value)return
 clearTimeout(guard);waiting.value='';ms.value=Math.round(performance.now()-started)
 if(r.error){bad.value++;warn.value=r.error;values.value=[]}
 else{
  good.value++;stamp.value=new Date().toLocaleTimeString()
  const bytes=Uint8Array.from(r.hex.match(/../g)||[],(x:any)=>parseInt(x,16))
  if(!writing.value)values.value=Array.from({length:count.value},(_,i)=>bits.value?(bytes[i>>3]>>(i%8))&1:bytes[2*i]*256+bytes[2*i+1])
  else warn.value='已收到写应答 '+r.hex+'，可切换读功能码核对设备值。'
 }
 if(polling.value)next=window.setTimeout(()=>trigger(true),period.value)
})
const rows=computed(()=>{
 const a=values.value
 const wide=!bits.value&&['float32','uint32','int32'].includes(format.value)
 const list=[]
 for(let i=0;i<a.length;i+=wide?2:1){
  const x=a[i],y=a[i+1],d=new DataView(new ArrayBuffer(4))
  d.setUint16(0,wide&&swap.value?y:x);d.setUint16(2,swap.value?x:y)
  const value=bits.value?(x?'1 · ON':'0 · OFF'):wide&&y===undefined?'缺少低字':format.value==='float32'?Number(d.getFloat32(0).toPrecision(7)):format.value==='int32'?d.getInt32(0):format.value==='uint32'?d.getUint32(0):format.value==='int16'?d.getInt16(0):x
  list.push({address:addr.value+i,raw:a.slice(i,i+(wide?2:1)).map(v=>v.toString(16).padStart(4,'0').toUpperCase()).join(' '),value})
 }
 return list
})
function save(){
 const a=document.createElement('a');a.download='modbus-'+Date.now()+'.csv'
 a.href=URL.createObjectURL(new Blob(['\uFEFF协议地址,原始HEX,数值\r\n'+rows.value.map(r=>[r.address,r.raw,r.value].join(',')).join('\r\n')],{type:'text/csv'}))
 a.click();setTimeout(()=>URL.revokeObjectURL(a.href),30000)
}
</script>
<template>
<div class="rtu">
<section class="surface params">
 <h3>{{slave?'从机数据区':'请求配置'}}</h3>
 <label>站号（1–247）<div class="flex"><input type="number" v-model.number="unit" min="1" max="247" :disabled="locked||slave&&connected">
 <button v-if="slave" :disabled="connected||unit===displayUnit" @click="send('slave',{...ids(),unit})">应用</button></div></label>
 <small v-if="slave">生效站号 {{displayUnit}} · 断开串口后可修改</small>
 <label v-if="slave">存储区<select v-model.number="area"><option v-for="i in 4" :value="i">{{sectors[i]}}</option></select></label>
 <label v-else>功能码<select v-model.number="fn" :disabled="locked"><option v-for="(v,k) in jobs" :value="+k">{{v}}</option></select></label>
 <div class="pair"><label>起始地址<input v-model.number="addr" type="number" min="0" max="65535" :disabled="locked"></label>
 <label v-if="!writing">数量<input type="number" min="1" :max="limit" v-model.number="count" :disabled="locked"></label></div>
 <small>地址从 0 开始，支持 0–65535</small>
 <template v-if="slave">
 <div class="flex"><button :disabled="!valid||addr===0" @click="addr=Math.max(0,addr-count)"><ArrowLeft/>上一页</button><button :disabled="!valid||addr+count*2>65536" @click="addr+=count">下一页<ArrowRight/></button></div>
 <label>本页预置值 · 空格分隔<textarea v-model="draft" @input="dirty=true" rows="4"/></label>
 <button class="primary" :disabled="!dirty||!valid" @click="apply"><Save/>写入本地数据区</button>
 <button v-if="dirty" @click="dirty=false;requestBank()">放弃编辑</button>
 <small>从机打开串口即开始应答。预置值仅存于本次运行的内存中。</small>
 </template>
 <template v-else>
 <label v-if="writing">写入值 · 空格分隔<textarea rows="4" v-model="write" :disabled="locked"/></label>
 <label v-else>轮询间隔（ms）<input type="number" v-model.number="period" :disabled="locked" min="100" max="60000"></label>
 <button class="primary" :disabled="!connected||locked" @click="trigger(false)"><Play/>{{writing?'确认写入':'读取一次'}}</button>
 <button v-if="polling" @click="stop"><Square/>停止轮询</button>
 <button v-else-if="!writing" :disabled="!connected||locked" @click="trigger(true)"><RefreshCw/>开始轮询</button>
 <small v-if="!connected">先在上方配置并打开串口</small>
 </template>
 <p v-if="warn||!valid&&!writing">{{warn||'请核对起始地址与数量'}}</p>
</section>
<div class="right">
 <div class="surface metrics">
  <span v-for="(v,k) in (slave?{'请求':bank?.requests,'应答':bank?.replies,'CRC 错误':bank?.errors,'异常':bank?.exceptions,'广播':bank?.broadcasts}:{'请求':tx,'成功':good,'失败':bad,'往返时间':ms+' ms'})">{{k}}<strong>{{v??0}}</strong></span>
 </div>
 <section class="surface grid">
 <div class="flex"><h3>{{slave?sectors[area]:'读取结果'}}</h3><small>{{stamp}}</small><span class="spacer"/>
 <select v-if="!bits" v-model="format"><option v-for="f in ['uint16','int16','uint32','int32','float32']">{{f}}</option></select>
 <label class="flex" v-if="format.includes('32')&&!bits"><input type="checkbox" v-model="swap">交换字序</label>
 <button @click="save" :disabled="!rows.length"><Download/>CSV</button></div>
 <table><thead><tr><th>协议地址</th><th>原始值（HEX）</th><th>解析值</th></tr></thead>
 <tbody><tr v-for="row in rows" :key="row.address"><td>{{row.address}}</td><td>{{row.raw}}</td><td>{{row.value}}</td></tr></tbody></table>
 <div v-if="!rows.length" class="empty">{{slave?'等待本地数据区':'等待读取应答'}}</div></section>
 <section class="surface trace"><h3>RTU 报文 <small>含 CRC · 最新在前</small></h3>
 <div v-for="f in frames.slice(0,100)"><small>{{f.time}}</small><b :class="f.dir">{{f.dir}}</b><code>{{f.hex.match(/../g)?.join(' ')}}</code></div>
 <p v-if="!frames.length" class="empty">暂无收发记录</p></section>
</div></div>
</template>
<style scoped>
.rtu{display:grid;height:100%;grid-template-columns:clamp(245px,24%,330px) 1fr;gap:14px;min-height:495px}
.params,.right{display:flex;flex-direction:column;gap:15px;min-height:0;min-width:0}.params,.grid,.trace{overflow:auto}
.params label{display:grid;gap:6px;color:var(--muted);font-size:13px;min-width:0}.params input,.params select,.params textarea{width:100%;color:var(--ink);min-width:0}.params p{color:var(--red);font-size:13px}
.pair{display:grid;grid-template-columns:1fr 1fr;gap:10px}.metrics{display:flex;justify-content:space-around;gap:12px;font-size:13px;color:var(--muted)}strong{display:block;font:600 22px 'Segoe UI';color:var(--ink)}
.grid{flex:1}.grid table{margin-top:12px}.grid td{padding:9px 14px;font-family:Consolas,monospace}
.trace{height:26%;min-height:106px}.trace div{display:flex;gap:12px;padding:5px 0;align-items:baseline}.trace code{overflow-wrap:anywhere;color:var(--ink)}
.RX{color:var(--brand)}.TX{color:var(--blue)}.empty{text-align:center;padding:16px;color:var(--muted)}
</style>