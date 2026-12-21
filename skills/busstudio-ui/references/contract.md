# BusStudio 0.3 页面接口

## 页面

工作台选择 index.html 时读取同目录 device.json 和可选的 style.css、app.js。仅选择 JSON 会打开内置通用仪表。离线 WebView2 在 sandbox iframe 中自动注入三者，外部页无宿主命令权限。index.html 只写 body 内部元素，无需 link 或 script 标签。CSS 和 JS 通过宿主内联。每个页面文件最大 2 MiB。使用内联 SVG、Canvas 或 data 图片，禁止外部资源、网络请求、同源存储和父窗口 DOM 访问。普通 app.js 可直接使用浏览器 API 和 BusStudio，Vue 全局对象包含模板编译器。不能直接导入 .vue、TypeScript、npm 包。

~~~js
const stop = BusStudio.subscribe(s => {
  const v = s.values.temp
  document.querySelector('#temp').textContent =
    s.connected && Number.isFinite(v) ? v.toFixed(1) + ' ℃' : '—'
})
~~~

回调含 connected、source（demo、serial、tcp、server、udp、multicast、can）、time、theme（light 或 dark）、values（信号 ID 到工程值或 null）、cells（可为空）。初始化、状态和主题切换也可能推送，按时间及数据去重。time 为本地显示时刻 HH:mm:ss.fff。图表历史需有上限。冻结显示不能中断采集。stop() 取消订阅。CSS 使用 var(--panel)、--bg、--ink、--muted、--line、--brand、--blue、--amber、--red、--soft、--green。也可用 html[data-theme="dark"]。

## device.json

UTF-8，最大 512 KiB。顶层 version=2、id、title、signals（1..256 项）。可选 frameLength、poll、canId、demoHex 或 demoFrames。禁止放入布局、样式、控件、计算脚本、端口凭据或 DLL。以 [示例映射](climate/device.json) 为准。

- 信号提供唯一 id、name、unit、offset、type、scale，可选 bias。offset 为数据区 0 基字节偏移。工程值 = 原始值 × scale + bias。无单位用空字符串。u8、i8，16 或 32 位整数、32 位浮点加 le 或 be，例如 i16be、u32le、f32be。字节不足返回 null。
- 原始串口及 TCP 固定帧长用 frameLength。省略或 0 表示按收到的块解析，不适用于需要重组的流。CAN 用十进制 canId 过滤。多帧映射、复杂位域、变长组帧和校验须另行验证宿主能力。
- Modbus 轮询用 poll={unit,function,address,count,intervalMs}。function 仅 3 或 4，address 为 0 基协议地址，count 为 1..125 个寄存器，间隔 100..60000 ms。宿主提供响应的数据区，首寄存器 offset=0，第二个 offset=2，标准大端。现场选择对应 RTU 或 Modbus TCP。
- demoHex 为无空格十六进制单帧。demoFrames 为 1..2048 个同格式字符串，模拟模式约每 100 ms 循环播放一帧，优先于 demoHex。00FD0269 按大端乘 0.1 为 25.3 ℃ 和 61.7 %。切到实际通道后不注入模拟帧。

## 0.4 起的首页、专属图标与连接预设

工作台打开首页，点“导入设备”或顶部 ＋。设备详情顶部“重新加载”刷新页面。导出专版在首页选择设备。外部页目录可带 icon.png（最大 256 KiB，宽高各不超过 1024 像素），工作台读取后随页快照导出。没有图片时可在 device.json 用 icon 表示设备类别，battery、motor、temperature、climate 有对应插图，其他使用通用模块。

connections 是允许的接口及默认参数数组。仅列出用户确认支持的接口，每种 kind 至多一项。未指定则工作台允许全部。第一项作为初始选择，除 demo 之外不会自动连接硬件。成功连接后本机记住参数。只支持串口时只写 serial，勿擅自增加 demo。协议和位率是现场可修改的预设。示例中地址及串口号须按现场替换。

~~~json
"connections": [
  {"kind":"serial","serialPort":"COM3","baud":115200,"dataBits":8,"parity":"None","stopBits":1,"protocol":"rtu"},
  {"kind":"can","backend":"pcan","channel":0,"bitrate":500000,"protocol":"canopen"},
  {"kind":"tcp","host":"192.168.1.10","port":502,"protocol":"tcp"},
  {"kind":"udp","host":"192.168.1.10","port":9000,"localPort":9001},
  {"kind":"multicast","host":"239.1.2.3","port":9000,"localIp":"0.0.0.0","localPort":9000,"ttl":1},
  {"kind":"server","localIp":"127.0.0.1","port":9000}
]
~~~

protocol 缺省为 raw，串口 RTU 写 rtu，Modbus TCP 客户端写 tcp。CAN 后端支持 virtual、pcan、zlg、zcan、gcan、slcan、gs_usb。串口 baud 与 CAN bitrate 不通用。用户要离线演示时把 {"kind":"demo"} 放在首位。针对只允许实际连接的页面，预览应显示等待连接，不要填入伪造读数。

## 0.5 CAN 自动识别

生成设备连接预设时，优先使用 {"kind":"can","backend":"auto","channel":0,"bitrate":500000,"protocol":"raw"}，示例位率需按设备手册调整。唯一可用目标可自动选中，多个目标需手动指定。自动识别不会检测位率。固定硬件可指定 pcan、zlg、zcan、gcan、slcan 或 gs_usb。上文 0.4 的 virtual 仅供宿主内部测试，生成页面时请勿使用。离线演示请单列 demo 接口。无设备时显示等待连接，避免把演示值当作总线数据。

## 0.6 多地址与受限设备驱动

跨地址、跨命令的应答需要按来源独立聚合。单一 values 快照缺少帧 ID，也可能合并相邻更新。先确认宿主支持具体驱动，不要直接把交错帧按一组偏移量解码。普通页面继续使用只读订阅。

0.6.0 已验证的实例为 driver 取 infypower-v108、CAN raw、经典扩展帧。BusStudio.subscribe 提供 s.infy，包含 running、scanning、busy、readOnly、preview、modules 等。每个模块区分 online、fresh、ready、实测和设定回报。通过 BusStudio.infy('start') 或 BusStudio.infy('stop') 请求宿主确认。仅工作台支持 BusStudio.infy('set',{addresses,mv,ma})，单位为整数毫伏、每台毫安。只在明确的用户操作中请求。不得把页面请求视为硬件成功，须核对回报及超时。禁止在初始化时自动轮询。该接口不适用于其他协议或任意报文。

## 0.7 起的设备开发入口

新设备请使用相邻的 busstudio-device Skill 及其 references/sdk.md、references/ui.md 和 references/meter 示例。上文 0.6 专用驱动仅供历史迁移。新版在 protocol.js 中实现 createProtocol(sdk)，页面调用 BusStudio.command 并订阅 s.device。禁止新增厂商宿主分支。用新 Skill 的 scripts/verify.ps1 离线检查两种主题。
