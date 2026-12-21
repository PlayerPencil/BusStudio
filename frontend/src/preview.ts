export function preview(receive:(m:any)=>void){
 const profile={id:'battery',title:'电池管理系统',columns:4,signals:['总电压','总电流','最高温度','剩余电量'].map((name,i)=>({name,unit:['V','A','℃','%'][i],scale:1,offset:i*2,type:'u16le'}))}
 receive({type:'init',profile,profiles:[{...profile,kind:"demo",count:4,connected:true}],home:true,runtime:false,connected:true,version:'浏览器预览'})
 let n=0
 setInterval(()=>{
   n++
   receive({type:'data',values:[+(51.24+.04*Math.cos(n/22)).toFixed(2),+(-10.6+.2*Math.sin(n/8)).toFixed(2),29.6,86],cells:Array.from({length:16},(_,i)=>3.202+.005*Math.sin(i+n/40))})
 },100)
 window.addEventListener('preview-command',()=>receive({type:'notice',message:'浏览器预览仅提供模拟数据，请在桌面版中操作。'}))
}
