<script setup lang="ts">
import {reactive,computed} from 'vue'
import {send,kinds,backends,type Config} from './bridge'
const props=defineProps<{config:Config,ports:string[],presets:Config[],defaults:Config}>()
const emit=defineEmits(['close'])
const c=reactive({...props.config})
const serial=computed(()=>c.kind==='serial'||c.kind==='can'&&c.backend==='slcan')
const udp=computed(()=>['udp','multicast'].includes(c.kind))
const protocols=computed(()=>c.kind==='can'?['raw','canopen']:c.kind==='serial'?['raw','rtu']:c.kind==='tcp'?['raw','tcp']:['raw'])
const choices=computed(()=>Object.entries(kinds).filter(([k])=>!props.presets.length||props.presets.some(x=>x.kind===k)))
function preset(){
 const kind=c.kind
 for(const key of Object.keys(c))if(!(key in props.defaults))Reflect.deleteProperty(c,key)
 Object.assign(c,props.defaults,{kind,protocol:"raw"},props.presets.find(x=>x.kind===kind),props.config.kind===kind?props.config:{})
}
function connect(){
  if(!protocols.value.includes(c.protocol)) c.protocol='raw'
  send('connect',{config:{...c,fd:c.backend==='zcan'&&c.fd}})
  emit('close')
}
</script>
<template>
<form @submit.prevent="connect" class="fields">
<label>通信接口<select v-model="c.kind" @change="preset"><option v-for="[k,v] in choices" :value="k">{{v}}</option></select></label>
<label>协议<select v-model="c.protocol"><option v-for="p in protocols" :value="p">{{p==='raw'?'原始数据':p==='canopen'?'CANopen':'Modbus '+p.toUpperCase()}}</option></select></label>
<template v-if="c.kind==='can'">
<label>适配器<select v-model="c.backend"><option v-for="(v,k) in backends" :value="k">{{v}}</option></select></label>
<template v-if="c.backend==='zcan'"><label>CAN FD<select v-model="c.fd"><option :value="false">经典 CAN</option><option :value="true">启用 FD</option></select></label><label v-if="c.fd">数据位率<input type="number" min="1" v-model.number="c.dataBitrate"></label></template>
<label>通道编号<input required type="number" v-model.number="c.channel" min="0"></label>
<label>位率 (bit/s)<input required type="number" min="1" v-model.number="c.bitrate"></label>
</template>
<template v-if="serial">
<label>串口<input required list="ports" v-model.trim="c.serialPort"><datalist id="ports"><option v-for="port in ports">{{port}}</option></datalist></label>
<label>波特率<input required type="number" min="1" v-model.number="c.baud"></label>
<label>校验<select v-model="c.parity"><option value="None">无</option><option value="Even">偶校验</option><option value="Odd">奇校验</option></select></label>
<label>数据位<select v-model="c.dataBits"><option v-for="i in [8,7,6,5]" :value="i">{{i}}</option></select></label>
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
