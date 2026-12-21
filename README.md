# 多协议上位机 · BusStudio

Windows x64 优先。参考 [DAPLinkAssistant 0f839a4](https://github.com/PlayerPencil/DAPLinkAssistant/tree/0f839a4) 的 .NET 10、WinForms、WebView2 本地网页与 JSON 消息架构，独立实现。无需烧录引擎或 Web 服务器。

## 试用离线原型

安装 .NET 10 SDK 和 Edge WebView2 Runtime 后在本目录执行 `dotnet run -c Release`。NuGet 自动还原 Microsoft.Web.WebView2 1.0.3537.50。自包含压缩包只需 WebView2 Runtime，完整解压后运行 BusStudio.exe。

默认每秒生成 10 帧模拟数据。点“导入设备描述”选择 profiles/motor.json，四项电池数据切换为三列电机仪表。两者解释同一组字节，仅用于演示。没有连接设备或发出控制命令。

- Program.cs 提供窗口、导入校验、模拟数据与消息桥。web/index.html 用文本节点绘制卡片。
- profiles/*.json 使用 UTF-8，version 固定为 1，title 为标题，columns 为 1 至 6。signals 按顺序布局，name 为名称，unit 为单位，offset 为从零开始的字节位置，支持 0 至 6，type 为小端 u16le 或 i16le。显示值为原始整数乘 scale，最多显示四位小数。限制 64 KiB、256 个信号。
- 示例帧 00 13 96 FF 28 01 56 00 按电池模板为 48.64 V、−10.6 A、29.6 ℃、86 %。
- 运行 `dotnet run -c Release -- --bench` 在程序输出目录生成 bench.log。隐藏窗口测试完成自动退出。

见 [开发规划](PLAN.md)。当前仅实现 M0，所有硬件和标准协议尚待接入。
## 产品规划与设计预览

请先读 [前端、独立专版与更新实施方案](docs/roadmap.md)，阶段顺序以新版为准。用浏览器打开 [交互设计稿](docs/preview.html)，可切换主题、设备、时间范围和工作台/专版模式。导出和更新仅演示交互。后续默认直接在项目目录交付，不生成压缩包。
