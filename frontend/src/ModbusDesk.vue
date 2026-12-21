<script setup lang="ts">
import {ref,computed,watch,onMounted,onBeforeUnmount,nextTick} from 'vue'
import {Play,Square,RefreshCw,ChevronLeft,ChevronRight,Pencil,Download,Activity,X,ChevronDown,ChevronUp} from 'lucide-vue-next'
import {send,type Frame} from './bridge'
const props=defineProps<{slave:boolean,connected:boolean,reply:any,bank:any,frames:Frame[]}>()
const sectors=['','线圈','离散输入','保持寄存器','输入寄存器']
const area=ref(3),unit=ref(1),actual=ref(1),addr=ref(0),count=ref(100),period=ref(1000)
const format=ref('无符号 16 位'),swap=ref(false),cols=ref(10),trace=ref(false)
const values=ref<number[]>([]),selected=ref(0),warn=ref(''),stamp=ref('')
const polling=ref(false),tx=ref(0),good=ref(0),bad=ref(0),ms=ref(0),waiting=ref('')
const bits=computed(()=>area.value<=2),editable=computed(()=>props.slave||area.value===1||area.value===3)
const wide=computed(()=>!bits.value&&format.value.includes('32')),step=computed(()=>wide.value?2:1)
const limit=computed(()=>props.slave?256:bits.value?2000:125)
const integer=(v:number,min:number,max:number)=>Number.isInteger(v)&&v>=min&&v<=max
const valid=computed(()=>integer(addr.value,0,65535)&&integer(count.value,1,limit.value)&&addr.value+count.value<=65536)
const locked=computed(()=>!!waiting.value||polling.value)
const def=()=>({area:area.value,address:addr.value,count:count.value})
const pad=(n:number)=>String(n).padStart(5,'0')
const hex=(n:number)=>n.toString(16).toUpperCase().padStart(4,'0')
function move(event:KeyboardEvent){
 const delta:Record<string,number>={ArrowUp:-columns.value,ArrowDown:columns.value,ArrowLeft:-1,ArrowRight:1}
 if(!(event.key in delta))return
 event.preventDefault()
 const index=selected.value+delta[event.key]
 if(index>=0&&index<rows.value.length)(event.currentTarget as HTMLElement).querySelectorAll('td')[index]?.focus()
}
const editor=ref<HTMLDialogElement>(),draft=ref(''),error=ref(''),start=ref(0)
let refresh=0,next=0,started=0,guard=0,pendingWrite=false
function stop(){polling.value=false;clearTimeout(next)}
function requestBank(){
 if(props.slave&&valid.value)send('slave',def())
}
function reset(){
 stop();values.value=[];selected.value=0;warn.value=stamp.value='';requestBank()
}
watch([area,addr,count],reset)
watch(unit,()=>{if(!props.slave)reset()})
watch(wide,()=>selected.value=0)
watch(valid,ok=>{if(!ok)selected.value=0})
watch(()=>props.connected,()=>{stop();waiting.value='';clearTimeout(guard);editor.value?.close();reset()})
onMounted(()=>{if(props.slave){requestBank();refresh=window.setInterval(requestBank,400)}})
onBeforeUnmount(()=>{clearInterval(refresh);stop();clearTimeout(guard)})
watch(()=>props.bank,b=>{
 if(!props.slave||!b)return
 if(actual.value!==b.unit){actual.value=b.unit;unit.value=b.unit}
 if(b.address===addr.value&&b.area===area.value&&b.values.length===count.value)values.value=b.values
})
function query(repeat=false,data?:number[]){
 if(!props.connected||waiting.value)return
 if(!valid.value||!integer(unit.value,1,247)||repeat&&!integer(period.value,100,60000)){
  stop();warn.value='请检查站号、地址、数量和周期（100–60000 ms）';return
 }
 pendingWrite=!!data
 const fn=data?(bits.value?data.length===1?5:15:data.length===1?6:16):area.value
 polling.value=repeat;waiting.value=crypto.randomUUID();started=performance.now();tx.value++;warn.value=''
 send('modbus',{unit:unit.value,function:fn,address:data?start.value:addr.value,count:data?.length??count.value,values:data||[],request:waiting.value})
 guard=window.setTimeout(()=>{if(waiting.value){waiting.value='';bad.value++;stop();warn.value='请求超时，请检查连接'}},65000)
}
watch(()=>props.reply,r=>{
 if(!r?.request||r.request!==waiting.value)return
 clearTimeout(guard);waiting.value='';ms.value=Math.round(performance.now()-started)
 if(r.error){bad.value++;warn.value=r.error;values.value=[]}
 else{
  good.value++;stamp.value=new Date().toLocaleTimeString()
  if(pendingWrite){query();return}
  const bytes=Uint8Array.from(r.hex.match(/../g)||[],(x:any)=>parseInt(x,16))
  values.value=Array.from({length:count.value},(_,i)=>bits.value?(bytes[i>>3]>>(i%8))&1:bytes[2*i]*256+bytes[2*i+1])
 }
 if(polling.value)next=window.setTimeout(()=>query(true),period.value)
})
const rows=computed(()=>{
 const a=values.value,list=[]
 for(let i=0;valid.value&&i<count.value;i+=step.value){
  const x=a[i],y=a[i+1],d=new DataView(new ArrayBuffer(4))
  d.setUint16(0,wide.value&&swap.value?y:x);d.setUint16(2,swap.value?x:y)
  const value=x===undefined?'—':bits.value?(x?'ON':'OFF'):wide.value&&y===undefined?'—':
    format.value==='浮点 32 位'?Number(d.getFloat32(0).toPrecision(7)):format.value==='有符号 32 位'?d.getInt32(0):
    wide.value?d.getUint32(0):format.value==='有符号 16 位'?d.getInt16(0):format.value==='十六进制'?hex(x):
    format.value==='二进制'?x.toString(2).padStart(16,'0'):x
  list.push({address:addr.value+i,raw:a.slice(i,i+step.value).map(hex).join(' '),value})
 }
 return list
})
const columns=computed(()=>!bits.value&&(wide.value||format.value==='二进制')?Math.min(cols.value,5):cols.value)
const lines=computed(()=>Array.from({length:Math.ceil(rows.value.length/columns.value)},(_,i)=>rows.value.slice(i*columns.value,(i+1)*columns.value)))
const cell=computed(()=>rows.value[selected.value])
const canEdit=computed(()=>editable.value&&valid.value&&!waiting.value&&(props.slave||props.connected&&integer(unit.value,1,247)))
function edit(index:number,batch=false){
 if(!canEdit.value)return
 stop();selected.value=index;start.value=rows.value[index].address;error.value=''
 const offset=start.value-addr.value
 draft.value=values.value.slice(offset,offset+(batch?Math.min(16,count.value-offset):step.value)).join(' ')
 editor.value?.showModal();nextTick(()=>editor.value?.querySelector('textarea')?.select())
}
function apply(){
 const a=draft.value.trim().split(/[\s,，]+/).map(Number)
 const cap=props.slave?256:bits.value?1968:123
 if(!integer(start.value,addr.value,addr.value+count.value-1)||!draft.value.trim()||a.length>cap||start.value+a.length>addr.value+count.value||a.some(x=>!integer(x,0,bits.value?1:65535))){
  error.value='请在当前地址范围内输入有效值，最多 '+cap+' 项';return
 }
 if(props.slave){
  send('slave',{area:area.value,address:start.value,count:a.length,values:a});requestBank()
 }else{
  if(!props.connected||!confirm('确认写入站号 '+unit.value+' 的'+sectors[area.value]+'？\n协议地址 '+start.value+' 至 '+(start.value+a.length-1)+'，共 '+a.length+' 项\n'+a.slice(0,12).join(' ')+(a.length>12?' …':'')))return
  query(false,a)
 }
 editor.value?.close()
}
function save(){
 const a=document.createElement('a');a.download='modbus-'+Date.now()+'.csv'
 a.href=URL.createObjectURL(new Blob(['\uFEFF协议地址,原始HEX,数值\r\n'+rows.value.map(r=>[r.address,r.raw,r.value].join(',')).join('\r\n')],{type:'text/csv'}))
 a.click();setTimeout(()=>URL.revokeObjectURL(a.href),30000)
}
</script>
<template>
<div class="rtu surface">
 <div class="tools">
  <label>站号<input type="number" v-model.number="unit" min="1" max="247" :disabled="locked||slave&&connected"></label>
  <button v-if="slave&&unit!==actual" :disabled="connected||!integer(unit,1,247)||!valid" @click="send('slave',{...def(),unit})">应用</button>
  <label>起始地址<input type="number" min="0" max="65535" v-model.number="addr" :disabled="locked"></label>
  <label>数量<input type="number" min="1" :max="limit" v-model.number="count" :disabled="locked"></label>
  <label v-if="!slave">周期 (ms)<input type="number" min="100" max="60000" v-model.number="period" :disabled="locked"></label>
  <span class="spacer"/>
  <template v-if="!slave">
   <button @click="query()" :disabled="!connected||locked||!valid"><RefreshCw/>读取一次</button>
   <button v-if="polling" class="danger" @click="stop"><Square/>停止轮询</button>
   <button v-else class="primary" @click="query(true)" :disabled="!connected||locked||!valid"><Play/>开始轮询</button>
  </template>
  <span v-else class="status">{{connected?'正在应答':'串口已断开'}} · 生效站号 {{actual}}</span>
 </div>
 <div class="strip">
  <button class="flat" v-for="i in 4" :class="{chosen:area===i}" :disabled="locked" @click="area=i"><b>0{{i}}</b>{{sectors[i]}}</button>
  <span class="spacer"/>
  <button class="flat" :disabled="locked||!valid||addr===0" title="上一页" @click="addr=Math.max(0,addr-count)"><ChevronLeft/></button>
  <code v-if="valid">{{pad(addr)}} – {{pad(addr+count-1)}}</code>
  <button class="flat" :disabled="locked||!valid||addr+count*2>65536" title="下一页" @click="addr+=count"><ChevronRight/></button>
 </div>
 <div class="options">
  <select aria-label="显示格式" v-if="!bits" v-model="format"><option v-for="f in ['无符号 16 位','有符号 16 位','十六进制','二进制','无符号 32 位','有符号 32 位','浮点 32 位']">{{f}}</option></select>
  <label v-if="wide"><input type="checkbox" v-model="swap">交换字序</label>
  <select v-if="!wide&&format!=='二进制'||bits" v-model.number="cols" aria-label="每行列数"><option v-for="n in [1,5,10]" :value="n">{{n}} 列</option></select>
  <span class="spacer"/>
  <small>{{editable?'双击单元格编辑':'只读数据区'}}</small>
  <button v-if="editable" :class="{primary:slave}" @click="edit(selected,true)" :disabled="!canEdit"><Pencil/>批量写入</button>
  <button @click="save" :disabled="!values.length"><Download/>导出</button>
 </div>
 <div class="sheet">
  <table v-if="valid" @keydown="move">
   <thead><tr><th>地址</th><th v-for="n in columns">+{{(n-1)*step}}</th></tr></thead>
   <tbody><tr v-for="(line,i) in lines" :key="line[0].address">
    <th>{{pad(line[0].address)}}</th>
    <td v-for="(r,j) in line" :key="r.address" :class="{picked:selected===i*columns+j,on:bits&&r.value==='ON'}"
      :title="'地址 '+r.address+'  HEX '+r.raw" tabindex="0" @focus="selected=i*columns+j" @click="selected=i*columns+j"
      @dblclick="edit(i*columns+j)" @keydown.enter.prevent="edit(i*columns+j)">{{r.value}}</td>
   </tr></tbody>
  </table>
  <p v-else>起始地址应为 0–65535，数量为 1–{{limit}}，末地址不能超过 65535。</p>
 </div>
 <div class="selection">
  <b v-if="cell">地址 {{pad(cell.address)}}</b>
  <code v-if="cell?.raw">HEX {{cell.raw}}</code>
  <span v-if="warn" class="warn">{{warn}}</span>
  <span v-else-if="slave">{{connected?'从机已启用':'可离线预置，打开串口后自动应答'}}</span>
  <span v-else>{{!connected?'请先连接串口':waiting?'等待应答':polling?'轮询中':stamp?'上次读取 '+stamp:'等待读取'}}</span>
 </div>
 <div class="stats">
  <span v-for="(v,k) in (slave?{'请求':bank?.requests,'应答':bank?.replies,'CRC 错误':bank?.errors,'异常':bank?.exceptions,'广播':bank?.broadcasts}:{'请求':tx,'成功':good,'失败':bad,'往返时间':ms+' ms'})">{{k}} <b>{{v??0}}</b></span>
  <span class="spacer"/>
  <button class="flat" @click="trace=!trace"><Activity/>通信报文 ({{frames.length}})<ChevronDown v-if="trace"/><ChevronUp v-else/></button>
 </div>
 <div v-if="trace" class="trace">
  <div v-for="f in frames.slice(0,100)"><small>{{f.time}}</small> <b>{{f.dir}}</b> <code>{{f.hex.match(/../g)?.join(' ')}}</code></div>
  <small v-if="!frames.length">暂无收发记录</small>
 </div>
 <dialog ref="editor">
  <form @submit.prevent="apply">
   <div class="flex"><h3>{{slave?'预置本地数据':'写入设备'}} · {{sectors[area]}}</h3><span class="spacer"/><button type="button" class="flat" @click="editor?.close()"><X/></button></div>
   <small v-if="!slave">功能码 {{bits?(draft.trim().split(/[\s,，]+/).length>1?'15 写多线圈':'05 写单线圈'):(draft.trim().split(/[\s,，]+/).length>1?'16 写多寄存器':'06 写单寄存器')}} · 写入后自动读回</small>
   <label>站号 {{slave?actual:unit}}　起始地址<input type="number" required v-model.number="start" :min="addr" :max="addr+count-1"></label>
   <label>{{bits?'位值 0 或 1':'原始字 0–65535 或 0xFFFF'}}，多个值用空格分隔</label>
   <textarea rows="3" v-model="draft" required @keydown.ctrl.enter.prevent="apply"></textarea>
   <small v-if="error" class="warn">{{error}}</small>
   <div class="flex"><span class="spacer"/><button type="button" @click="editor?.close()">取消</button><button class="primary">{{slave?'保存到本地':'确认写入'}}</button></div>
  </form>
 </dialog>
