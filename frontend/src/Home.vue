<script setup lang="ts">
import {computed,ref} from 'vue'
import {ArrowUpRight,Search,Plus,PackageOpen,Trash2,RotateCcw,Boxes,LayoutGrid,Rows3} from 'lucide-vue-next'
import {Cable,Network,Waypoints,Send,Server} from 'lucide-vue-next'
import DeviceArt from './DeviceArt.vue'
import {kinds} from './bridge'
const props=defineProps<{devices:any[],restore:boolean}>()
const emit=defineEmits(['select','import','remove','restore','export'])
const search=ref(''),list=ref(false)
const hints:Record<string,any>={
 'tool-can':[Waypoints,'CAN / CAN FD','#178a7a'],
 'tool-serial':[Cable,'串口收发 · HEX','#397ce6'],
 'tool-network':[Network,'TCP / UDP / 组播','#7b60cc'],
 'tool-master':[Send,'读写 · 轮询','#ce7829'],
 'tool-slave':[Server,'寄存器 · 自动应答','#2888aa']
}
const all=computed(()=>props.devices.filter(d=>d.title.toLowerCase().includes(search.value.trim().toLowerCase())))
const validDevices=computed(()=>props.devices.filter(d=>!hints[d.id]))
const tools=computed(()=>all.value.filter(d=>hints[d.id]))
const custom=computed(()=>all.value.filter(d=>d.id.startsWith('custom-')))
const demos=computed(()=>all.value.filter(d=>!hints[d.id]&&!d.id.startsWith('custom-')))
const groups=computed(()=>[{title:'我的设备',items:custom.value},{title:'演示系统',items:demos.value}].filter(g=>g.items.length))
function art(d:any){return d.icon||d.id}
</script>
<template>
<div class="library">
<div class="library-inner">
 <div class="library-head flex"><div><h1>调试工作台</h1><p>选择通信工具，或打开设备页面。</p></div><span class="spacer"/>
 <button :disabled="!validDevices.length" @click="emit('export')"><PackageOpen/>导出专版</button><button class="primary" @click="emit('import')"><Plus/>导入设备</button></div>
 <div class="filters flex"><strong>调试工具</strong><span class="spacer"/>
 <label><Search/><input v-model="search" type="search" placeholder="搜索工具和设备" aria-label="搜索设备"></label>
 <div class="modes"><button class="flat" :class="{active:!list}" title="卡片视图" @click="list=false"><LayoutGrid/></button><button class="flat" :class="{active:list}" title="列表视图" @click="list=true"><Rows3/></button></div></div>
 <div class="tool-row">
 <button v-for="d in tools" :class="d.id" :style="{'--tint':hints[d.id][2]}" @click="emit('select',d.id)">
 <span class="glyph"><component :is="hints[d.id][0]"/></span>
 <b>{{d.title}}</b><small>{{d.connected?'● 已连接':hints[d.id][1]}}</small>
 </button></div>
 <div v-for="g in groups" class="group-row"><h3>{{g.title}} <span class="total">{{g.items.length}}</span></h3>
 <div class="shelf" :class="{list}">
 <article v-for="d in g.items" :key="d.id" :class="art(d)">
 <button class="open-card" @click="emit('select',d.id)">
  <div class="picture"><img v-if="d.image" :src="'data:image/png;base64,'+d.image" alt=""><DeviceArt v-else :kind="art(d)"/></div>
  <div class="card-text"><div class="card-title">{{d.title}}</div>
  <div class="meta"><span>{{d.count}} 个信号</span><span>{{d.interfaces?d.interfaces.filter((k:string)=>k!=='demo').map((k:string)=>k==='tcp'?'TCP':k==='can'?'CAN':k==='udp'?'UDP':k==='server'?'监听':k==='multicast'?'组播':kinds[k]||k).join(' · ')||'离线模拟':'多接口'}}</span></div></div>
  <div class="state"><i :class="{live:d.connected&&d.kind!=='demo',sim:d.kind==='demo'&&d.connected}"></i>{{d.recording?'记录中':!d.connected?'未连接':d.kind==='demo'?'模拟中':'已连接'}}</div>
  <span class="enter">打开 <ArrowUpRight/></span>
 </button>
 <button class="remove flat" :title="'删除 '+d.title" @click="emit('remove',d)"><Trash2/></button>
 </article>
 </div>
 </div><div v-if="!groups.length&&!tools.length" class="blank"><Boxes/><h3>{{validDevices.length?'没有匹配的设备':'还没有设备'}}</h3><button v-if="!validDevices.length" @click="emit('import')">导入首个设备</button><button v-else @click="search=''">清除搜索</button></div>
 <button v-if="restore" class="flat recover" @click="emit('restore')"><RotateCcw/>恢复内置设备</button>
