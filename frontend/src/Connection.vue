<script setup lang="ts">
import {RefreshCw,ChevronDown} from 'lucide-vue-next'
import {reactive,computed,onMounted,watch} from 'vue'
import {send,kinds,backends,type Config} from './bridge'
const props=defineProps<{config:Config,sdkDevice?:boolean,classicOnly?:boolean,inline?:boolean,connected?:boolean,ports:import("./bridge").SerialChoice[],presets:Config[],defaults:Config,hardware:any[],scanNote:string,tool:string}>()
const emit=defineEmits(['close','missing','draft'])
const c=reactive({handshake:'None',...props.config})
const selected=computed(()=>props.ports.find(p=>p.port===c.serialPort))
const portText=computed(()=>selected.value?selected.value.port+' — '+selected.value.name:c.serialPort+' — 未检测到')
function scan(){send('scan',{kind:c.kind})}
onMounted(()=>{if(serial.value||c.kind==='can')scan()})
function resetAdapter(){delete c.deviceType;c.deviceIndex=0;c.channel=0;c.fd=false}
function choose(a:any){
 resetAdapter();c.backend=a.backend;c.channel=a.channel;c.deviceIndex=a.deviceIndex
 if(a.deviceType)c.deviceType=a.deviceType
 if(a.serialPort)c.serialPort=a.serialPort
}
const fdCapable=computed(()=>!props.classicOnly&&['zcan','auto'].includes(c.backend))
const serial=computed(()=>c.kind==='serial'||c.kind==='can'&&c.backend==='slcan')
watch(c,()=>{if(props.inline)emit('draft',{...c})},{immediate:true})
watch(()=>serial.value&&!selected.value,missing=>{if(props.inline)emit('missing',missing)},{immediate:true})
const udp=computed(()=>['udp','multicast'].includes(c.kind))
const protocols=computed(()=>props.sdkDevice?['raw']:c.kind==='can'?['raw','canopen']:c.kind==='serial'?['raw','rtu']:c.kind==='tcp'?['raw','tcp']:['raw'])
const choices=computed(()=>Object.entries(kinds).filter(([k])=>!props.presets.length||props.presets.some(x=>x.kind===k)))
function preset(){
 const kind=c.kind
 for(const key of Object.keys(c))if(!(key in props.defaults))Reflect.deleteProperty(c,key)
 Object.assign(c,props.defaults,{kind,protocol:"raw"},props.presets.find(x=>x.kind===kind),props.config.kind===kind?props.config:{})
 if(c.kind==="can"||serial.value)scan()
}
function connect(){
  if(serial.value&&!selected.value)return
  if(!protocols.value.includes(c.protocol)) c.protocol='raw'
  send('connect',{config:{...c,fd:fdCapable.value&&c.fd}})
  emit('close')
}
</script>
<template>
<form @submit.prevent="connect" :id="inline?'terminal-config':undefined" class="fields" :class="{inline}" :inert="inline&&connected">
<div v-if="inline&&tool==='tool-network'" class="wide modes"><button type="button" v-for="[k,v] in choices" :class="{active:c.kind===k}" @click="c.kind=k;preset()">{{k==='udp'?'UDP':v}}</button></div>
<label v-else-if="!inline||choices.length>1" class="wide-if-inline">通信接口<select v-model="c.kind" @change="preset"><option v-for="[k,v] in choices" :value="k">{{v}}</option></select></label>
<label v-if="tool&&!inline">工作模式<input disabled :value="tool==='tool-master'?'Modbus RTU 主机':tool==='tool-slave'?'Modbus RTU 从机':'原始数据'"></label><label v-else-if="!tool">协议<select v-model="c.protocol"><option v-for="p in protocols" :value="p">{{p==='raw'?'原始数据':p==='canopen'?'CANopen':'Modbus '+p.toUpperCase()}}</option></select></label>
<template v-if="c.kind==='can'">
<div class="wide discovery"><div class="flex"><b>检测到的设备</b><span class="spacer"/><button type="button" @click="scan">重新检测</button></div>
<small>{{scanNote|| (hardware.filter(a=>a.available).length===1?'自动模式将使用唯一可用的设备':'请选择设备或手动配置')}}</small>
<button type="button" v-for="a in hardware" :disabled="!a.available" @click="choose(a)">{{a.name}} · CH{{a.channel}} {{a.note}}</button></div>
<label class="adapter">适配器<select v-model="c.backend" @change="resetAdapter"><option v-for="(v,k) in backends" :value="k">{{v}}</option></select></label>
<label v-if="['zcan','zlg','gcan','gs_usb'].includes(c.backend)">设备索引<input type="number" min="0" v-model.number="c.deviceIndex" placeholder="0"></label>
<label v-if="['zlg','gcan'].includes(c.backend)">设备类型<input type="number" min="1" v-model.number="c.deviceType" placeholder="4"></label>
<template v-if="fdCapable"><label>CAN FD<select v-model="c.fd"><option :value="false">经典 CAN</option><option :value="true">启用 FD</option></select></label><label v-if="c.fd">数据位率<input type="number" min="1" v-model.number="c.dataBitrate"></label></template>
<label>通道编号<input required type="number" v-model.number="c.channel" min="0"></label>
<label>位率 (bit/s)<input required type="number" min="1" v-model.number="c.bitrate"></label>
</template>
<template v-if="serial">
<div class="wide port-field"><label>串口设备</label>
<div class="port-picker"><div class="port-select"><div v-if="inline" class="port-display"><b>{{c.serialPort}}</b><span>{{selected?.name||'未检测到该串口'}}</span><ChevronDown/></div><select required v-model="c.serialPort" aria-label="串口设备" :title="portText">
<option v-if="!selected" :value="c.serialPort" disabled>{{ports.length?portText:'未发现串口'}}</option>
<option v-for="p in ports" :key="p.port" :value="p.port">{{p.port}} — {{p.name}}</option>
</select></div><button type="button" title="刷新串口" aria-label="刷新串口" @click="send('scan',{kind:'serial',notify:true})"><RefreshCw/></button></div></div>
<label class="wide" v-if="tool==='tool-serial'">流控<select v-model="c.handshake"><option value="None">无</option><option value="RequestToSend">RTS / CTS</option><option value="XOnXOff">XON / XOFF</option></select></label>
<label v-if="tool==='tool-master'">响应超时 (ms)<input required type="number" min="100" max="60000" v-model.number="c.timeoutMs"></label>