</div>
</template>
<style scoped>
.rtu{padding:0;height:100%;min-height:415px;display:flex;flex-direction:column;overflow:hidden;border-radius:10px}
.tools,.strip,.options,.selection,.stats,form label{display:flex;align-items:center;gap:10px;padding:10px 16px;flex-wrap:wrap;border-bottom:1px solid var(--line);font-size:13px}
.tools label,.options label{display:flex;align-items:center;gap:6px;color:var(--muted)}
.tools input{width:80px;padding:6px 7px;font:14px Consolas;color:var(--ink)}
.rtu button,.rtu select{font-size:13px;padding:6px 10px;gap:5px}
.rtu svg{width:16px;height:16px}.strip{gap:4px;padding:0 10px;background:var(--bg)}
.strip .flat{padding:11px 12px;border-radius:0;border-bottom:2px solid transparent;color:var(--muted)}
.strip .chosen{color:var(--brand);background:var(--panel);border-color:var(--brand);font-weight:600}
.strip b{font:13px Consolas;margin-right:3px}.options{padding-block:8px}.options small{font-size:12px}
.sheet{flex:1;overflow:auto;min-height:90px}
table{margin:0;table-layout:fixed;border-collapse:separate;border-spacing:0}
.sheet th,.sheet td{padding:0 4px;text-align:center;height:clamp(26px,calc((100vh - 392px) / 11),34px);border-right:1px solid var(--line);border-bottom:1px solid var(--line);font:14px Consolas,monospace;white-space:nowrap;cursor:cell;overflow:hidden;text-overflow:ellipsis}
.sheet th{font-weight:500;background:var(--bg);color:var(--muted);font-size:13px;cursor:default}
.sheet th:first-child{width:86px;font-weight:600}
thead th{position:sticky;top:0;z-index:1}
.sheet td:hover,.sheet .on{color:var(--brand);background:var(--soft)}
.sheet td.picked{outline:2px solid var(--brand);outline-offset:-2px;color:var(--brand);background:var(--soft);font-weight:bold}
.sheet p,.warn{color:var(--red);padding-left:10px}
.stats,.selection{color:var(--muted);gap:20px;padding:6px 16px;font-size:12px;border-top:1px solid var(--line);border-bottom:0}
.selection{min-height:34px}.selection b,.status,.trace b{color:var(--brand)}.stats{background:var(--bg)}.stats b{color:var(--ink);margin-left:4px}
.trace{height:22%;overflow:auto;padding:8px 16px;line-height:1.8;overflow-wrap:anywhere}.trace b{margin:0 12px}
form{display:grid;gap:15px}form label{padding:0;border:none}form textarea{font:15px Consolas;resize:vertical}
@media(max-width:1080px){.tools,.options{gap:6px;padding-inline:8px}.tools input{width:68px}.strip .flat{padding-inline:6px}.tools button{padding-inline:6px}}
</style>
