<script setup lang="ts">
import {reactive,computed,onMounted} from 'vue'
import {send,kinds,backends,type Config} from './bridge'
const props=defineProps<{config:Config,ports:string[],presets:Config[],defaults:Config,hardware:any[],scanNote:string,tool:string}>()
const emit=defineEmits(['close'])
const c=reactive({handshake:'None',...props.config})
function scan(){send('scan',{kind:c.kind})}
onMounted(()=>{if(serial.value||c.kind==='can')scan()})
function resetAdapter(){delete c.deviceType;c.deviceIndex=0;c.channel=0;c.fd=false}
function choose(a:any){
 resetAdapter();c.backend=a.backend;c.channel=a.channel;c.deviceIndex=a.deviceIndex
 if(a.deviceType)c.deviceType=a.deviceType
 if(a.serialPort)c.serialPort=a.serialPort
}
const fdCapable=computed(()=>['zcan','auto'].includes(c.backend))
const serial=computed(()=>c.kind==='serial'||c.kind==='can'&&c.backend==='slcan')
const udp=computed(()=>['udp','multicast'].includes(c.kind))
const protocols=computed(()=>c.kind==='can'?['raw','canopen']:c.kind==='serial'?['raw','rtu']:c.kind==='tcp'?['raw','tcp']:['raw'])
const choices=computed(()=>Object.entries(kinds).filter(([k])=>!props.presets.length||props.presets.some(x=>x.kind===k)))
function preset(){
 const kind=c.kind
 for(const key of Object.keys(c))if(!(key in props.defaults))Reflect.deleteProperty(c,key)
 Object.assign(c,props.defaults,{kind,protocol:"raw"},props.presets.find(x=>x.kind===kind),props.config.kind===kind?props.config:{})
 if(c.kind==="can"||serial.value)scan()
}
function connect(){
  if(!protocols.value.includes(c.protocol)) c.protocol='raw'
  send('connect',{config:{...c,fd:fdCapable.value&&c.fd}})
  emit('close')
}
</script>
<template>
<form @submit.prevent="connect" class="fields">
<label>通信接口<select v-model="c.kind" @change="preset"><option v-for="[k,v] in choices" :value="k">{{v}}</option></select></label>
<label v-if="tool">工作模式<input disabled :value="tool==='tool-master'?'Modbus RTU 主机':tool==='tool-slave'?'Modbus RTU 从机':'原始数据'"></label><label v-else>协议<select v-model="c.protocol"><option v-for="p in protocols" :value="p">{{p==='raw'?'原始数据':p==='canopen'?'CANopen':'Modbus '+p.toUpperCase()}}</option></select></label>
<template v-if="c.kind==='can'">
<div class="wide discovery"><div class="flex"><b>检测到的设备</b><span class="spacer"/><button type="button" @click="scan">重新检测</button></div>
<small>{{scanNote|| (hardware.filter(a=>a.available).length===1?'自动模式将使用唯一可用的设备':'请选择设备或手动配置')}}</small>
<button type="button" v-for="a in hardware" :disabled="!a.available" @click="choose(a)">{{a.name}} · CH{{a.channel}} {{a.note}}</button></div>
<label>适配器<select v-model="c.backend" @change="resetAdapter"><option v-for="(v,k) in backends" :value="k">{{v}}</option></select></label>
<label v-if="['zcan','zlg','gcan','gs_usb'].includes(c.backend)">设备索引<input type="number" min="0" v-model.number="c.deviceIndex" placeholder="0"></label>
<label v-if="['zlg','gcan'].includes(c.backend)">设备类型<input type="number" min="1" v-model.number="c.deviceType" placeholder="4"></label>
<template v-if="fdCapable"><label>CAN FD<select v-model="c.fd"><option :value="false">经典 CAN</option><option :value="true">启用 FD</option></select></label><label v-if="c.fd">数据位率<input type="number" min="1" v-model.number="c.dataBitrate"></label></template>
<label>通道编号<input required type="number" v-model.number="c.channel" min="0"></label>
<label>位率 (bit/s)<input required type="number" min="1" v-model.number="c.bitrate"></label>
</template>
<template v-if="serial">
<div class="wide flex"><span class="muted">{{ports.join(' · ')||'未发现串口，可手动填写'}}</span><span class="spacer"/><button type="button" @click="scan">刷新串口</button></div>
<label v-if="tool==='tool-serial'">流控<select v-model="c.handshake"><option value="None">无</option><option value="RequestToSend">RTS / CTS</option><option value="XOnXOff">XON / XOFF</option></select></label>
<label v-if="tool==='tool-master'">响应超时 (ms)<input required type="number" min="100" max="60000" v-model.number="c.timeoutMs"></label>
<label>串口<input required list="ports" v-model.trim="c.serialPort"><datalist id="ports"><option v-for="port in ports">{{port}}</option></datalist></label>
<label>波特率<input required type="number" min="1" v-model.number="c.baud"></label>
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
<label v-if="c.kind==='multicast'">组播 TTL<input required type="number" min="0" max="255" v-model.number="c.ttl"></label><p class="wide muted">切换通道将结束当前连接并清空实时视图。</p>
<div class="wide flex"><button v-if="presets.length" type="button" @click="Object.assign(c,defaults,presets.find(x=>x.kind===c.kind))">恢复预设</button><span class="spacer"/><button type="button" @click="emit('close')">取消</button><button class="primary">应用并连接</button></div>
</form>
</template>
<style scoped>.discovery{display:grid;gap:6px}.discovery small{color:var(--muted)}.discovery>button{height:auto;white-space:normal;padding:8px}</style>