<label class="baud">波特率<input required type="number" min="1" v-model.number="c.baud"></label>
<label>校验<select v-model="c.parity"><option value="None">无</option><option value="Even">偶校验</option><option value="Odd">奇校验</option></select></label>
<label>数据位<select :disabled="tool==='tool-master'||tool==='tool-slave'" v-model="c.dataBits"><option v-for="i in [8,7,6,5]" :value="i">{{i}}</option></select></label>
<label>停止位<select v-model="c.stopBits"><option v-for="i in [1,2]" :value="i">{{i}}</option></select></label>
</template>
<template v-if="udp||c.kind==='tcp'||c.kind==='server'">
<label v-if="c.kind!=='server'">{{c.kind==='multicast'?'组播地址':'目标地址'}}<input required v-model.trim="c.host"></label>
<label>{{c.kind==='server'?'监听端口':'目标端口'}}<input required type="number" min="1" max="65535" v-model.number="c.port"></label>
<template v-if="c.kind!=='tcp'"><label>本地地址<input v-model.trim="c.localIp" placeholder="0.0.0.0"></label>
<label v-if="udp">监听端口<input required type="number" min="0" max="65535" v-model.number="c.localPort"></label></template>
</template>
<label v-if="c.kind==='multicast'">组播 TTL<input required type="number" min="0" max="255" v-model.number="c.ttl"></label><p v-if="!inline" class="wide muted">切换通道将结束当前连接并清空实时视图。</p>
<div v-if="!inline" class="wide flex"><button v-if="presets.length" type="button" @click="Object.assign(c,defaults,presets.find(x=>x.kind===c.kind))">恢复预设</button><span class="spacer"/><button type="button" @click="emit('close')">取消</button><button class="primary" :disabled="serial&&!selected">应用并连接</button></div>
</form>
</template>
<style scoped>.discovery{display:grid;gap:6px}.discovery small{color:var(--muted)}.discovery>button{height:auto;white-space:normal;padding:8px}
.port-select{position:relative;min-width:0;flex:1}.inline .port-select select{position:absolute;inset:0;opacity:0;height:100%;cursor:pointer}
.port-display{display:grid;gap:3px;font-size:12px;padding:7px 22px 7px 9px;color:var(--muted);border:1px solid var(--line);border-radius:6px;overflow-wrap:anywhere}
.port-display b{color:var(--ink);font-size:14px}.port-display svg{position:absolute;right:5px;top:calc(50% - 8px);width:16px}
.port-select:focus-within .port-display{border-color:var(--brand)}
.modes{display:grid;grid-template-columns:1fr 1fr;gap:4px;padding:4px;background:var(--bg);border-radius:8px}
.modes button{font-size:12px;border:0;background:transparent;padding:8px 2px;color:var(--muted)}.modes .active{background:var(--panel);box-shadow:0 1px 4px #1527351c;color:var(--brand);font-weight:600}
.port-field{display:grid;gap:7px;min-width:0}.port-picker{display:flex;gap:6px;min-width:0}.port-picker select{flex:1;text-overflow:ellipsis;padding-inline:6px}.port-picker button{padding:0;width:34px;flex:none;color:var(--brand)}
.inline{grid-template-columns:repeat(2,minmax(0,1fr));gap:20px;max-width:none}
.inline .modes{grid-template-columns:repeat(4,1fr)}
.inline .modes button{font-size:14px}
.inline label,.inline .port-field label{font-size:14px}
.inline .port-display{grid-template-columns:auto 1fr;gap:14px;align-items:center;font-size:14px;padding:10px 28px 10px 12px}
.inline .port-picker button{width:42px}
.inline input,.inline select{height:42px;padding:8px 12px;border-color:var(--line);background:var(--panel);font-size:14px}
.inline .port-select select{height:100%}
.inline .discovery{font-size:14px;background:var(--bg);padding:14px;border-radius:9px}
.inline .discovery small{font-size:13px;line-height:1.6}
.inline[inert]{opacity:.8}.inline label.adapter{grid-column:1/-1}
</style>
