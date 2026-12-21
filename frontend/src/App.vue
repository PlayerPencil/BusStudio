<script setup lang="ts">
import {ref,shallowRef,computed,watchEffect,onMounted} from 'vue'
import {ArrowDown,ArrowUp,Battery,ChevronDown,CircleDot,Database,Download,Link2,Monitor,Minus,Moon,PanelTop,Trash2,Plus,Settings,Square,Sun,Unlink,Upload,X,Cpu,Terminal,Pause,Play} from 'lucide-vue-next'
import {send,bridge,fmt,time,kinds,backends,type Profile,type Config,type Sample,type Frame} from './bridge'
import DebugTerminal from './Terminal.vue'
import ModbusDesk from './ModbusDesk.vue'
import Home from './Home.vue'
import {House,RefreshCw,SlidersHorizontal,Thermometer,Radio,Plug} from 'lucide-vue-next'
import Overview from './Overview.vue'
import Analysis from './Analysis.vue'
import Connection from './Connection.vue'
import Parameters from './Parameters.vue'
const theme=ref(localStorage.getItem('theme')||'system'),media=matchMedia('(prefers-color-scheme: dark)'),systemDark=ref(media.matches)
media.onchange=()=>systemDark.value=media.matches
const dark=computed(()=>theme.value==='system'?systemDark.value:theme.value==='dark')
watchEffect(()=>{document.documentElement.classList.toggle('dark',dark.value);localStorage.setItem('theme',theme.value)})
const page=ref('运行概览'),dialog=ref(''),modal=ref<HTMLDialogElement>(),notice=ref(''),clock=ref(time(Date.now()))
function open(title:string){dialog.value=title;modal.value?.showModal()}
function close(){modal.value?.close();dialog.value=''}
let timer=0
const logs=ref<string[]>([])
function notify(msg:string){
 if(!msg||notice.value===msg)return
 notice.value=msg;logs.value=[clock.value+'　'+msg,...logs.value.slice(0,299)]
 clearTimeout(timer);timer=window.setTimeout(()=>notice.value='',5000)
}
const defaults:Config={kind:'demo',host:'127.0.0.1',port:502,localIp:'0.0.0.0',localPort:0,serialPort:'COM1',baud:115200,parity:'None',dataBits:8,stopBits:1,protocol:'raw',backend:'auto',channel:0,bitrate:500000,fd:false,dataBitrate:2000000,ttl:1}
const hardware=ref<any[]>([]),scanNote=ref(''),state=ref<any>({}),bank=ref<any>(),result=ref<any>()
const home=ref(false),ready=ref(false),canRestore=ref(false),tabs=ref<string[]>([]),presets=ref<Config[]>([]),target=ref('')
const config=ref(defaults),profile=shallowRef<Profile>(),profiles=ref<any[]>([]),runtime=ref(true),version=ref(''),productName=ref(''),ports=ref<import("./bridge").SerialChoice[]>([]),connected=ref(false),recording=ref(false)
const values=shallowRef<(number|null)[]>([]),cells=shallowRef<number[]>([]),last=ref(''),history:Sample[]=[],tick=ref(0),session=ref(0)
const frames=shallowRef<Frame[]>([]),frozen=shallowRef<Frame[]|null>(null),filter=ref(''),sendHex=ref(''),canId=ref('0x123')
const mapped=ref<Record<string,number>>({}),entries=ref<Record<string,string>>({}),reply=ref(''),logPath=ref(''),product=ref('')
const rx=ref(0),tx=ref(0)
let received=0,sent=0
setInterval(()=>{rx.value=received;tx.value=sent;received=sent=0;clock.value=time(Date.now())},1000)
const shown=computed(()=> (frozen.value||frames.value).filter(f=> !filter.value||[f.dir,f.id,f.hex].join(' ').toUpperCase().includes(filter.value.toUpperCase())).slice(0,200))
const source=computed(()=>{
 const c=terminal.value&&!connected.value&&draftConfig.value?draftConfig.value:config.value
 switch(c.kind){
  case 'can': return (c.backend==='auto'&&hardware.value.filter(a=>a.available).length===1?hardware.value.find(a=>a.available).name:backends[c.backend]||'样例预览')+' · '+c.bitrate/1000+' kbps'
  case 'serial':return c.serialPort+' · '+c.baud
  case 'server':return 'TCP · '+c.localIp+':'+c.port
  case 'demo':return '离线模拟'
  default:return c.kind.toUpperCase()+' · '+c.host+':'+c.port
 }
})
function reset(){
 rx.value=tx.value=received=sent=0
 history.length=0;tick.value=0;session.value++;last.value='';values.value=[];cells.value=[]
 frames.value=[];frozen.value=null;mapped.value={};entries.value={};reply.value=''
}
const tool=computed(()=>profile.value?.id.startsWith('tool-')&&!runtime.value?profile.value.id:'')
import {deviceState,protocolInit,protocolEvent} from './protocolHost'
const portMissing=ref(false),draftConfig=shallowRef<Config>()
const terminal=computed(()=>['tool-can','tool-serial','tool-network'].includes(tool.value))
const rtu=computed(()=>tool.value==='tool-master'||tool.value==='tool-slave')
const devices=computed(()=>profiles.value.filter(d=>!d.id.startsWith('tool-')))
const primaryPage=computed(()=>tool.value?'调试控制台':'运行概览')
const menus=computed(()=>profile.value?.sdk?['运行概览','事件记录']:tool.value?['调试控制台',...(terminal.value?['连接参数']:[]),...(tool.value==='tool-can'?['CANopen']:[]),'事件记录']:['运行概览','信号数据','参数配置','事件记录'])
function validateConnection(e:MouseEvent){
 const form=document.querySelector<HTMLFormElement>('#terminal-config')
 if(form&&!form.checkValidity()){
  e.preventDefault();page.value='连接参数';requestAnimationFrame(()=>form.reportValidity())
 }
}
function goHome(){if(tool.value)send('stopSchedule');home.value=true}

