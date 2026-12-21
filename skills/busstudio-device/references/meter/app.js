const toggle=document.querySelector('#toggle')
BusStudio.subscribe(s=>{
 const d=s.device||{}
 document.querySelector('#number').textContent=d.value??'—'
 document.querySelector('#status').textContent=d.preview?'样例预览':!s.connected?'等待 UDP 连接':d.message||'已连接'
 toggle.disabled=!s.connected||!!d.preview
 toggle.textContent=d.running?'停止查询':'启动查询'
 toggle.onclick=()=>BusStudio.command(d.running?'stop':'start')
})