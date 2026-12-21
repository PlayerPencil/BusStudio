---
name: busstudio-ui
description: 根据中文需求、设备协议表、样本报文或设计图为 BusStudio 多协议上位机自动设计和实现可直接导入的 HTML、CSS、JavaScript 或 Vue 设备页，并生成独立的通信与信号映射 JSON。用于新增、改版或验证 BusStudio 设备界面和只读专版。
---

# BusStudio 设备页自动设计

用户描述设备后，直接交付可导入的页面目录。默认无需拖拽、修改宿主或重编工作台。参阅 [接口契约](references/contract.md) 和 [完整 Vue 示例](references/climate/index.html)，示例同目录包含 CSS、脚本和映射。

## 实施

1. 整理用户的报文来源、信号表、单位、精度和希望快速判断的状态。只对会影响实机正确性的缺口提问。协议不明确时可以先做明确标注的离线模拟页，列出假设并禁用实际轮询。不得编造真实寄存器、状态或控制权限。
2. 新设备使用独立目录。index.html 写正文片段，style.css 写样式，app.js 实现交互、数据处理和绘图，device.json 只定义设备身份、通信及信号映射。保持四个文件名。已有设备优先保留其 ID、绑定和用户改动。普通页面使用原生 HTML/CSS/JS。复杂状态、可复用控件或多视图切换使用已注入的全局 Vue 3。在 app.js 内 Vue.createApp(...).mount(...)，无需 npm 或 CDN。
3. 依据设备重点设计信息层次。电机突出转速、转矩和温升，电池突出电压、电流、单体偏差及极值位置。不要为所有设备套同一页面。主视图只展示设备内容，避免重复宿主标题栏、设备树、诊断菜单和连接配置。只在需要判断趋势时安排图表，使用真实采集时刻，显示单位和数据来源。区分缺失、离线与真实零值。
4. 沿用 BusStudio 青绿强调色、蓝色次曲线、细边框、8–12 px 圆角、等宽数字及弱化单位。工作区有 docs/BusStudio-light.png、docs/BusStudio-dark.png 时可对照。使用宿主主题变量及弹性布局。检查窄窗口、长中文、负数、最大显示位数和暗色刻度。
5. 通过 BusStudio.subscribe 订阅数据。让页面自行实现换算、趋势、统计与联动，保留计算单位及有效范围。需要控制时明确告知外部页只有订阅权限，专版默认只读。不要绕过消息桥、直接访问设备或自动下发指令。
6. 核对一个已知完整帧和短帧、符号、字节序、比例及偏移。能访问发行版时，执行下方验收，查看实际渲染后修正。没有运行时则验证 JSON、JS 语法和数据向量，并说明未做 WebView2 验证。交付时说明选择哪个 index.html，如何重新加载以及实机验证边界。默认不压缩、不上传。

## 验收

使用 BusStudio 0.3 或更新版本。将 $exe 设为 release/BusStudio/BusStudio.exe 的绝对路径，$entry 为目标 index.html 的绝对路径，$capture 为已有的临时测试目录。使用独立目录避免覆盖旧图。

~~~powershell
$env:BUSSTUDIO_CAPTURE = $capture
foreach ($mode in '--check-profile','--preview-profile') {
    $proc = Start-Process -FilePath $exe -ArgumentList ($mode + ' "' + $entry + '"') -WindowStyle Hidden -PassThru -Wait
    if ($proc.ExitCode -ne 0) { throw "BusStudio $mode failed" }
}
~~~

查看 profile.png 与 profile-dark.png，检查读数、图表、文字和滚动。工作台中点设备管理旁的 + 选 index.html。更改文件后点“重新加载页面”，变更信号或轮询前先断开实机。验证数据更新与切换主题，不能只看退出码。已导出的独立程序保存页面快照，原目录修改后需要重新导出。

## 0.4 设备页

请先看 [首页、专属图标与连接预设](references/contract.md) 的 0.4 章节。通过首页导入和导出，按实际支持范围设置 connections 及默认波特率、位率和网络地址，验证接口选择范围和专版行为。

## 0.5 CAN 连接预设

生成 CAN 设备页面请查阅 [自动识别与手动指定](references/contract.md) 的 0.5 章节，适用于 backend、auto、多适配器与离线演示。

## 0.6 多地址设备页

处理多模块聚合、英飞源 V1.08、单独或批量调压时，查阅 [多地址与受限设备驱动](references/contract.md) 的 0.6 章节。仅具备指定驱动的宿主可接受受限控制请求，普通页面与专版仍不可写入设备。

## 0.7 起的设备开发入口

新设备请使用相邻的 busstudio-device Skill 及其 references/sdk.md、references/ui.md 和 references/meter 示例。上文 0.6 专用驱动仅供历史迁移。新版在 protocol.js 中实现 createProtocol(sdk)，页面调用 BusStudio.command 并订阅 s.device。禁止新增厂商宿主分支。用新 Skill 的 scripts/verify.ps1 离线检查两种主题。
