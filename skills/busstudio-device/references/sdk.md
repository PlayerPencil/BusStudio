# SDK v1 · BusStudio 0.7.0

## 文件和连接

index.html 是正文片段，不写 script、外部 link、CDN 和打包入口。宿主注入 style.css、Vue 3 全局对象、BusStudio 与 app.js。设备页面和 protocol.js 在不同 sandbox 中运行，不能访问父 DOM、文件、存储、网络或 Node。每个代码文件至多 2 MiB，device.json 至多 512 KiB。可选 icon.png ≤256 KiB 且边长 ≤1024。导入选择 index.html。只改页面可热重载。协议、接口或信号变化先断开连接再重载。分页与关闭标签保留通信，断开销毁协议会话。

~~~json
{
 "version":2, "id":"sample", "title":"采集器", "signals":[],
 "connections":[{"kind":"can","backend":"auto","bitrate":250000,"channel":0,"protocol":"raw","fd":false}],
 "sdk":{"version":1,"write":false,"classicOnly":true,"intervalMs":80,
   "warning":"确认总线与设备允许轮询。","options":{"timeoutMs":1200},
   "queries":[{"kind":"can","id":512,"extended":false,"step":1,"count":4,"hex":"0100"}]}
}
~~~

- 仅使用设备实际支持的接口，第一项是默认值。SDK v1 要求 raw，无顶层 poll。can 的 id 用十进制数，extended 指明帧类型，backend 通常 auto。serial 使用 serialPort、baud、parity、dataBits、stopBits。tcp 使用 host、port。server 使用 localIp、port。udp 或 multicast 使用 host、port、localIp、localPort 和可选 ttl。CAN 适配器由工作台选择。SDK 页面不使用 demo，预览单独提供数据。
- 无需 SDK 的普通页面省略 sdk 和 protocol.js，signals 必须有 1–256 个映射。例如 `{"id":"temp","name":"温度","unit":"℃","offset":0,"type":"i16be","scale":0.1,"bias":0}`。支持 u8、i8、u16、i16、u32、i32、f32，多字节加 le 或 be。offset 从零开始，原始值乘 scale 再加 bias。普通设备可用 canId、frameLength、demoHex 或 demoFrames。

## 页面

~~~js
BusStudio.subscribe(s=>{
 const v=s.device?.temperature
 document.querySelector('#temp').textContent=(s.connected||s.device?.preview)&&Number.isFinite(v)?v.toFixed(1)+' ℃':'—'
})
document.querySelector('#read').onclick=()=>BusStudio.command('start')
~~~

订阅返回取消函数，推送 connected、source、time、theme、values、cells、device。device 是 protocol.js 最近一次发布的可结构化克隆对象，初次加载或断开可能为空。command(action,args) 只向当前已连接会话送达，结果由 publish 反馈。请传递普通 JSON 数据，Vue Proxy 先复制。不要在页面直接发送底层报文。

## 协议

protocol.js 顶层定义同步函数 createProtocol(sdk)，返回 {onInit(), onFrame(frame), onTick(now), onCommand(action,args)}，回调可省。无 import、export、Vue 或 BusStudio。onInit 初始化，onFrame 消费 RX，onTick 在连接时由宿主约每 50 ms 驱动，可能抖动，异步回调自行防重入。预览时依次注入 preview.json 中的帧并调用一次 onTick。preview.json 是至多 2048 项、512 KiB 的数组，例如 `[{"canId":513,"extended":false,"hex":"FF9C"}]`，不会随设备导入使用。

- sdk.now() 是单调毫秒，sdk.connected、source、config、options、readOnly、preview 是会话元数据。sdk.publish(普通对象) 推送完整状态，建议每秒 4–10 次，携带 preview 和 readOnly。按地址缓存，拆开实测、设定、状态各自的更新时间。时间戳用接收时 sdk.now()。过期显示离线，禁用写入。
- frame.hex 是无分隔十六进制，frame.id 为说明字符串或对端，frame.time 为主机时刻，CAN 用数值 frame.canId、extended、remote、dlc，丢弃不关心的帧。串口和 TCP 是任意分块，按对端缓存半包，处理粘包、CRC、长度、噪声与上限。UDP 按数据报。字节转换可用 Uint8Array 和 DataView。
- sdk.start() 和 sdk.stop() 请求原生确认，只批准或撤销查询，设备自行管理 running。所有发送 API 返回 Promise，取消和失败须 catch。await sdk.query(rule,index=0) 按当前 kind 过滤后零基规则发送。上例 query(0,2) 发送 ID 514。查询限定为已声明的固定 hex，CAN ID = id + step × index，共 count 项。最多 32 条规则，每条 1–256 项。串口及网络查询仅允许固定载荷，server 无定时群发。间隔 intervalMs 20–60000 ms。需要动态数据的操作改用确认写入。不要把写命令列为查询。
- 只有 sdk.write=true 且宿主非专版、非预览时才能写。用户提交后先检查状态、边界与目标，await sdk.authorize(frames,summary) 显示原生批次确认。frames 为有序数组，CAN 项如 `{id:513,extended:false,hex:'0102'}`，串口、网络项如 `{hex:'ABCD'}`，server 需附单个 peer。1–128 帧，单帧最多 4096 字节且遵守物理帧限制，合计最多 12000 字节。summary 需写目标、物理值、单位和风险。批准后逐帧复核状态，暂停查询并 await sdk.next() 消耗一条许可，finally 中 await sdk.discard() 清空余量。切换设备、过期或断开会阻止继续写入。按应答确认结果。查询超时仅有限重试，非幂等写入不要自动重发。