export type SerialChoice={port:string,name:string}
export type Config = {
  handshake?:string,dtr?:boolean,rts?:boolean,deviceIndex?:number,deviceType?:number,timeoutMs?:number,
  kind:string,host:string,port:number,localPort:number,localIp:string,serialPort:string,baud:number,
  parity:string,dataBits:number,stopBits:number,protocol:string,backend:string,channel:number,bitrate:number,fd:boolean,dataBitrate:number,ttl:number
}
export type Signal = {name:string,unit:string,type:string,scale:number,offset:number}
export type Profile = {id:string,title:string,columns:number,signals:Signal[],widgets?:any[],[key:string]:any}
export type Sample = {t:number,v:(number|null)[]}
export type Frame = {time:string,dir:string,id:string|number,hex:string}
export const kinds:Record<string,string> = {demo:'离线模拟',serial:'串口',tcp:'TCP 客户端',server:'TCP 服务端',udp:'UDP 单播 / 广播',multicast:'UDP 组播',can:'CAN 总线'}
export const backends:Record<string,string> = {auto:'自动识别',pcan:'PEAK PCAN',zlg:'周立功 ZLG',zcan:'周立功 USBCANFD-200U',gcan:'广成 GCAN',slcan:'SLCAN',gs_usb:'gs_usb'}
export const bridge=(window as any).chrome?.webview
export function send(type:string,options:Record<string,unknown>={}) {
  if(bridge) bridge.postMessage({type,...JSON.parse(JSON.stringify(options))})
  else window.dispatchEvent(new CustomEvent('preview-command',{detail:{type,...options}}))
}
export function fmt(n:number|null|undefined,digits=4){
  return typeof n==='number'&&Number.isFinite(n)?String(+n.toFixed(digits)):'—'
}
export const time=(n:number)=>new Date(n).toTimeString().slice(0,8)
