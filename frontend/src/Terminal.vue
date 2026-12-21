<script setup lang="ts">
import {computed,ref,shallowRef,watch,nextTick} from 'vue'
import {ArrowDownLeft,ArrowUpRight,Pause,Play,Send,Copy,Trash2,Plus,Timer,Square,Download,FileUp,Save,Terminal as ConsoleIcon,Radio} from 'lucide-vue-next'
import {send,fmt,type Frame,type Config} from './bridge'
import {packet,blank,bytes,spaced,type Command} from './TerminalCodec'
const p=defineProps<{config:Config,connected:boolean,frames:Frame[],rx:number,tx:number,
  peers?:string[],scheduled?:boolean,sentCount?:number,mapped?:Record<string,number>}>()
const emit=defineEmits(['clear'])
const can=computed(()=>p.config.kind==='can')
const network=computed(()=>!can.value&&p.config.kind!=='serial')
const server=computed(()=>p.config.kind==='server')
const family=computed(()=>can.value?'can':network.value?'net':'serial')
const frozen=shallowRef<Frame[]|null>(null), selection=shallowRef<Frame>()
const inbox=computed(()=>frozen.value??p.frames)
const direction=ref(''),needle=ref(''),idText=ref(''),frameType=ref(''),rxMode=ref('HEX'),stream=ref(false)
const peer=ref(''),interval=ref(1000),count=ref(0),error=ref(''),tip=ref(''),idx=ref(0),batch=ref(false)
const commands=ref<Command[]>([])
const current=computed(()=>commands.value[idx.value])
const hexId=computed({
 get:()=>current.value.id.replace(/^0x/i,'').toUpperCase(),
 set:(s:string)=>{current.value.id=s.trim().replace(/^0x/i,'').toUpperCase()}
})
const splitKey='busstudio:terminal:sendHeight'
const sendHeight=ref(46)
function resize(percent:number){
 sendHeight.value=Math.max(32,Math.min(65,Math.round(percent)))
 try{localStorage.setItem(splitKey,String(sendHeight.value))}catch{}
}
try{const saved=Number(localStorage.getItem(splitKey));if(saved>=32&&saved<=65)sendHeight.value=saved}catch{}
function drag(e:PointerEvent){
 const el=e.currentTarget as HTMLElement
 if(!el.hasPointerCapture(e.pointerId))return
 const box=el.parentElement!.getBoundingClientRect()
 resize((box.bottom-e.clientY)*100/box.height)
}
const key=()=> 'busstudio:commands:v1:'+family.value
function load(){
  let saved:Command[]=[]
  try{
    const source=JSON.parse(localStorage.getItem(key())||'[]')
    if(Array.isArray(source))saved=source.slice(0,32).filter(x=>typeof x?.data==='string'&&typeof x?.id==='string').map(x=>({...blank(can.value),...x}))
  }catch{}
  idx.value=0;commands.value=saved.length?saved:[blank(can.value)]
  rxMode.value=can.value?'HEX':'UTF-8';peer.value='';batch.value=false
  frozen.value=null;selection.value=undefined;stream.value=false
}
watch(family,load,{immediate:true})
watch(()=>p.connected,()=>{peer.value='';frozen.value=null;selection.value=undefined;error.value=''})
watch(()=>p.peers,peers=>{
  if(peer.value&&!peers?.includes(peer.value))error.value='所选客户端已断开，请重新选择发送目标'
})
let timeout=0
function hint(msg:string){
  error.value='';tip.value=msg;window.clearTimeout(timeout)
  timeout=window.setTimeout(()=>tip.value='',3000)
}
function save(){
  try{localStorage.setItem(key(),JSON.stringify(commands.value));hint('已将本组指令保存到本机')}
  catch{error.value='本机存储空间不足'}
}
function add(){
  if(commands.value.length>=32)return
  commands.value.push({...current.value,title:'',data:'',enabled:true})
  idx.value=commands.value.length-1
}
function drop(){
  if(commands.value.length===1){commands.value[0]=blank(can.value);return}
  const i=idx.value;idx.value=Math.max(0,i-1);commands.value.splice(i,1)
}
const idOf=(f:Frame)=>String(f.id).split(' ')[0]
const filterId=computed(()=>{
  if(!can.value||!idText.value.trim())return null
  const a=idText.value.trim().replace(/0x/gi,'').split('-')
  if(a.length>2||!a.every(x=>/^[\da-f]{1,8}$/i.test(x)))return false
  const start=parseInt(a[0],16),end=parseInt(a.at(-1)!,16)
  return start<=end&&end<=0x1fffffff?[start,end]:false
})
const decoder=computed(()=>new TextDecoder(rxMode.value==='GBK'?'gbk':'utf-8'))
function display(f:Frame){
  if(can.value||rxMode.value==='HEX')return spaced(f.hex)
  return decoder.value.decode(bytes(f.hex))
}
const filterPeer=ref('')
watch(()=>p.config.kind,()=>{stream.value=false;direction.value='';filterPeer.value='';peer.value=''})
const result=computed(()=>{
  const term=needle.value.trim().toLowerCase()
  const compact=term.replace(/\s+/g,'')
  const ids=filterId.value
  return inbox.value.filter(f=>{
    if(server.value&&filterPeer.value&&String(f.id)!==filterPeer.value)return false
    if(direction.value&&f.dir!==direction.value)return false
    if(ids===false)return false
    if(ids){
      const id=parseInt(idOf(f),16)
      if(!Number.isFinite(id)||id<ids[0]||id>ids[1])return false
    }
    const tag=String(f.id)
    if(can.value&&frameType.value&&!tag.includes(frameType.value))return false
    return !term||tag.toLowerCase().includes(term)||f.hex.toLowerCase().includes(compact)||
      (!can.value&&rxMode.value!=='HEX'&&display(f).toLowerCase().includes(term))
  })
})
const limit=ref(200)
const visible=computed(()=>result.value.slice(0,limit.value))
const group=ref(true),asText=ref(true),timestamps=ref(true),follow=ref(true),viewport=ref<HTMLElement>()
const serial=computed(()=>!can.value&&!network.value)
const textMode=computed(()=>serial.value&&asText.value&&!stream.value)
const summary=computed(()=>{
 const byId=new Map<string,{frame:Frame,n:number,period:string}>()
 if(can.value&&group.value)for(const f of result.value){
  const key=f.dir+' '+String(f.id).replace(/ DLC=.*/,'')
  const row=byId.get(key)
  if(!row){byId.set(key,{frame:f,n:1,period:'—'});continue}
  if(++row.n===2){
   const t=(s:string)=>Date.parse('2000-01-01T'+s+'Z')
   const ms=(t(row.frame.time)-t(f.time)+86400000)%86400000
   row.period=Number.isFinite(ms)?String(ms):'—'
  }
 }
 return [...byId.values()].sort((a,b)=>parseInt(idOf(a.frame),16)-parseInt(idOf(b.frame),16)).slice(0,limit.value)
})
watch([visible,stream,textMode,follow],async()=>{
 if(!follow.value||!stream.value&&!textMode.value)return
 await nextTick()
 if(viewport.value)viewport.value.scrollTop=viewport.value.scrollHeight
})
const streamText=computed(()=>{
  const dec=new TextDecoder(rxMode.value==='GBK'?'gbk':'utf-8')
  let out=''
  for(const f of [...visible.value].reverse()){
    if(f.dir!=='RX')continue
    out+=rxMode.value==='HEX'?spaced(f.hex)+' ':dec.decode(bytes(f.hex),{stream:true})
  }
  return out
})
const totals=computed(()=>{
  let rx=0,tx=0,rb=0,tb=0
  for(const f of result.value){
    if(f.dir==='RX'){rx++;rb+=f.hex.length/2}else{tx++;tb+=f.hex.length/2}
  }
  return {rx,tx,rb,tb}
})
const info=computed(()=>{
 try{
   const data=packet(current.value,p.config.kind,p.config.fd,peer.value)
   return data.remote?'远程请求 · DLC '+data.dlc:data.hex.length/2+' 字节'
 }catch(e){return (e as Error).message}
})
async function copy(){
 const text=stream.value?streamText.value:selection.value?display(selection.value):visible.value.map(f=>[f.time,f.dir,f.id,display(f)].join('\t')).join('\n')
 try{await navigator.clipboard.writeText(text);hint('已复制到剪贴板')}catch{error.value='无法写入剪贴板，请手动选择复制'}
}
function use(f:Frame){
  const c=current.value
  c.mode='HEX';c.data=spaced(f.hex);c.ending='none'
  if(can.value){
    c.id=idOf(f).replace(/^0x/i,'')
    c.extended=String(f.id).includes('EXT')||parseInt(c.id,16)>0x7ff
    c.remote=String(f.id).includes('RTR')
    c.dlc=Number(String(f.id).match(/DLC[= :]*(\d+)/)?.[1]??0)
  }
  if(server.value&&p.peers?.includes(String(f.id)))peer.value=String(f.id)
  hint('已载入发送区')
}
function transmit(cyclic:boolean){
  try{
    if(!p.connected||p.scheduled)return
    if(server.value&&peer.value&&!p.peers?.includes(peer.value))throw Error('目标已断开，请重新选择')
    if(cyclic&&(!Number.isInteger(interval.value)||interval.value<10||interval.value>60000||!Number.isInteger(count.value)||count.value<0||count.value>1000000))
      throw Error('间隔应为 10–60000 毫秒，轮数为 0–1000000 的整数')
    const items=commands.value.flatMap((c,i)=>{
      if(batch.value?!c.enabled:i!==idx.value)return []
      try{return [packet(c,p.config.kind,p.config.fd,peer.value)]}
      catch(e){throw Error('第 '+(i+1)+' 条 · '+(e as Error).message)}
    })
    if(!items.length)throw Error('请勾选至少一条指令')
    const target=server.value?(peer.value||'全部 TCP 客户端'):p.config.kind==='serial'?p.config.serialPort:can.value?'CAN 通道 '+p.config.channel:p.config.host+':'+p.config.port
    if(!cyclic&&items.length>1&&(!Number.isInteger(interval.value)||interval.value<10||interval.value>60000))throw Error('请检查发送间隔')
    if((cyclic||items.length>1||server.value&&!peer.value)&&!confirm('确认向 '+target+' 发送 '+items.length+' 条指令，'+(cyclic?(count.value?count.value+' 轮':'持续循环'):'单轮')+'，间隔 '+interval.value+' ms？'))return
    error.value=''
    if(cyclic||items.length>1)send('schedule',{items,interval:interval.value,count:cyclic?count.value:1})
    else send('send',items[0])
  }catch(e){error.value=(e as Error).message}
}
</script>
<template>
<div class="terminal" :style="{'--send-height':sendHeight+'%'}">
<section class="surface monitor">
  <div class="line bar">
    <h3><Radio/>{{can?'总线监视':network?'网络会话':'串口终端'}}</h3>

    <div class="push"/>
    <button v-if="can" @click="send('importMap')"><FileUp/>导入 DBC</button>
    <button @click="frozen=frozen?null:frames"><Play v-if="frozen"/><Pause v-else/>{{frozen?'继续':'暂停'}}</button>
    <button title="复制选中报文或当前显示区" @click="copy"><Copy/>复制</button>
    <button title="另存近期原始报文为 CSV" @click="send('saveLog')"><Download/>另存</button>
    <button title="清空监视区，不影响文件记录" @click="emit('clear');frozen=null;selection=undefined"><Trash2/>清空</button>
  </div>
  <div class="line filter">
    <div class="switch" v-if="can"><button :class="{active:group}" @click="group=true">按 ID 汇总</button><button :class="{active:!group}" @click="group=false">逐帧</button></div>
    <div class="switch" v-if="serial"><button :class="{active:asText}" @click="asText=true">文本</button><button :class="{active:!asText}" @click="asText=false;stream=false;direction=''">列表</button></div>
    <select v-model="direction" aria-label="方向" :disabled="stream"><option value="">全部方向</option><option value="RX">接收</option><option value="TX">发送</option></select>
    <template v-if="can">
      <input v-model="idText" class="idfilter" :class="{invalid:filterId===false}" placeholder="0x123 或 0x100-0x1FF" title="以十六进制输入 CAN ID 或范围">
      <select v-model="frameType" aria-label="帧类型"><option value="">全部帧</option><option value="STD">标准帧</option><option value="EXT">扩展帧</option><option value="FD">CAN FD</option><option value="RTR">远程帧</option></select>
    </template>
    <template v-else>
      <select v-model="rxMode" aria-label="接收显示"><option>HEX</option><option>UTF-8</option><option>GBK</option></select>
      <label v-if="textMode"><input type="checkbox" v-model="timestamps">时间戳</label>
      <label v-if="serial&&asText||config.kind==='tcp'"><input type="checkbox" v-model="stream" @change="direction=stream?'RX':''">连续接收</label>
      <label v-if="stream||textMode"><input type="checkbox" v-model="follow">跟随</label>
    </template>
    <select v-if="server" v-model="filterPeer" aria-label="筛选客户端"><option value="">全部客户端</option><option v-for="a in peers" :value="a">{{a}}</option></select>
    <input type="search" class="grow" v-model="needle" :placeholder="network?'筛选对端、HEX 或文本':'筛选标识或数据'">
    <select v-model.number="limit" aria-label="显示上限"><option v-for="n in [100,200,500,2000]" :value="n">最近 {{n}} 条</option></select>
  </div>
  <div v-if="can&&mapped&&Object.keys(mapped).length" class="mapped"><span v-for="(value,k) in mapped">{{k}} <b>{{fmt(value)}}</b></span></div>
  <div class="viewport" ref="viewport">
    <pre v-if="stream">{{streamText}}</pre>
    <div class="console" v-else-if="textMode">
     <div v-for="f in [...visible].reverse()" :class="f.dir" @dblclick="use(f)"><time v-if="timestamps">{{f.time}}</time><b>{{f.dir==='RX'?'收':'发'}}</b><code>{{display(f)}}</code></div>
    </div>
    <table v-else-if="can&&group" class="summary">
     <thead><tr><th>CAN ID</th><th>方向</th><th>帧类型</th><th>字节</th><th>最新数据 · HEX</th><th title="最近两帧的时间差">周期 ms</th><th title="当前筛选缓存内的报文数">次数</th></tr></thead>
     <tbody><tr v-for="{frame:f,n,period} in summary" :class="{chosen:selection===f}" @click="selection=f" @dblclick="use(f)">
      <td>{{idOf(f)}}</td><td :class="f.dir">{{f.dir}}</td><td>{{String(f.id).slice(idOf(f).length).trim()}}</td><td>{{f.hex.length/2}}</td><td>{{display(f)}}</td><td>{{period}}</td><td>{{n}}</td>
     </tr></tbody>
    </table>
    <table v-else>
      <thead><tr><th>时间</th><th>方向</th><th>{{can?'CAN ID':network?'通信端点':'通道'}}</th><th v-if="can">帧信息</th><th>字节</th><th>数据 · {{can?'HEX':rxMode}}</th></tr></thead>
      <tbody><tr v-for="f in visible" :class="{chosen:selection===f}" @click="selection=selection===f?undefined:f" @dblclick="use(f)">
        <td>{{f.time}}</td><td><span :class="f.dir"><ArrowDownLeft v-if="f.dir==='RX'"/><ArrowUpRight v-else/>{{f.dir}}</span></td>
        <td>{{can?idOf(f):f.id}}</td><td v-if="can" class="flags">{{String(f.id).slice(idOf(f).length).trim()||'—'}}</td>
        <td>{{f.hex.length/2}}</td><td>{{display(f)}}</td>
      </tr></tbody>
    </table>
    <div class="waiting" v-if="!visible.length"><ConsoleIcon/>{{filterId===false?'请检查 ID 范围':inbox.length?'没有匹配的数据':connected?'通道已连接，等待报文':'连接通道后开始接收'}}</div>
  </div>
  <div class="line bottom"><span class="RX">RX {{totals.rx}} 条 · {{totals.rb}} B</span><span class="TX">TX {{totals.tx}} 条 · {{totals.tb}} B</span>
    <div class="push"/><span v-if="frozen">显示已暂停，采集继续</span><span v-else>{{can&&group?summary.length+' 组 · '+result.length+' 帧':visible.length+' / '+result.length+' 条匹配'}}</span>
    <button v-if="selection&&!stream" @click="use(selection)">载入发送区</button><span v-else-if="!stream">双击报文可复用</span>
  </div>
