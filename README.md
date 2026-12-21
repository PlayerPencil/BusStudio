# BusStudio 多协议上位机 · 0.4.0

Windows x64，.NET 10 + WinForms + WebView2，界面使用 Vue 3、TypeScript 和本地 CSS。正式方向为 AI 生成独立设备页面。工作台负责设备及通信，设备页使用 HTML、CSS、JavaScript，复杂组件可直接用 Vue。JSON 保存设备身份、通信和信号映射。取消手工画布和 JSON 控件布局。

## 第一次运行

打开 release/BusStudio/BusStudio.exe，保留整个发行目录，需安装 Edge WebView2 Runtime。默认离线模拟。窗口右上切换主题，设置中可选择跟随系统。工作台启动进入“我的设备”，支持搜索和卡片或列表显示。标签页的 × 仅关闭视图，不断开连接。首页删除设备需要确认，保留外部源文件，内置条目可点“恢复内置设备”。顶部“诊断”提供报文监控和数据记录。右上“开始记录”按设备保存原始 CSV。点击设备标题旁的通道名可切换连接。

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

## 让 AI 创建页面

本机可使用 `$busstudio-ui`。项目内有 [Skill 源文件](skills/busstudio-ui/SKILL.md) 及 [页面接口](skills/busstudio-ui/references/contract.md)，新工位复制整个 skills/busstudio-ui 到用户的 .codex/skills 下。AI 在开发时生成页面，工作台本身不调用云模型。

> 用 $busstudio-ui 给风机做一个可直接导入的双主题页面。通过 Modbus TCP 读站号 1，03 功能码，从协议地址 0 读 2 个寄存器。转速是无符号 rpm，温度是有符号 0.1 ℃，均为大端。显示转速表、温度、趋势和离线状态，提供模拟数据并验证。

外部页面在受限 iframe 里运行，订阅只读工程值。宿主提供全局 Vue 3，不需要 Node、联网或把源码放进工作台工程。只导入可信页面。现阶段没有开放第三方页面直接写硬件的接口。调试写入通过工作台参数页进行。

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

## 模块与范围

- [通信与 Modbus](Transport/README.md) 涵盖串口、TCP 客户端及服务端、UDP/广播、IPv4 组播、Modbus RTU/TCP 主站。原始流支持固定长度组帧。
- [CAN 与 CANopen](Can/README.md) 包含 Virtual、PCAN、周立功两类接口、广成、SLCAN、gs_usb。提供 NMT、快速 SDO、心跳和 PDO 等报文识别、基础 DBC 解码与 EDS 名录。厂商 DLL 和驱动不随发行版分发。真机型号须分别验收。
- [更新与 GitHub](Updates/README.md) 支持可信发布者签名、手动检查和本地清单。工作台并行安装，手工切换版本。专版目前只更新映射，修改页面代码需重新导出。没有配置远程仓库、签名公钥或发布凭据时不会联网安装。
- [初始路线图](docs/roadmap.md) 和 [原始规划](PLAN.md) 为历史设计。当前实现以本说明为准。可视化拖拽与 JSON 布局已取消。自动回滚、完整 CANopen 管理、专版品牌图标与可配置操作权限、长时间高负载验收尚未完成。
