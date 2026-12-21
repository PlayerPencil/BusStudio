<script setup lang="ts">
import {ref,reactive,computed} from 'vue'
import {send,type Config} from './bridge'
const props=defineProps<{config:Config,runtime:boolean,connected:boolean,reply:string,entries:Record<string,string>}>()
const mb=reactive({unit:1,function:3,address:0,count:1})
const val=ref('0'), idx=ref('1000')
const co=reactive({action:'read',node:1,sub:0,size:4,value:0,command:1})
const fns:Record<string,string>={'1':'01 读线圈','2':'02 读离散输入','3':'03 读保持寄存器','4':'04 读输入寄存器','5':'05 写单线圈','6':'06 写单寄存器','15':'15 写多线圈','16':'16 写多寄存器'}
const isCan=computed(()=>props.config.kind==='can')
const warn=ref('')
function submit(){
 warn.value=''
 if(isCan.value){
   const index=parseInt(idx.value,16)
   if(co.action!=='read'&&(props.runtime||!confirm('确认向节点 '+co.node+' 发送 '+(co.action==='nmt'?'NMT 命令 '+co.command:'SDO 写入 '+idx.value+':'+co.sub+' = '+co.value)+'？')))return
   send('canopen',{...co,index});return
 }
 const values=mb.function<5?[]:val.value.split(/[,，\s]+/).map(Number)
 if(mb.function>=5){
   if(props.runtime)return
   const max=[5,15].includes(mb.function)?1:65535
   if(!val.value||values.some(x=>!Number.isInteger(x)||x<0||x>max)||mb.function<=6&&values.length!==1){warn.value='请核对写入数量及取值范围 0 – '+max;return}
   if(!confirm('确认写入站号 '+mb.unit+'，起始地址 '+mb.address+'，值 '+val.value+'？'))return
 }
 send('modbus',{...mb,values,count:values.length||mb.count})
}
</script>
<template>
<section class="surface"><div class="flex"><h3>{{isCan?'CANopen 节点管理':'Modbus 主站'}}</h3><span class="spacer"/><button v-if="!runtime&&isCan" @click="send('importMap')">导入 DBC / EDS</button></div>
<p class="muted">当前协议 · {{config.protocol.toUpperCase()}}　{{runtime?'专版只读':'发送前请核对设备地址和协议设置。'}}</p>
<form @submit.prevent="submit" class="fields">
<template v-if="isCan">
<label>操作<select v-model="co.action"><option value="read">SDO 读取</option><option v-if="!runtime" value="write">SDO 写入</option><option v-if="!runtime" value="nmt">NMT 管理</option></select></label>
<label>节点<input type="number" required v-model.number="co.node" min="1" max="127"></label>
<label v-if="co.action==='nmt'">命令<select v-model="co.command"><option :value="1">启动</option><option :value="2">停止</option><option :value="128">预操作</option><option :value="129">复位节点</option><option :value="130">复位通信</option></select></label>
<template v-else><label>索引 (HEX)<input required v-model.trim="idx" pattern="[a-fA-F0-9]{1,4}"></label><label>子索引<input type="number" required min="0" max="255" v-model.number="co.sub"></label>
<template v-if="co.action==='write'"><label>字节数<select v-model="co.size"><option v-for="i in [1,2,4]" :value="i">{{i}}</option></select></label><label>值<input type="number" required min="0" :max="256**co.size-1" v-model.number="co.value"></label></template></template>
</template>
<template v-else>
<label>功能码<select v-model="mb.function"><option v-for="(v,k) in fns" :disabled="runtime&&+k>=5" :value="+k">{{v}}</option></select></label>
<label>站号<input required type="number" min="1" max="247" v-model.number="mb.unit"></label>
<label>起始地址（从 0 开始）<input required type="number" min="0" max="65535" v-model.number="mb.address"></label>
<label v-if="mb.function<5">读取数量<input type="number" required min="1" :max="mb.function<3?2000:125" v-model.number="mb.count"></label>
<label v-else>十进制写入值（空格分隔）<input required v-model.trim="val"></label>
</template>
<div class="wide flex"><button class="primary" :disabled="!connected||config.kind==='demo'">发送请求</button>{{warn||(!connected||config.kind==='demo'?'请先连接实际设备或虚拟总线':'')}}</div>
</form>
<p>最近响应　<code>{{reply||'—'}}</code></p>
<p v-if="isCan&&!runtime" class="muted">CANopen 响应请在报文监控中查看。</p><table v-if="isCan"><tbody><tr v-for="(v,k) in entries"><td>{{k}}</td><td>{{v}}</td></tr></tbody></table>
</section>
</template>