</section>
<div class="split" role="separator" tabindex="0" aria-label="调整发送区高度" aria-orientation="horizontal" :aria-valuenow="sendHeight" aria-valuemin="32" aria-valuemax="65"
 title="拖动调整发送区高度，双击恢复默认" @pointerdown.prevent="($event.currentTarget as HTMLElement).setPointerCapture($event.pointerId)" @pointermove="drag"
 @keydown.up.prevent="resize(sendHeight+3)" @keydown.down.prevent="resize(sendHeight-3)" @dblclick="resize(46)"></div>
<section class="surface composer">
  <div class="line bar">
    <h3><Send/>{{can?'发送帧':network?'发送数据':'发送区'}}</h3>
    <select v-if="server" aria-label="发送目标" v-model="peer">
      <option value="">广播到所有客户端 ({{peers?.length||0}})</option>
      <option v-for="addr in peers" :value="addr">{{addr}}</option>
    </select>
    <label><input type="checkbox" v-model="batch">按勾选顺序发送</label>
    <div class="push"/><button title="保存指令到本机" @click="save"><Save/>保存指令</button>
    <button :disabled="commands.length>=32" @click="add"><Plus/>新增</button><button @click="drop">移除</button>
  </div>
  <div class="editor">
    <div class="queue">
      <div v-for="(cmd,i) in commands" :class="{active:i===idx}">
        <input v-if="batch" type="checkbox" v-model="cmd.enabled" :aria-label="'启用指令 '+(i+1)">
        <button class="flat" @click="idx=i"><small>{{can?'0x'+cmd.id.replace(/^0x/i,'').toUpperCase():String(i+1).padStart(2,'0')}}</small><span>{{cmd.title||cmd.data||'未命名指令'}}</span></button>
      </div>
    </div>
    <div class="payload">
      <div class="line">
        <input class="grow" v-model="current.title" placeholder="指令名称（可选）" maxlength="48">
        <template v-if="can">
          <label>CAN ID<span class="id-box"><b>0x</b><input class="canid" aria-label="CAN ID" spellcheck="false" placeholder="123" v-model="hexId" maxlength="10"></span></label>
          <select v-model="current.extended" aria-label="帧格式"><option :value="false">标准帧</option><option :value="true">扩展帧</option></select>
          <label v-if="!config.fd"><input type="checkbox" v-model="current.remote">远程帧</label>
          <span v-else>CAN FD</span>
        </template>
        <template v-else>
          <select v-model="current.mode" aria-label="发送编码"><option>HEX</option><option>UTF-8</option><option>GBK</option><option>ASCII</option></select>
          <select v-model="current.ending" aria-label="行结束符"><option value="none">不追加换行</option><option value="crlf">追加 CRLF</option><option value="cr">追加 CR</option><option value="lf">追加 LF</option></select>
        </template>
      </div>
      <label v-if="can&&current.remote" class="remote">请求长度 DLC<input type="number" v-model.number="current.dlc" min="0" max="8"><button @click="current.remote=false">切回数据帧</button></label>
      <textarea v-else v-model="current.data" spellcheck="false" :placeholder="current.mode==='HEX'?'十六进制字节，例如 01 03 00 00':'输入文本，按 Ctrl + Enter 发送'" @keydown.ctrl.enter.prevent="transmit(false)"></textarea>
    </div>
  </div>
  <div class="line bottom">
    <span :class="{warning:error}">{{error||tip||(scheduled?'正在循环 · 已发送 '+(sentCount||0)+' 条':info)}}</span><div class="push"/>
    <label>间隔<input v-model.number="interval" type="number" min="10" max="60000">ms</label>
    <label>轮数<input v-model.number="count" type="number" min="0" max="1000000" title="0 表示持续循环"></label>
    <button v-if="scheduled" class="danger" @click="send('stopSchedule')"><Square/>停止发送</button>
    <button v-else :disabled="!connected" @click="transmit(true)"><Timer/>{{count===0?'持续循环':'定时发送'}}</button>
    <button class="primary" :disabled="!connected||scheduled" @click="transmit(false)"><Send/>{{batch?'发送一轮':'发送'}}</button>
  </div>