const opened=computed(()=>tabs.value.map(id=>profiles.value.find(d=>d.id===id)).filter(Boolean))
function selectDevice(id:string){
 if(tool.value&&id===profile.value?.id&&!home.value&&page.value===primaryPage.value)return
 if(id===profile.value?.id){home.value=false;page.value=primaryPage.value;pin(id)}
 else send('select',{id})
}
const shortNames:Record<string,string>={'tool-master':'RTU 主机','tool-slave':'RTU 从机','tool-can':'CAN','tool-serial':'串口','tool-network':'网口',battery:'电池管理',motor:'电机控制',temperature:'温度采集'}
const tabWidth=ref(window.innerWidth)
window.addEventListener('resize',()=>tabWidth.value=window.innerWidth)
const tabCapacity=computed(()=>Math.max(3,Math.floor((tabWidth.value-555)/55)))
const visibleTabs=computed(()=>{
 const all=opened.value,n=tabCapacity.value
 if(all.length<=n)return all
 const i=all.findIndex(d=>d.id===profile.value?.id)
 return i>=n?[...all.slice(0,n-1),all[i]]:all.slice(0,n)
})
function pin(id:string){
 if(!tabs.value.includes(id))tabs.value.push(id)

}
function closeTab(id:string){
 tabs.value=tabs.value.filter(x=>x!==id)
 if(profile.value?.id===id&&!home.value)goHome()
}
function chooseExport(){
 const d=devices.value.find(x=>x.id===profile.value?.id)||devices.value[0]
 if(!d)return
 target.value=d.id;product.value=d.title;open('导出专版')
}
function receive(m:any){
 switch(m.type){
  case 'init':
   if(profile.value?.id!==m.profile?.id)notice.value=''
   ready.value=true;home.value=!!m.home;canRestore.value=!!m.canRestore
   presets.value=m.presets||[];tabs.value=tabs.value.filter(id=>m.profiles.some((d:any)=>d.id===id))
   if(!m.home&&m.profile&&!m.runtime)pin(m.profile.id)
   protocolInit(m,notify);reset();logPath.value="";profile.value=m.profile?{...m.profile,page:m.page,sourceKind:m.config?.kind}:undefined;profiles.value=m.profiles||[];runtime.value=!!m.runtime;version.value=m.version;productName.value=m.productName||m.profile?.title
   config.value={...defaults,...m.config};ports.value=m.ports||[];connected.value=m.connected;recording.value=m.recording
   state.value={};bank.value=undefined;result.value=undefined;page.value=primaryPage.value;product.value=m.profile?.title||"";break
  case 'sdkTick':case 'sdkEnd':case 'sdkReply':protocolEvent(m);break
  case 'instrument':state.value=m;break
  case 'ports':ports.value=m.ports;break
  case 'adapters':hardware.value=m.adapters;scanNote.value=m.error||(m.adapters.length?'':'未识别到 CAN 设备，可手动指定适配器');break
  case 'slave':bank.value=m;break
  case 'catalog':
   profiles.value=m.profiles;break
  case 'data':
   last.value=m.time||clock.value;values.value=m.values;cells.value=m.cells||[]
   history.push({t:Date.now(),v:m.values});tick.value++
   if(history.length>36000)history.splice(0,1000)
   break
  case 'frames':
   for(const f of m.frames){if(String(f.dir).toUpperCase()==='TX')sent++;else received++}
   frames.value=m.frames.slice().reverse().concat(frames.value).slice(0,2000);break
  case 'mapped':mapped.value={...mapped.value,...m.values};break
  case 'map':entries.value=m.entries;break
  case 'modbus':result.value=m;reply.value=m.error||m.hex;break
  case 'log':logPath.value=m.path;break
  case 'status':
   if(m.message==='正在回放 CSV')reset()
   if(!tool.value&&m.connected===false&&connected.value&&m.message!=='回放完成')reset()
   connected.value=m.connected??connected.value;recording.value=m.recording??recording.value
   const d=profiles.value.find(d=>d.id===profile.value?.id)
   if(d){d.connected=connected.value;d.recording=recording.value}
   if(m.config&&m.connected===false)config.value={...defaults,...m.config}
   notify(m.message);break
  case 'notice':notify(m.message);break
 }
}
function removeDevice(d:any){
 if(!runtime.value&&confirm('从设备列表删除「'+d.title+'」？当前连接将断开，源文件保留。'))send('remove',{id:d.id})
}
function transmit(){
 const hex=sendHex.value.replace(/\s/g,'')
 if(!/^(?:[0-9a-f]{2})+$/i.test(hex))return notify('请输入完整的十六进制字节')
 if(config.value.kind==='can'&&(!/^(?:0x)?[0-9a-f]{1,8}$/i.test(canId.value)||parseInt(canId.value,16)>0x1fffffff))return notify('CAN ID 无效')
 if(confirm('确认向 '+source.value+' 发送 '+hex+'？'))send('send',{hex,id:parseInt(canId.value,16)})
}
function win(action:string){if(bridge)send('window',{action})}
onMounted(async()=>{
 if(bridge){bridge.addEventListener('message',(e:MessageEvent)=>receive(e.data));send('ready')}
 else (await import('./preview')).preview(receive)
})
</script>
<template>
<header class="flex">
 <div class="brand" @mousedown.left="win('drag')"><img v-if="runtime&&profile?.page?.image" class="mark" :src="'data:image/png;base64,'+profile.page.image" alt=""><i v-else></i>{{runtime&&profile?productName:'BusStudio'}}</div>
 <div v-if="ready&&!runtime" class="tabs">
  <button class="flat home-tab" :class="{active:home}" @click="goHome"><House/>首页</button>
  <div v-for="d in visibleTabs" :key="d.id" class="open-tab" @auxclick.middle.prevent="closeTab(d.id)" :class="{active:!home&&profile?.id===d.id}">
   <button class="flat" :title="d.title" @click="selectDevice(d.id)"><img v-if="d.image" class="mark" :src="'data:image/png;base64,'+d.image" alt=""><component v-else :is="d.id==='battery'?Battery:d.id==='temperature'?Thermometer:Cpu"/><span class="full-name">{{d.title}}</span><span class="short-name">{{shortNames[d.id]||d.title}}</span></button>
   <button class="flat tab-x" title="关闭标签，保持连接" @click="closeTab(d.id)"><X/></button>
  </div>
  <label v-if="opened.length>visibleTabs.length" class="all-tabs" title="所有标签页"><ChevronDown/><select aria-label="所有标签页" :value="home?'':profile?.id" @change="selectDevice(($event.target as HTMLSelectElement).value)"><option value="" disabled>所有标签页</option><option v-for="d in opened" :value="d.id">{{d.title}}</option></select></label>
  <button class="flat" title="导入设备" @click="tool&&send('stopSchedule');send('import')"><Plus/></button>
 </div>
 <div class="drag" @mousedown.left="win('drag')" @dblclick="win('max')"></div>
 <button v-if="profile&&!runtime&&!home&&!tool" class="flat diagnostics" @click="open('诊断')">诊断 <ChevronDown/></button>
 <button class="flat" title="切换明暗主题" @click="theme=dark?'light':'dark'"><Sun v-if="dark"/><Moon v-else/></button>
 <button class="flat" title="设置" @click="open('设置')"><Settings/></button>
 <template v-if="bridge">
  <button class="flat" title="最小化" @click="win('min')"><Minus/></button>
  <button class="flat" title="最大化 / 还原" @click="win('max')"><Square :size="15"/></button>
  <button class="flat exit" title="关闭" @click="win('close')"><X/></button>
 </template>