</div></div>
</template>
<style scoped>
.library{flex:1;overflow:auto;background:radial-gradient(ellipse at 20% 0%,color-mix(in srgb,var(--brand) 5%,transparent),transparent 60%),var(--bg)}
.library-inner{max-width:1240px;margin:auto;padding:clamp(32px,7vh,80px) 5% 36px}
.library-head h1{font-size:30px;letter-spacing:-1px;font-weight:650}
.library-head p{margin:8px 0 0;color:var(--muted)}
.library-head button{height:38px;padding:0 16px}
.filters{margin:40px 0 18px}.filters strong{font-size:16px}.total{font:600 12px 'Segoe UI';background:var(--line);color:var(--muted);border-radius:8px;padding:2px 7px}
.filters label,.modes{display:flex;align-items:center;background:var(--panel);border:1px solid var(--line);border-radius:9px;height:34px;padding:3px}
.filters label{padding-left:11px;color:var(--muted)}.filters input{border:none;width:155px;font-size:13px;height:28px}.filters label:focus-within{border-color:var(--brand)}.filters input:focus{outline:none}
.modes button{padding:4px 8px;height:26px;color:var(--muted)}.modes .active{color:var(--brand)}.filters svg{width:16px}
.shelf{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:20px}
article{position:relative;--accent:#8366cc;--face:color-mix(in srgb,var(--accent) 6%,var(--panel));--skin:color-mix(in srgb,var(--accent) 18%,var(--panel));--side:color-mix(in srgb,var(--accent) 35%,var(--panel))}
.battery{--accent:#079683}.motor{--accent:#497fe5}.temperature,.climate{--accent:#c87930}
.dark article{--accent:#a28be8}.dark .battery{--accent:#40cbb1}.dark .motor{--accent:#83a8ff}.dark .temperature,.dark .climate{--accent:#e9a366}
.open-card{display:grid;text-align:left;width:100%;grid-template-columns:1fr auto;gap:0;padding:0;border-radius:17px;overflow:hidden;background:var(--panel);box-shadow:0 3px 7px #142e4b05,0 1px 2px #142e4b05;transition:.18s ease;border-color:var(--line);white-space:normal}
.open-card:hover:not(:disabled){color:var(--ink);background:var(--panel);border-color:var(--accent);box-shadow:0 8px 24px #12254310;transform:translateY(-2px)}
.picture{overflow:hidden;grid-column:1/-1;color:var(--accent);background:linear-gradient(155deg,var(--face),color-mix(in srgb,var(--accent) 12%,var(--panel)));display:grid;place-items:center;height:clamp(148px,14vw,194px);position:relative}
.picture img{width:52%;height:68%;object-fit:contain}
.drawing{width:100%;height:90%;mask-image:linear-gradient(to right,transparent,#000 15%,#000 85%,transparent)}
.card-text{grid-column:1/-1;padding:20px 21px;margin-bottom:2px;min-width:0}
.card-title{font-weight:650;font-size:18px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.meta,.state,.enter{font-size:13px;display:flex;align-items:center;color:var(--muted);gap:8px;font-weight:400}
.meta{margin-top:9px;white-space:nowrap}.meta span+span{overflow:hidden;text-overflow:ellipsis}.meta span+span{border-left:1px solid var(--line);padding-left:10px}
.state,.enter{border-top:1px solid var(--line);padding:14px 0}
.state{margin-left:21px}.state i{width:7px;height:7px;background:var(--muted);border-radius:50%}.state i.sim{background:var(--blue)}.state i.live{background:var(--green)}
.enter{margin-right:21px;color:var(--brand);gap:4px;font-weight:600}.enter svg,.remove svg{width:16px}
.remove{position:absolute;right:12px;top:12px;background:color-mix(in srgb,var(--panel) 80%,transparent);padding:7px;color:var(--muted);border-radius:9px}
.remove{opacity:0;transition:opacity .16s}
article:hover .remove,article:focus-within .remove,.list .remove{opacity:1}
@media(hover:none){.remove{opacity:1}}
.remove:hover:not(:disabled){color:var(--red);background:var(--panel)}
.list{grid-template-columns:1fr;gap:10px}.list .open-card{grid-template-columns:120px 1fr 100px 70px;padding-right:55px}.list .picture{height:86px;grid-column:auto}.list .card-text{grid-column:auto}.list .state,.list .enter{border:none;margin:0}.list .remove{top:calc(50% - 16px)}
.blank{display:grid;justify-items:center;gap:20px;padding:70px;color:var(--muted)}.blank svg{width:42px;height:42px}.recover{margin-top:22px;color:var(--muted)}
@media(max-width:1040px){.library-inner{padding:32px 3%}.shelf{gap:12px}.card-text{padding:16px}.meta{font-size:12px}.picture{height:145px}.filters{margin-top:28px}}
.library-inner{padding-top:clamp(22px,4vh,56px)}.filters{margin:22px 0 12px}
.tool-row{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:13px}
.tool-row button{padding:16px;display:grid;text-align:left;justify-content:stretch;gap:5px;border-radius:13px;box-shadow:0 2px 5px #142e4b05}
.glyph{display:grid;place-items:center;width:36px;height:36px;background:color-mix(in srgb,var(--tint) 10%,var(--panel));border-radius:10px;color:var(--tint);margin-bottom:5px}
.dark .glyph{color:color-mix(in srgb,var(--tint) 65%,white)}.glyph svg{width:21px;height:21px}
.tool-row button b{font-size:15px;font-weight:600;letter-spacing:-.2px}
.tool-row small{font-size:12px}.tool-row button:hover{border-color:var(--tint);background:var(--panel);color:var(--ink)}
.group-row h3{margin:24px 0 13px;font-size:16px}
.picture{height:clamp(86px,10vw,128px)}.drawing{height:86%;max-height:96px;width:90%}
.open-card{border-radius:13px}.card-title{font-size:16px}.card-text{padding:14px 18px}.state,.enter{padding:10px 0}.meta{font-size:12px;margin-top:6px}
@media(max-width:1060px){.tool-row{gap:8px}.tool-row button{padding:12px 9px}.tool-row button b{font-size:13px}.library-head h1{font-size:24px}}
</style>
