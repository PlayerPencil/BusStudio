// Keep transmission transformations independent from the receive view.
export type Command = {
  title:string, data:string, id:string, extended:boolean, remote:boolean, dlc:number,
  mode:string, ending:string, enabled:boolean
}
export const endings:Record<string,string>={none:'',lf:'\n',cr:'\r',crlf:'\r\n'}
export function blank(can:boolean):Command{
  return {title:'',data:'',id:'123',extended:false,remote:false,dlc:0,
    mode:can?'HEX':'UTF-8',ending:'none',enabled:true}
}
let gbk:Map<string,string>|undefined
const byte=(n:number)=>n.toString(16).toUpperCase().padStart(2,'0')
function gbkTable(){
  if(gbk)return gbk
  const decoder=new TextDecoder('gbk')
  gbk=new Map()
  for(let a=129;a<=254;a++){
    for(let b=64;b<=254;b++){
      if(b===127)continue
      const ch=decoder.decode(Uint8Array.of(a,b))
      if(ch.length===1&&ch!=='\uFFFD'&&!gbk.has(ch))gbk.set(ch,byte(a)+byte(b))
    }
  }
  return gbk
}
export function encode(text:string,encoding:string){
  if(encoding==='HEX'){
    const x=text.replace(/0x(?=[\da-f]{2})/gi,'').replace(/[\s,，]+/g,'')
    if(!/^[a-f0-9]*$/i.test(x)||x.length%2)throw Error('HEX 应为完整的十六进制字节')
    return x.toUpperCase()
  }
  if(encoding==='UTF-8')return Array.from(new TextEncoder().encode(text),byte).join('')
  let result=''
  for(const ch of text){
    if(ch.charCodeAt(0)<128)result+=byte(ch.charCodeAt(0))
    else{
      const code=encoding==='GBK'?gbkTable().get(ch):undefined
      if(!code)throw Error(encoding+' 不能表示字符 '+ch)
      result+=code
    }
  }
  return result
}
export function bytes(hex:string){
  const b=new Uint8Array(hex.length/2)
  for(let i=0;i<b.length;i++)b[i]=parseInt(hex.slice(i*2,i*2+2),16)
  return b
}
export const spaced=(hex:string)=>hex.replace(/(..)(?=.)/g,'$1 ')
export function packet(c:Command,kind:string,fd:boolean,peer:string){
  const can=kind==='can',remote=can&&c.remote
  const str=c.id.trim().replace(/^0x/i,'')
  const id=can?parseInt(str,16):0
  if(can&&(!/^[a-f0-9]{1,8}$/i.test(str)||id>(c.extended?0x1fffffff:0x7ff)))
    throw Error(c.extended?'扩展帧 ID 范围 0–1FFFFFFF':'标准帧 ID 范围 0–7FF')
  if(remote&&(fd||!Number.isInteger(c.dlc)||c.dlc<0||c.dlc>8))throw Error('远程帧只支持经典 CAN，DLC 取 0 至 8')
  const hex=remote?'':encode(c.data,can?'HEX':c.mode)+(can?'':encode(endings[c.ending]||'','UTF-8'))
  const size=hex.length/2
  if(!can&&!size)throw Error('请输入发送内容')
  if(can&&size>8&&(!fd||![12,16,20,24,32,48,64].includes(size)))
    throw Error(fd?'FD 允许 0–8、12、16、20、24、32、48、64 字节':'经典 CAN 最多 8 字节')
  if(!can&&size>(['multicast','udp'].includes(kind)?65507:65535))throw Error('单条报文过长')
  return {id,hex,extended:can&&c.extended,remote,dlc:remote?c.dlc:size,peer:kind==='server'?peer:''}
}