</section>
</div>
</template>
<style scoped>
.terminal{height:100%;display:grid;grid-template-rows:minmax(260px,1fr) auto;gap:12px;min-width:0}
.monitor,.composer{padding:0;overflow:hidden;display:flex;flex-direction:column;min-width:0}
.monitor{min-height:260px}
.line,label,.rate,.RX,.TX,.queue>div{display:flex;gap:8px;align-items:center}
.line{flex-wrap:wrap}.line,.queue{font-size:13px}.bar,.filter,.bottom{padding:10px 15px}
.push{flex:1}.grow{min-width:100px;flex:1}
.terminal button,.terminal input,.terminal select{padding:5px 9px;font-size:13px;min-height:30px}
.terminal input[type=checkbox]{margin:0;min-height:0;accent-color:var(--brand)}
.terminal svg{width:15px;height:15px}
.terminal input[type=number]{width:82px}
.line label,.rate,.bottom,.flags,.waiting{color:var(--muted)}
.line label,.rate,.bottom{font-size:12px}.line label{gap:5px}
.filter{padding-top:0}.filter input,.filter select,.payload input,.payload select,.bottom input{background:var(--bg)}
.idfilter{width:158px}.canid{width:108px}.filter .invalid{border-color:var(--red)}
.mapped{padding:6px 14px 12px;display:flex;flex-wrap:wrap;gap:12px;font-size:13px;overflow:auto;max-height:90px}.mapped b,.rate span:first-child,.RX{color:var(--brand)}.rate span:last-child,.TX{color:var(--blue)}
.viewport{flex:1;overflow:auto;border-block:1px solid var(--line);position:relative;min-height:80px}
table{margin:0;border-spacing:0;border-collapse:separate}
thead{position:sticky;top:0;z-index:1}
th,td{padding:7px 12px;font-size:12px}
td,textarea,pre{font:13px/1.45 Consolas,'Microsoft YaHei UI',monospace}
td:not(:last-child){width:1%}
td:last-child,pre,.flags{white-space:pre-wrap;overflow-wrap:anywhere}
td.flags{min-width:130px;max-width:245px;font-size:12px}
pre{padding:0 14px}.chosen td{background:var(--soft)}.TX,.RX{gap:4px;font-weight:600}
.waiting{display:flex;align-items:center;justify-content:center;gap:10px;position:absolute;inset:33px 0 0}
.waiting svg{width:22px;height:22px}.monitor .bottom{min-height:39px;padding:4px 15px;gap:18px}
.editor{display:grid;grid-template-columns:minmax(130px,18%) 1fr;padding:0 15px;gap:12px}
.queue{height:106px;overflow-y:auto;border:1px solid var(--line);border-radius:8px;padding:3px}
.queue>div{gap:2px;padding-left:6px;border-radius:5px}
.queue button{flex:1;min-width:0;justify-content:start;padding-left:4px}
.queue button span{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.payload{display:flex;flex-direction:column;gap:7px;min-width:0}
.payload textarea{resize:vertical;min-height:66px;flex:1;border-radius:8px}
.warning{color:var(--red)}.remote{align-self:center;margin:auto}
@media(max-width:1070px){.line{gap:6px}.editor{grid-template-columns:135px 1fr}.bar,.bottom,.filter{padding-inline:10px}.rate{display:none}.terminal button{padding-inline:7px}}
@media(max-height:790px){.bar,.bottom{padding-block:6px}.queue{height:88px}.payload textarea{min-height:50px}.terminal{gap:8px;grid-template-rows:minmax(220px,1fr) auto}.monitor{min-height:220px}}
.terminal{gap:0;grid-template-rows:minmax(230px,1fr) auto;container-type:inline-size}
.terminal .surface{border-radius:9px 9px 0 0;box-shadow:none}
.terminal .composer{border-radius:0 0 9px 9px;border-top:0}
.monitor .bottom{background:var(--bg);min-height:32px;border-bottom:1px solid var(--line)}
.bar h3{font-size:14px}.terminal .bar>button{background:transparent;border-color:transparent;padding:4px 6px}.terminal .bar>button:hover{background:var(--soft)}
.line.filter{gap:6px}.line.filter input,.line.filter select{font-size:12px}
.switch{display:flex;background:var(--bg);padding:2px;border-radius:6px}
.switch button{border:0;background:transparent;color:var(--muted);font-size:12px;min-height:26px;padding:4px 9px}
.switch .active{background:var(--panel);box-shadow:0 1px 4px #1421341a;color:var(--brand);font-weight:600}
.console{padding:8px 12px;font:13px/1.6 Consolas,monospace}.console>div{align-items:baseline;gap:12px;padding:2px 0;font-weight:400}
.console time{color:var(--muted)}.console code{overflow-wrap:anywhere;white-space:pre-wrap;min-width:0}.console b{flex:none}
.summary td{width:auto;white-space:nowrap}.summary td:nth-child(5){width:100%;white-space:pre-wrap;overflow-wrap:anywhere;min-width:100px}.summary td:nth-child(2){display:table-cell}
th{background:var(--bg);white-space:nowrap}td,th{padding:6px 9px}
@container(max-width:820px){.bar,.filter,.bottom{padding-inline:10px}.monitor .bottom{gap:8px}.terminal button{font-size:12px;padding-inline:6px}.terminal input[type=number]{width:68px}.idfilter{width:125px}.editor{padding-inline:10px;grid-template-columns:118px minmax(0,1fr)}.terminal .bar button svg{display:none}.line{gap:5px}.terminal select{padding-inline:5px}.filter .grow{min-width:85px}.monitor .bottom>span:last-child{display:none}}
.terminal{min-height:485px;grid-template-rows:minmax(218px,1fr) 12px clamp(235px,var(--send-height),calc(100% - 230px))}
.terminal .monitor,.terminal .composer{border:1px solid var(--line);border-radius:10px;min-height:0}
.split{cursor:row-resize;touch-action:none;display:grid;place-items:center;user-select:none}
.split:after{content:'';width:58px;height:4px;background:var(--line);border-radius:4px}
.split:hover:after,.split:focus-visible:after,.split:active:after{background:var(--brand)}
.composer{overflow:auto}.composer .editor{flex:1;min-height:130px;grid-template-columns:clamp(205px,24%,380px) minmax(0,1fr);gap:16px}
.composer .queue{height:auto;min-height:0;overflow:auto;padding:6px;display:flex;flex-direction:column;gap:4px}
.queue>div{flex:none}.composer .queue button{font-size:15px;min-height:38px;gap:12px}.queue small{font:600 14px Consolas;color:var(--brand)}
.composer .bar h3{font-size:16px}.composer .bar button,.composer .bottom button{font-size:14px;min-height:34px}
.composer .payload{gap:10px;min-height:0}.composer .payload textarea{font-size:16px;padding:12px 14px;line-height:1.6;resize:none;min-height:75px}
.composer .payload input,.composer .payload select{height:36px;font-size:14px}
.composer .line label{font-size:13px}.composer .bottom .primary{min-width:104px}
.id-box{display:flex;align-items:center;padding-left:11px;border:1px solid var(--line);border-radius:6px;background:var(--bg);gap:1px}
.id-box b{color:var(--brand);font:600 16px Consolas}
.id-box:focus-within{outline:2px solid var(--brand)}
.composer .id-box .canid{padding:0 5px 0 0;width:88px;border:none;height:34px;outline:none;font:600 16px Consolas}
.idfilter{width:180px}
@container(max-width:950px){.composer .editor{grid-template-columns:180px minmax(0,1fr);gap:9px}.composer .payload .grow{min-width:80px}.composer .queue button{font-size:13px}.composer .payload input,.composer .payload select{font-size:13px}}
</style>