</header>
<div v-if="ready" class="shell">
 <Home v-if="home&&!runtime" :devices="profiles" :restore="canRestore" @import="send('import')" @select="selectDevice" @restore="send('restore')" @export="chooseExport" @remove="removeDevice"/>
 <main v-else-if="profile">
  <div class="device">
   <div class="flex heading"><h1 :title="profile.title"><img v-if="profile.page?.image" class="mark" :src="'data:image/png;base64,'+profile.page.image" alt=""><component v-else :is="profile.id==='battery'?Battery:profile.id==='temperature'?Thermometer:Cpu"/>{{profile.title}}</h1>
   <span class="tag" :class="{active:connected}"><i class="dot" :class="{online:connected}"></i>{{connected?(config.kind==='demo'?'模拟中':'已连接'):'未连接'}}</span>
   <button v-if="terminal" class="tool-connect" @click="send('stopSchedule');page='连接参数'"><SlidersHorizontal/>{{source}}<ChevronDown/></button>
   <button v-else-if="tool" class="tool-connect" @click="open('连接设置')"><SlidersHorizontal/>{{source}}<ChevronDown/></button>
   <button v-else class="flat source" title="连接设置" @click="open('连接设置')"><SlidersHorizontal/>{{source}}</button>
   <span class="spacer"/>
   <button v-if="tool==='tool-serial'&&connected" @click="config.dtr=!config.dtr;send('lines',{dtr:!!config.dtr,rts:!!config.rts})" :class="{active:config.dtr}">DTR</button>
   <button v-if="tool==='tool-serial'&&connected" :disabled="config.handshake==='RequestToSend'" @click="config.rts=!config.rts;send('lines',{dtr:!!config.dtr,rts:!!config.rts})" :class="{active:config.rts}">RTS</button>
   <button class="flat" v-if="!runtime&&profile.page&&profile.id.startsWith('custom-')" title="重新加载页面" @click="send('reload')"><RefreshCw/>重新加载</button>
   <button v-if="!runtime" :class="{danger:recording}" :disabled="!connected&&!recording" @click="send('record')"><CircleDot/>{{recording?'停止记录':'开始记录'}}</button>
   <button v-if="terminal&&!connected" class="primary" form="terminal-config" :disabled="portMissing" @click="validateConnection"><Plug/>连接</button>
   <button v-else :class="{primary:!connected}" @click="connected?send('disconnect'):config.kind==='can'&&config.backend==='auto'&&hardware.filter(a=>a.available).length>1?open('连接设置'):send('connect',{config})"><Unlink v-if="connected"/><Plug v-else/>{{connected?'断开':'连接'}}</button></div>
   <nav><button v-for="t in menus" :class="{current:page===t}" @click="tool&&t!==page&&send('stopSchedule');page=t">{{t}}</button></nav>
  </div>
  <div class="content">
   <ModbusDesk v-if="rtu&&page==='调试控制台'" :key="tool" :slave="tool==='tool-slave'" :connected="connected" :reply="result" :bank="bank" :frames="frames"/>
   <template v-if="terminal">
    <section v-show="page==='连接参数'" class="surface settings-pane" @invalid.capture="page='连接参数'">
     <h3><SlidersHorizontal/>{{tool==='tool-can'?'CAN 总线':tool==='tool-serial'?'串口':'网络'}}连接参数</h3>
     <p class="muted">{{connected?'已连接，断开后可修改参数。':'设置后可直接连接，连接成功后自动返回调试控制台。'}}</p>
    <Connection :key="tool+session" @draft="draftConfig=$event" @missing="portMissing=$event" inline :connected="connected" v-bind="{hardware,scanNote,tool,presets,defaults,config,ports}"/>
    <div class="bound" v-if="connected&&tool==='tool-network'&&state.localEndpoint">本地端点<strong>{{state.localEndpoint}}</strong>
    <template v-if="config.kind==='server'">在线客户端 · {{state.peers?.length||0}}<code v-for="p in state.peers">{{p}}</code></template></div>
    <div class="flex actions"><button type="button" @click="page='调试控制台'">返回控制台</button>
    <button v-if="!connected" class="primary" form="terminal-config" :disabled="portMissing"><Plug/>应用并连接</button>
    <button v-else @click="send('disconnect')"><Unlink/>断开连接</button></div>
    </section>
   <DebugTerminal v-show="page==='调试控制台'" :key="tool" :config="connected?config:draftConfig||config" v-bind="{connected,frames,rx,tx,mapped}" :peers="state.peers" :scheduled="state.scheduled" :sent-count="state.sentCount" @clear="frames=[]"/>
   </template>
   <Overview :device-state="deviceState" v-if="page==='运行概览'" :key="session" v-bind="{profile,values,cells,history,tick,connected,recording,source,last}"/>
   <Parameters v-else-if="page==='参数配置'||page==='CANopen'" v-bind="{runtime,config,connected,reply,entries}"/>
   <section v-else-if="page==='信号数据'" class="surface">
    <h3>信号数据 · {{profile.signals.length}} 项</h3><Analysis :key="session" v-bind="{profile,history,runtime}"/>
    <table><thead><tr><th>名称</th><th>当前值</th><th>单位</th><th>偏移</th><th>格式</th><th>比例</th></tr></thead><tbody><tr v-for="(s,i) in profile.signals"><td>{{s.name}}</td><td>{{fmt(values[i])}}</td><td>{{s.unit}}</td><td>{{s.offset}}</td><td>{{s.type}}</td><td>{{s.scale}}</td></tr></tbody></table>
    <p v-if="cells.length">单体电压 (V)</p><div class="cellgrid"><span v-for="(n,i) in cells">#{{i+1}}　{{n.toFixed(3)}}</span></div>
   </section>
   <section v-else-if="page==='报文监控'&&!runtime" class="surface">
    <div class="flex"><h3><Terminal/>报文监控</h3><span class="spacer"/><input v-model.trim="filter" placeholder="筛选方向、ID 或数据"><button @click="frozen=frozen?null:frames"><Play v-if="frozen"/><Pause v-else/>{{frozen?'继续':'暂停'}}</button><button @click="frames=[];frozen=null">清空</button><button @click="send('saveLog')">另存报文</button><button v-if="config.kind==='can'" @click="send('importMap')">导入 DBC / EDS</button></div>
    <div v-if="!profile.sdk" class="flex row"><input v-if="config.kind==='can'" v-model="canId" aria-label="CAN ID" placeholder="CAN ID (HEX)"><input class="spacer" v-model="sendHex" placeholder="十六进制数据，例如 01 03 00 00"><button class="primary" :disabled="!connected||config.kind==='demo'" @click="transmit">发送</button></div>
    <div class="cellgrid"><span v-for="(n,k) in mapped">{{k}}　{{fmt(n)}}</span></div>
    <small>缓存最近 2,000 条，显示最新 200 条匹配报文</small>
    <table><thead><tr><th>时间</th><th>方向</th><th>标识</th><th>数据 (HEX)</th></tr></thead><tbody><tr v-for="f in shown"><td>{{f.time}}</td><td>{{f.dir}}</td><td>{{f.id}}</td><td><code>{{f.hex}}</code></td></tr></tbody></table>
   </section>
   <section v-else-if="page==='数据记录'||page==='事件记录'" class="surface">
    <div v-if="page==='数据记录'&&!runtime"><div class="flex"><h3>数据记录</h3><span class="spacer"/><button @click="send('openLog')">打开记录目录</button><button v-if="!profile.sdk" @click="send('replay')">回放 CSV</button><button @click="send('saveLog')">另存报文</button></div><p>{{logPath||'点击“开始记录”保存实时数据。'}}</p></div>
    <h3>事件记录</h3><p v-if="!logs.length" class="muted">暂无事件</p><p v-for="msg in logs">{{msg}}</p>
   </section>
  </div>
 </main>
