# BusStudio

**Windows 多协议调试工作台与可编程设备上位机**

![版本](https://img.shields.io/badge/BusStudio-0.7.0-008875) ![系统](https://img.shields.io/badge/Windows-x64-2463A9) ![运行时](https://img.shields.io/badge/.NET-10-512BD4) ![前端](https://img.shields.io/badge/Vue-3-42B883) ![设备接口](https://img.shields.io/badge/Device_SDK-v1-008875)

BusStudio 把串口、CAN、网口和 Modbus 调试工具放在同一个桌面工作台。调试新设备时，可以先观察原始报文，再把验证过的协议、数据换算、控制逻辑和界面做成一个可导入的文件夹。**只要已有接口满足通信需求，增加设备就不需要重新编译上位机。**

[快速开始](#quickstart) · [界面预览](#gallery) · [通信能力](#channels) · [编写设备](#sdk) · [AI 开发](#ai) · [导出专版](#export) · [构建与测试](#build) · [常见问题](#faq)

![BusStudio 0.7.0 首页，包含五个调试助手与三套离线演示系统](docs/screenshots/home.png)

## 我应该从哪里开始

| 想做的事 | 从这里开始 | 预期结果 |
| --- | --- | --- |
| 手头没有硬件，先看效果 | 打开首页的电池管理系统、电机控制器或温度采集器 | 观察模拟数据，切换亮暗主题 |
| 验证一条指令 | 打开 CAN、串口或网口调试助手 | 配置接口，检查收发方向、原始字节和时间间隔 |
| 联调 Modbus RTU | 打开主机和从机两个标签，准备互连串口 | 读写寄存器，对照报文和数据表 |
| 解析固定格式数据 | 导入 [environment.json](examples/environment.json) | 自动生成带工程单位的仪表 |
| 自定义设备外观 | 导入 [温湿度页面](examples/climate) 里的 `index.html` | 用 HTML、CSS、JavaScript 或 Vue 设计界面 |
| 实现自定义请求与应答 | 从 [UDP 计数器](examples/sdk-meter) 复制一份 | 用 `protocol.js` 解析、轮询和发布状态 |
| 同时监控多个模块 | 阅读 [充电模块设备包说明](devices/infypower-v108/README.md) | 按地址聚合数据，分别处理单台、选中和全部目标 |
| 给客户交付单一设备软件 | [导出专版](#export) | 启动后直接进入指定设备，隐藏工作台入口 |

<a id="quickstart"></a>
## 快速开始

### 1. 运行工作台

使用 Windows x64 和 Microsoft Edge WebView2 Runtime。已拿到自包含发行目录时，保留目录结构，直接运行 `BusStudio.exe`。源码仓库不包含构建后的 EXE。首次从源码运行需要 Git、PowerShell 7 和 .NET 10 SDK，首次还原依赖需要联网。

```powershell
git clone https://github.com/PlayerPencil/BusStudio.git
Set-Location BusStudio
pwsh -File ./build.ps1
Start-Process ./release/BusStudio/BusStudio.exe
```

仓库已包含工作台前端的编译结果。上述命令无需安装 npm。若只修改外置设备页，同样无需安装前端构建工具。

### 2. 用离线数据验证解析

1. 在首页点击 **导入设备**，选择 [examples/environment.json](examples/environment.json)。
2. 保持模拟模式。示例帧为 `00 FD 02 69`，前两个字节是温度，后两个字节是湿度。
3. 核对 `0x00FD = 253` 和 `0x0269 = 617`。两项都乘以 0.1，预期显示 **25.3 ℃** 和 **61.7 %**。
4. 再导入 [examples/climate/index.html](examples/climate/index.html)，观察同类数据如何呈现在自定义页面中。直接双击 HTML 时，浏览器不会注入工作台的数据接口。

### 3. 用本机 UDP 验证完整收发

无需物理设备。在独立 PowerShell 窗口启动以下测试端。它只绑定本机回环地址，收到单字节 `01` 后返回 `12 34`，最多应答 10 次，等待请求超过 30 秒后退出。

```powershell
$loopback = [System.Net.IPAddress]::Loopback
$server = [System.Net.Sockets.UdpClient]::new([System.Net.IPEndPoint]::new($loopback, 9800))
$server.Client.ReceiveTimeout = 30000
try {
    $peer = [System.Net.IPEndPoint]::new($loopback, 0)
    for ($i = 0; $i -lt 10; $i++) {
        $packet = $server.Receive([ref]$peer)
        if ($packet.Length -eq 1 -and $packet[0] -eq 1) {
            [void]$server.Send([byte[]](0x12, 0x34), 2, $peer)
        }
    }
} catch [System.Net.Sockets.SocketException] {
    if ($_.Exception.SocketErrorCode -ne 'TimedOut') { throw }
} finally {
    $server.Dispose()
}
```

在工作台导入 [examples/sdk-meter/index.html](examples/sdk-meter/index.html)，检查目标为 `127.0.0.1:9800`、本地端口为 `9801`。为限制接收范围，可将本地地址设为 `127.0.0.1`。点击 **连接 → 启动查询**，核对查询内容后确认。每秒发送一次，页面应显示 **4660**，即按大端读取的 `0x1234`。完成后点击 **停止查询** 并断开。测试端退出不会自动停止工作台的轮询。

<a id="gallery"></a>
## 界面预览

以下为 0.7.0 的实际工作台截图。调试助手处于未连接状态，充电模块使用离线样例帧。

| CAN 调试与发送 | Modbus RTU 主机寄存器表 |
| --- | --- |
| [![CAN 调试助手](docs/screenshots/tool-can.png)](docs/screenshots/tool-can.png) | [![RTU 主机](docs/screenshots/tool-master.png)](docs/screenshots/tool-master.png) |
| **外置设备页 · 亮色** | **外置设备页 · 暗色** |
| [![充电模块亮色卡片](docs/screenshots/modules.png)](docs/screenshots/modules.png) | [![充电模块暗色卡片](docs/screenshots/modules-dark.png)](docs/screenshots/modules-dark.png) |

<details>
<summary>展开暗色工作台首页</summary>

![工作台暗色模式](docs/screenshots/home-dark.png)

</details>

<a id="channels"></a>
## 通信能力与硬件准备

| 接口 | 支持范围 | 接入要点 |
| --- | --- | --- |
| 串口 | 原始字节、Modbus RTU 主机和从机 | 核对串口号、波特率、数据位、校验、停止位和流控 |
| CAN | 经典 CAN、标准帧、扩展帧、远程帧、部分硬件上的 CAN FD | 核对适配器、通道、仲裁位率和 FD 数据位率 |
| TCP | 客户端、服务端、Modbus TCP 主站 | 服务端为原始模式，最多 64 个客户端，支持单发与群发 |
| UDP | 单播、广播、IPv4 组播 | 区分本地绑定端口和远端端口，多网卡时明确本地 IPv4 |
| CANopen | NMT、加速 SDO、心跳、EMCY、PDO 识别、EDS 名录 | SDO 为 1–4 字节，暂不支持分段、块传输及动态 PDO 映射 |
| DBC | Intel / Motorola、有符号数、线性缩放、简单复用 | 浮点与扩展复用未覆盖，详见 [CAN 模块](Can/README.md) |

### CAN 适配器对照表

| 后端 | 适配对象 | 依赖与边界 |
| --- | --- | --- |
| `pcan` | PEAK PCAN USB | `PCANBasic.dll`，经典 CAN |
| `zlg` | 周立功 USBCAN-I / II | `ControlCAN.dll`，VCI 接口 |
| `zcan` | 周立功 USBCANFD-200U | `zlgcan.dll`，设备类型 41，通道 0 或 1，支持 FD |
| `gcan` | 广成 USBCAN-I / II | `ECanVci.dll`，不含 II-FD |
| `slcan` | Lawicel ASCII 兼容串口适配器 | 手选 COM 口及串口速率，核对固件指令集 |
| `gs_usb` | candleLight，USB ID `1D50:606F` | WinUSB 与 `libusb-1.0.dll`，首台设备，经典 CAN |

安装匹配的官方驱动，将可信的 x64 SDK 和依赖按厂商目录结构放入应用目录。仓库不分发厂商 DLL。自动检测只在唯一目标可用时选中，无法推断总线位率或终端电阻。多台相同适配器建议手选并逐个确认。虚拟 CAN 仅用于内部测试。

**验证范围**　上表描述代码已实现的接口。各型号硬件、驱动版本、总线负载以及真实串口时序仍需现场验收。首次测试建议使用隔离测试总线。

## 工作台操作

内置演示系统默认离线模拟，调试工具默认断开。窗口右上切换主题，设置中可选择跟随系统。工作台启动进入“调试工作台”，支持搜索和卡片或列表显示。标签页的 × 仅关闭视图，不断开连接。首页删除设备需要确认，保留外部源文件，内置条目可点“恢复内置设备”。顶部“诊断”提供报文监控和数据记录。右上“开始记录”按设备保存原始 CSV。点击设备标题旁的通道名可切换连接。

标签随窗口宽度自动收窄，标签较多时可通过下拉列表切换。鼠标中键可关闭标签。

### 调试工具

RTU 主从机使用地址表。左侧基址加列偏移即协议地址，默认显示 100 项。按方向键选择，双击或按 Enter 编辑，批量写入可粘贴空格、逗号或换行分隔的原始字。32 位显示合并相邻寄存器，编辑仍按地址顺序输入原始字。主机仅允许写线圈和保持寄存器，根据数量选择单写或多写，写后读回。开始编辑会停止轮询。底部可展开通信报文。

CAN、串口和网口助手在“连接参数”页设置，连接成功后返回全宽控制台。拖动收发区中间的横线可调整高度，双击恢复默认比例。CAN ID 使用十六进制，输入时可省略 0x。修改参数前先断开通道。串口、RTU 主从机、SLCAN 及设备连接设置统一显示串口号和 Windows 设备名称。刷新图标只更新列表，不打开串口。已选端口消失时请重新选择。系统未提供可匹配的名称时会显示“设备名称未知”。

- CAN 可在逐帧与按 ID 汇总之间切换。汇总按方向、ID 和帧类型分组，显示筛选缓存内的次数和最近两帧的主机时间差，精度为毫秒。
- 串口可切换文本与列表，提供时间戳、跟随和连续接收。连续接收按字节流解码，可处理跨块的多字节字符。
- 网口可直接切换四种模式，连接后显示实际本地端点。服务端支持按在线客户端筛选。
- CAN 支持自动识别、手选适配器、标准帧、扩展帧、经典远程帧、支持的周立功设备上的 FD、ID 范围筛选和 DBC 解码。点击标题旁的连接参数可重新检测。自动模式只选唯一可用目标，多设备请手选。连接前复核通道和位率，虚拟通道仅供内部测试。
- 串口支持串口刷新、波特率、校验、流控、DTR / RTS，硬件流控下 RTS 由驱动控制。支持文本、HEX、GBK 和换行设置。
- 网口支持 TCP 客户端、服务端、UDP 单播与广播、组播。服务端可选客户端或群发。先点标题旁的地址配置接口。
- 上述三项支持指令保存、批量顺序发送和循环，最短间隔 10 ms，按软件定时，不保证实时性。切回首页或切到其他页面会停止发送任务。另存可导出最近 4096 条原始报文，长时间采集请用开始记录。
- RTU 主机支持功能码 01、02、03、04、05、06、15、16。协议地址从 0 开始，支持轮询读、确认后单次写、32 位字序切换和 CSV。离开控制台停止轮询。
- RTU 从机先设置站号并应用，再打开独立串口。可预置四个数据区。关闭标签后连接仍保持，**从机会继续应答，需手动断开才能停止**。本地寄存器仅在本次进程中保留。主从对接请使用两个互连串口。

### 切换标签前先确认运行状态

| 操作对象 | 离开当前页面后的行为 | 怎样彻底停止 |
| --- | --- | --- |
| 调试助手的循环发送 | 停止发送任务 | 检查任务状态并断开 |
| RTU 主机 | 停止页面轮询 | 断开串口 |
| RTU 从机 | 连接仍在，继续响应 | 手动断开串口 |
| 已获批准的 SDK 设备轮询 | 保留协议会话，后台继续工作 | 在设备页停止轮询并断开 |
| 已启动的报文记录 | 保持后台记录 | 停止记录并核对 CSV 文件 |

断开连接不会替设备发出关机命令。设备可能在恢复通信后继续执行已有设定，操作前应核对现场状态。

### RTU 主从机对接示例

准备一对互通的串口，分别交给两个标签。两端配置相同的波特率、校验位、数据位和停止位。

1. 从机选择站号 1，应用配置。在保持寄存器区的地址 0、1 填入十进制 253、617，打开从机串口。
2. 主机打开另一端，选择站号 1、功能码 03、起始地址 0、数量 2，执行一次读取。
3. 先用无符号 16 位十进制核对两个原始字，再按需要选择显示格式。手册中的 40001 常对应协议偏移 0，最终以设备地址表为准。
4. 若要验证写入，仅在模拟从机上修改地址 0，检查从机数据表和主机回读。写操作超时先读回确认，避免重复执行。

<a id="sdk"></a>
## 编写自己的设备包

### 选择最简单的实现方式

| 方案 | 入口 | 适合的任务 |
| --- | --- | --- |
| 纯 JSON | 直接导入 `.json` | 固定偏移、比例、字节序和标准 Modbus 轮询 |
| HTML 页面与信号映射 | 导入 `index.html` | 数据换算简单，需要定制仪表、趋势、图形和主题 |
| HTML 页面与 SDK v1 | 导入 `index.html` | 自定义帧格式、多地址、多帧合并、应答超时和受控写入 |

```text
my-device/
├── index.html      页面正文片段，宿主负责加载脚本与 Vue
├── device.json     身份、接口预设、映射或 SDK 权限
├── style.css       可选，布局、主题与响应式样式
├── app.js          可选，订阅数据、渲染和交互
├── protocol.js     启用 SDK 时必需，解析、状态机、查询与写入
├── preview.json    可选，离线验证时注入的报文数组
└── icon.png        可选，最大 1024 × 1024，最多 256 KiB
```

复制示例后先修改 `id` 和 `title`，避免与已有设备混淆。每个代码文件最多 2 MiB，设备描述最多 512 KiB。界面与协议分别运行在受限 iframe 中。页面可以使用宿主提供的 Vue 3，不能依赖本地文件读取、Node、外部 CDN 或直接打开硬件。

### 数据路径

```mermaid
flowchart LR
    A[串口 / CAN / 网络] --> B[宿主通信会话]
    B --> C[信号映射]
    B --> D[protocol.js]
    C --> E[页面订阅]
    D -->|sdk.publish| E
    E --> F[HTML / CSS / Vue]
    F -->|BusStudio.command| D
    D --> G[原生确认与发送限制]
    G --> B
```

### 最小只读 SDK 示例

在同一个文件夹内创建以下五个文件。可以先运行离线预览，全程无需发送命令。

**device.json**

```json
{
  "version": 2,
  "id": "temperature-301",
  "title": "CAN 温度采集",
  "connections": [
    { "kind": "can", "backend": "auto", "channel": 0, "bitrate": 500000, "protocol": "raw", "fd": false }
  ],
  "signals": [],
  "sdk": { "version": 1, "write": false, "classicOnly": true }
}
```

**protocol.js** 只处理标准数据帧 `0x301`，按大端有符号 16 位读取温度，分辨率为 0.1 ℃。示例将 3 秒内未更新的数据视为失效。

```js
function createProtocol(sdk) {
  let last = -Infinity
  let valid = false
  return {
    onFrame(frame) {
      if (frame.canId !== 0x301 || frame.extended || frame.remote) return
      if (!/^[0-9a-f]{4}$/i.test(frame.hex)) return
      const raw = parseInt(frame.hex, 16)
      const signed = raw >= 0x8000 ? raw - 0x10000 : raw
      last = sdk.now()
      valid = true
      sdk.publish({ temperature: signed / 10, preview: sdk.preview })
    },
    onTick(now) {
      if (valid && now - last > 3000) {
        valid = false
        sdk.publish({ temperature: null, preview: sdk.preview })
      }
    }
  }
}
```

**index.html**

```html
<section>
  <h2>传感器 01</h2>
  <output id="temperature">—</output>
  <small id="status">等待数据</small>
</section>
```

**app.js**

```js
BusStudio.subscribe(s => {
  const data = s.device || {}
  const valid = (s.connected || data.preview) && Number.isFinite(data.temperature)
  document.querySelector('#temperature').textContent =
    valid ? data.temperature.toFixed(1) + ' ℃' : '—'
  document.querySelector('#status').textContent =
    data.preview ? '离线样例' : !s.connected ? '未连接' : valid ? '已更新' : '等待有效报文'
})
```

**preview.json**

```json
[{ "canId": 769, "extended": false, "remote": false, "hex": "FF9C" }]
```

预期显示 **−10.0 ℃**。`769` 是 `0x301` 的十进制值，`FF9C` 是有符号整数 −100。将数据替换为 `00EB` 应显示 23.5 ℃。预览帧只用于离线验证，正常导入不会向物理总线注入这些数据。

### 协议实现要点

- **解析**　`onFrame` 接收 RX 报文。CAN 使用数值 `canId` 和帧标志过滤。串口与 TCP 可能出现半包和粘包，按对端维护缓存并校验长度与校验码。UDP 保留数据报边界，仍需核对来源。
- **状态**　使用 `sdk.now()` 计算超时，按设备地址分别保存状态、测量和限值的时间戳。`sdk.publish()` 发布完整状态对象，页面通过 `s.device` 读取。
- **查询**　用户触发后请求 `sdk.start()`，在获批范围内调用 `sdk.query(rule, index)`。每个设备最多 32 条规则，每条最多 256 项。发送间隔为 20–60000 ms，定时回调可能抖动，异步任务须防止重入。
- **写入**　仅在工作台中显式声明 `sdk.write=true` 后可用。校验目标与范围，调用 `sdk.authorize(frames, summary)` 展示实际帧，获批后逐帧 `await sdk.next()`，在 `finally` 内调用 `await sdk.discard()`。每批 1–128 帧，总计最多 12000 字节。
- **结果**　发送成功只说明本机发送流程完成。分别展示设备应答和实测反馈。部分失败、取消、迟到应答及超时必须单独处理，不能自动重发可能改变设备状态的指令。

> 仅导入可信设备包。宿主核对报文范围与许可，无法判断每条私有指令的实际物理含义。即使标为查询，也请先对照手册确认。专版禁止 SDK 动态写入。

### 从 0.6 迁移到 0.7

旧版 `driver` 入口已停用。原有专用设备应重新导入对应的新版目录。以 [充电模块 V1.08](devices/infypower-v108) 为例，地址扫描、状态合并、能力校验和设定应答都在外置脚本中，普通发行目录不包含该设备。请先阅读 [通信恢复与输出风险](devices/infypower-v108/README.md)。

SDK v1 使用原始通信接口，标准 Modbus 映射仍可沿用已有描述方式。新增物理驱动、未公开的系统资源或全新宿主能力需要更新框架。完整规范见 [设备 SDK 契约](skills/busstudio-device/references/sdk.md)。

<a id="export"></a>
## 设备导入、记录与导出专版

1. 点首页 **导入设备** 或顶部 **＋**，选择 [温湿度设备页](examples/climate/index.html)。工作台读取同目录 style.css、app.js 和 device.json。直接用浏览器打开此 HTML 不会注入数据和 Vue。
2. 修改示例目录中的样式或脚本后，在设备页顶部点“重新加载”。纯前端变更保留通道，重建页面后本地曲线重新采集。映射或轮询变更先停止记录并断开真实通道。工作台保留本机副本，重新加载需要原始路径可读。
3. 仅选择 [environment.json](examples/environment.json) 可查看通用默认仪表。模拟帧 00FD0269 表示温度 25.3 ℃、湿度 61.7%。实际连接前必须按设备手册核对寄存器和量纲。切换串口 RTU 或 TCP 客户端 Modbus TCP 后，该示例每 500 ms 读站号 1、协议地址 0 起的两个保持寄存器。
4. 从自包含版本的首页点击“导出专版”，选择设备、输入产品名并选父目录。新目录内的同名 EXE 可直接打开当前设备，工作台入口隐藏。交付完整目录，包含页面快照和依赖。专版默认只读，物理通道需现场配置。它和工作台相互独立，不会跟随源文件自动改变。
5. 每个设备使用独立会话，切换页面不停止后台采集和记录。配置与日志在 %LOCALAPPDATA%/BusStudio/<产品 ID>/ 下。报文监控仅展示近期缓存，完整记录需要提前启动。回放读取本程序产生的报文 CSV，不主动发送。Modbus 原始抓包回放不重建历史事务。

## 预设接口与图标

设备描述可增加 connections，仅列出允许使用的接口。第一项是初始选择，连接成功后记住本机配置。点击通道名可修改或恢复预设，“连接”直接使用当前参数。自动播放仅用于 demo，不会在启动时自动连接实际设备。下例只允许 Modbus RTU 串口。

~~~json
"connections": [{"kind":"serial","serialPort":"COM3","baud":115200,"protocol":"rtu"}]
~~~

更多接口见 [配置说明](skills/busstudio-ui/references/contract.md)。可选 icon.png 随自定义页面导入并在首页、标签、设备标题和专版内显示。Windows EXE 使用 BusStudio 图标。

<a id="ai"></a>
## 让 AI 创建页面

使用 [busstudio-device](skills/busstudio-device/SKILL.md) 编写完整设备包。PowerShell 7 下首次执行 ./skills/Sync.ps1 -Install。主程序或接口变动后人工核对文档与示例并验证，再执行 ./skills/Sync.ps1 -Review。本地 build.ps1 和 GitHub 发布检查版本、接口指纹与模板。构建验证后自动同步本机已管理的 Skill，遇到用户改动保留并提示。发行目录携带 Skill 副本，运行应用不会修改用户技能目录。

旧版只读页面可使用 `$busstudio-ui`。项目内有 [Skill 源文件](skills/busstudio-ui/SKILL.md) 及 [页面接口](skills/busstudio-ui/references/contract.md)，新工位复制整个 skills/busstudio-ui 到用户的 .codex/skills 下。AI 在开发时生成页面，工作台本身不调用云模型。

> 用 $busstudio-ui 给风机做一个可直接导入的双主题页面。通过 Modbus TCP 读站号 1，03 功能码，从协议地址 0 读 2 个寄存器。转速是无符号 rpm，温度是有符号 0.1 ℃，均为大端。显示转速表、温度、趋势和离线状态，提供模拟数据并验证。

外部页面在受限 iframe 里运行，订阅只读工程值。宿主提供全局 Vue 3，不需要 Node、联网或把源码放进工作台工程。只导入可信页面。SDK 的查询须由用户确认预设帧范围，动态写入逐批显示实际帧并请求确认。专版禁止动态写入。声明为查询的报文也可能改变硬件状态，务必核对协议。

### 可直接复用的设备开发提示词

> 使用 $busstudio-device 阅读我提供的协议手册。先整理请求与应答方向、地址范围、字节序、倍率、无效值和超时条件。独立设计支持亮暗主题的中文页面，每个地址一张卡片，区分实测、设定、离线和告警。仅实现手册明确支持的控制。提供正负值、短帧、错误地址和超时测试，生成 preview.json，验证两种主题。交付可直接导入的文件夹，保留独立 protocol.js，不修改宿主，不连接真实硬件。

检查 AI 交付物时，优先核对协议页码、原始帧和手算示例，再看界面。需要按不同屏幕布局或设计主题时，参考 [界面开发指南](skills/busstudio-device/references/ui.md)。

<a id="build"></a>
## 构建与回归

PowerShell 7，.NET SDK 10，NuGet 包 Microsoft.Web.WebView2 和 System.IO.Ports。主工程使用已跟踪的 web 离线资源，这样普通 .NET 构建无需 npm。修改宿主前端时还需 Node 22.12+ 和 npm。脚本在同步盘外安装锁定依赖。

~~~powershell
./build.ps1                         # 自包含发行版，自动运行自测及 WebView2 冒烟测试
./build.ps1 -Frontend               # 先构建工作台前端
./build.ps1 -DotNet '完整的 dotnet.exe 路径'
dotnet run --project Can/tests/Can.Tests.csproj -c Release
./Updates/Check.ps1
~~~

自测参数 --self-test 校验解码、虚拟 CAN 和回放，--smoke 覆盖页面、主题、设备切换、映射导入、HTML 页面加载与专版权限。--check-profile 与 --preview-profile 的用法见 Skill。设置 BUSSTUDIO_CAPTURE 为已有目录可以保存实机渲染截图。

### 单独验证设备

```powershell
$exe = (Resolve-Path ./release/BusStudio/BusStudio.exe).Path
./skills/busstudio-device/scripts/verify.ps1 -Exe $exe -Entry ./examples/sdk-meter/index.html
./skills/busstudio-device/scripts/verify.ps1 -Exe $exe -Entry ./devices/infypower-v108/index.html
node ./devices/infypower-v108/test.cjs
./Transport/Check.ps1
./skills/Sync.ps1
```

验证脚本先检查设备包，再生成亮色和暗色截图，返回两个文件路径。设备向量测试需要 Node.js。自动测试覆盖本机回环和模拟帧，不能代替现场硬件、故障注入和长时间负载测试。

### 代码目录

| 路径 | 维护内容 |
| --- | --- |
| [Program.cs](Program.cs) 与 [Host](Host) | 窗口、会话、设备导入、SDK 权限、记录、验证与专版 |
| [Transport](Transport) 与 [Can](Can) | 串口、网络、Modbus、CAN 后端和协议工具 |
| [frontend/src](frontend/src) | Vue 工作台、调试助手、设备页面和协议沙箱 |
| [web](web) | 已构建的离线资源，修改宿主前端后用 `-Frontend` 重新生成 |
| [profiles](profiles) 与 [examples](examples) | 内置演示描述、可导入模板和 SDK 最小示例 |
| [devices](devices) | 独立设备包，按需导入 |
| [skills](skills) | AI 开发指南、契约、离线验证及同步脚本 |
| [Updates](Updates) | 版本检查、签名、并行安装与发布工具 |

### GitHub 更新与版本交付

[发布工作流](.github/workflows/release.yml) 仅手动触发。维护者需配置 `release` 环境及 `BUSSTUDIO_SIGNING_KEY`，工作流检查 SDK 文档与模板、构建自包含应用、签名并创建草稿。发布前应核对草稿与测试结果。请勿提交私钥、令牌、客户日志或真实设备配置。

客户端需要单独部署可信的 `update-trust.json`，绑定发布仓库和公钥。仅推送源码不会启用客户端在线更新。完整部署步骤见 [更新与签名](Updates/README.md)。

<a id="faq"></a>
## 常见问题

| 现象 | 排查顺序 |
| --- | --- |
| 克隆后找不到 EXE | 用 PowerShell 7 执行 `./build.ps1`，检查 `release/BusStudio` 下的完整输出 |
| 启动后页面空白 | 检查 WebView2 Runtime、应用目录中的 `web` 资源及依赖是否完整 |
| 导入后只看到默认仪表 | 自定义页面请选择 `index.html`，确认同目录有 `device.json` |
| 修改页面后没有变化 | 保存原目录文件，确认路径可读，点击重新加载。协议或映射变更先断开，专版则重新导出 |
| CAN 自动识别没有结果 | 检查驱动、x64 DLL、设备占用和型号，必要时手选通道。自动识别不会发送探测帧 |
| 串口能开但 RTU 超时 | 核对串口参数、站号、协议偏移、功能码、线路和响应超时 |
| TCP 报文偶尔错位 | 检查跨回调缓存、帧头、长度和校验逻辑，不能把一次接收当作一帧 |
| UDP 本机测试没有数字 | 确认 9800 和 9801 端口未被占用，测试端仍在运行，工作台已确认查询 |
| 已连接却不能写 | 检查是否为专版、离线预览、只读包，或设备状态、量程、权限已失效 |
| 升级时 Skill 检查失败 | 对照接口变更更新文档、示例及测试，验证后再执行 `./skills/Sync.ps1 -Review` |

### 提交问题或改进

通过 [Issues](https://github.com/PlayerPencil/BusStudio/issues) 提供版本、操作系统、适配器型号、驱动版本、复现步骤、预期与实际结果。附最小可复现报文时请先清除个人路径、真实序列号、客户数据和访问凭据。新增设备优先提供独立目录与离线测试向量。

## 模块与范围

- [通信与 Modbus](Transport/README.md) 涵盖串口、TCP 客户端及服务端、UDP/广播、IPv4 组播、Modbus RTU/TCP 主站。原始流支持固定长度组帧。
- [CAN 与 CANopen](Can/README.md) 包含 PCAN、周立功两类接口、广成、SLCAN、gs_usb。提供 NMT、快速 SDO、心跳和 PDO 等报文识别、基础 DBC 解码与 EDS 名录。厂商 DLL 和驱动不随发行版分发。真机型号须分别验收。
- [更新与 GitHub](Updates/README.md) 支持可信发布者签名、手动检查和本地清单。工作台并行安装，手工切换版本。专版目前只更新映射，修改页面代码需重新导出。没有配置远程仓库、签名公钥或发布凭据时不会联网安装。
- [初始路线图](docs/roadmap.md) 和 [原始规划](PLAN.md) 为历史设计。当前实现以本说明为准。可视化拖拽与 JSON 布局已取消。自动回滚、完整 CANopen 管理、专版品牌图标与可配置操作权限、长时间高负载验收尚未完成。

第三方组件及其许可见 [THIRD-PARTY.txt](THIRD-PARTY.txt)。
