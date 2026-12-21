const {createApp,ref,computed}=Vue
createApp({
 setup(){
  const connected=ref(false),bus=ref({}),filter=ref('全部'),chosen=ref([]),modal=ref(),targets=ref([]),voltage=ref(''),current=ref('')
  const preview=computed(()=>!!bus.value.preview)
  const running=computed(()=>!!bus.value.running&&connected.value)
  const modules=computed(()=>running.value?bus.value.modules||[]:[])
  const online=computed(()=>modules.value.filter(x=>x.online))
  const fresh=computed(()=>online.value.filter(x=>x.fresh))
  const available=computed(()=>online.value.filter(x=>x.ready).map(x=>x.address))
  const busy=computed(()=>!running.value||preview.value||bus.value.readOnly||bus.value.scanning||bus.value.busy)
  const names=['输出短路',null,'内部通信故障','输入或母线异常','休眠','放电异常',null,null,
    null,'模块故障','保护','风扇故障','过温','输出过压',null,'通信中断',
    '限功率','地址重复','严重不均流','输入缺相','输入不平衡','输入欠压','输入过压',null]
  const issues=m=>names.filter((label,i)=>label&&(m.flags&(1<<i)))
  const alarms=computed(()=>online.value.filter(m=>issues(m).length).length)
  const shown=computed(()=>modules.value.filter(m=>filter.value==='全部'||(filter.value==='在线'?m.online:filter.value==='离线'?!m.online:m.online&&issues(m).length)))
  const pad=n=>String(n).padStart(2,'0')
  const num=n=>Number.isFinite(n)?n.toFixed(3):'—'
  const sum=f=>num(Math.round(fresh.value.reduce((n,x)=>n+f(x),0)*1e6)/1e6+1e-10)
  BusStudio.subscribe(s=>{
    connected.value=(s.connected||s.device?.preview)&&s.source==='can'
    bus.value=s.device||{}
    chosen.value=chosen.value.filter(a=>available.value.includes(a))
    if(!running.value)modal.value?.close()
  })
  function control(action){BusStudio.command(action)}
  function open(ids){
    targets.value=[...ids];voltage.value='';current.value=''
    modal.value.showModal()
  }
  const warning=computed(()=>{
    for(const a of targets.value){
      const m=modules.value.find(x=>x.address===a)
      if(!m?.ready)return '模块 '+pad(a)+' 的状态或能力数据已失效，请重新选择'
      if(voltage.value!==''&&(voltage.value<m.minV||voltage.value>m.maxV))return '模块 '+pad(a)+' 电压范围为 '+m.minV+'–'+m.maxV+' V'
      if(current.value!==''&&(current.value<=0||current.value>m.maxA))return '模块 '+pad(a)+' 限流需大于 0 且不超过 '+m.maxA+' A'
      if(voltage.value*current.value>m.watts)return '超过模块 '+pad(a)+' 的额定功率 '+m.watts+' W'
    }
    return ''
  })
  function submit(){
    if(warning.value||busy.value||!targets.value.length)return
    BusStudio.command('set',{addresses:[...targets.value],mv:Math.round(voltage.value*1000),ma:Math.round(current.value*1000)})
    modal.value.close()
  }
  return {connected,bus,filter,chosen,modal,targets,voltage,current,preview,running,modules,online,fresh,available,busy,issues,alarms,shown,pad,num,sum,control,open,warning,submit}
 }
}).mount('#station')