</div>
<div v-else class="loading">正在加载设备…</div>
<footer v-if="home" class="flex"><span><Radio/>BusStudio {{version}}</span><span class="spacer"/><span>{{devices.length}} 台设备</span></footer>
<footer v-else class="flex" title="当前页面每秒接收的报文数"><span><ArrowDown/> RX {{rx}} fps</span><span><ArrowUp/> TX {{tx}} fps</span><span class="spacer"/>{{clock}}</footer>
<dialog ref="modal" @close="dialog=''">
 <div class="flex modalhead"><h3>{{dialog}}</h3><span class="spacer"/><button class="flat" @click="close"><X/></button></div>
 <Connection :sdk-device="!!profile?.sdk" :classic-only="profile?.sdk?.classicOnly" :hardware="hardware" :scan-note="scanNote" :tool="tool" :presets="presets" :defaults="defaults" v-if="dialog==='连接设置'" :config="config" :ports="ports" @close="close"/>
 <div v-if="dialog==='设置'" class="stack">
 <label>显示主题<select v-model="theme"><option value="system">跟随系统</option><option value="light">亮色</option><option value="dark">暗色</option></select></label>
 <button v-if="!home" @click="dialog='连接设置'"><Link2/>连接设置</button>
 <button @click="close();send('update')"><Download/>检查更新</button>
 <small>BusStudio {{version}} · {{runtime?'设备专版':'通用工作台'}}</small>
 </div>
 <div v-if="dialog==='诊断'&&!runtime" class="stack"><button @click="close();page='报文监控'"><PanelTop/>报文监控</button><button @click="close();page='数据记录'"><Database/>数据记录</button></div>
 <form v-if="dialog==='导出专版'" class="stack" @submit.prevent="close();send('export',{name:product,id:target})">
 <label>选择设备<select v-model="target" @change="product=profiles.find(d=>d.id===target)?.title"><option v-for="d in devices" :value="d.id">{{d.title}}</option></select></label>
 <label>产品名称<input v-model.trim="product" required maxlength="60"></label>
 <small>专版启动后直接进入所选设备，默认只读。</small>
 <button class="primary" :disabled="!product">选择导出目录</button>
 </form>
 <small v-if="notice">{{notice}}</small>
</dialog>
<button v-if="notice" class="toast" @click="notice=''">{{notice}}</button>
</template>
