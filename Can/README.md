# CAN 通道与协议

当前版本在 Windows x64 使用 CanLink。以下是后端开发状态，**所有硬件均未做实物验收**。在安装与设备匹配的官方驱动后，把 x64 SDK 及所需组件按厂商目录结构放在受信任的程序目录。原生库只按应用目录、System32 中的绝对路径查找。硬件 SDK 不进入源码仓库。首次验证使用独立测试总线，避免在工作设备上发送测试帧。

|backend|适配范围|依赖及限制|
|---|---|---|
|virtual|同一进程按 channel 分组，含发送端回显|队列上限 8192，满时拒绝新发送|
|pcan|PEAK USB 通道 0 至 15|PCANBasic.dll，经典帧|
|zlg|周立功 USBCAN-I/II|ControlCAN.dll 的 VCI_ 接口，deviceType 为 3 或 4，默认 4|
|zcan|USBCANFD-200U，deviceType 41，通道 0 或 1|zlgcan.dll，要求 ZCAN_SetValue 接口。经典帧与 FD 分队列接收，跨队列顺序不保证|
|gcan|广成 USBCAN-I/II|ECanVci.dll，型号 3 或 4，排除 II-FD|
|slcan|Lawicel ASCII 指令集|serialPort 和 baud，设备须响应关闭、速率和打开命令|
|gs_usb|candleLight 1D50:606F，首台设备|WinUSB 和 libusb-1.0.dll，接口 0，端点 81h/02h，经典帧|

通道、设备索引从零开始。同一物理设备一次只建议打开一个通道。适配器不自动配置终端电阻。ZCAN 示例配置如下。

~~~json
{"kind":"can","backend":"zcan","channel":0,"deviceIndex":0,"deviceType":41,"bitrate":500000,"fd":true,"brs":true,"dataBitrate":2000000}
~~~

默认按 ID 选择帧格式。CanLink.SendAsync 的 extended=true 可强制发送小 ID 扩展帧，false 限制标准帧。经典 CAN 远程请求传 remote=true、空数据及 dlc=0..8，接收回调的第三参数会包含 RTR DLC=n。远程请求不应作为数据帧解码。fd 由虚拟和 zcan 后端支持，打开后所有发送帧使用 FD，建议 CANopen 使用经典帧。数据长度 0–8，FD 另允许 12、16、20、24、32、48、64。当前接口不含硬件时间戳、硬件过滤或自动总线恢复。

CanOpen 支持默认 COB-ID 的 NMT、1–4 字节加速 SDO、心跳、EMCY、PDO 帧识别。未覆盖分段、块传输、动态 PDO 映射、总线主站调度。ParseEds 提取对象名称，键格式为 1800:01。ParseDbc 支持 Intel、Motorola、有符号整数、线性缩放和简单多路复用，浮点与扩展复用会拒绝。标准与扩展帧数值相同的 ID 不能共用映射。

## 自动识别

设 backend 为 auto（未指定时的默认值）可在连接时重新扫描。CanDiscovery.Scan() 仅检查 Windows 当前的 PnP 节点和 PCAN-Basic 的通道状态，不打开总线、不向串口发探测指令、不根据软件安装状态猜设备。只有一个可用目标时自动选用，多个可用目标需手动选择。没有检测到时不会回退到模拟接口。virtual 专供内部测试。

- PCAN-Basic 读取 CAN_GetValue 的 PCAN_CHANNEL_CONDITION 识别空闲 USB 通道。被占用通道仅提示，不自动选中。
- 其余接口基于当前 USB 名称、厂商、型号和 PnP 状态。识别明确的 USBCAN-I/II、USBCANFD-200U、标准 1D50:606F 设备和带 SLCAN/LAWICEL CANUSB 标识的 COM 口。缺少 DLL、型号不确定或同类多设备无法可靠匹配 SDK 索引时不自动选用。Windows PnP 与厂商 SDK 索引不保证一致。只呈现通用 USB 串口名称的 SLCAN 设备需要手选。
- 自动识别不探测总线位率、布线或终端电阻。厂商 SDK 兼容性、通道实际可用性以连接结果为准。ZLG/GCAN 双通道默认通道 0，可手选通道 1。

参考 [Windows SetupAPI](https://learn.microsoft.com/windows/win32/api/setupapi/nf-setupapi-setupdigetclassdevsw) 和 [PCAN 参数文档](https://www.peak-system.com/produktcd/Develop/PC%20interfaces/Windows/PCAN-Basic%20API/PCAN-Parameter_Documentation.pdf)。

## 复测

在项目根目录运行 `dotnet run --project Can/tests/Can.Tests.csproj -c Release`。测试工程写入本机 LocalAppData 下的 BusStudio/CanTests，避免影响主工程。覆盖虚拟 1000 帧、错误长度、CANopen、DBC、EDS、SLCAN 解析与 gs_usb 时序。开发期另以临时原生测试桩验证五套 DLL 的调用及收发逻辑，测试桩未打包。真实设备需对照现场 SDK 头文件、型号、设备固件和驱动版本重新核验。逐项验证标准与扩展帧、断开恢复、双向编号计数和 FD 长帧。

## 参考

[周立功经典接口](https://www.zlg.cn/data/upload/software/Can/USBCAN_I_II__um.pdf)、[ZLG FD 设备](https://www.zlg.cn/can/can/product/id/223.html)、[ZLGCAN 手册镜像](https://www.scribd.com/document/978871144/使用手册-ZLGCAN接口函数使用手册)、[ZCAN 结构示例](https://github.com/guochuangjian/zlgcan_py/blob/master/zlgcan.py)、[广成接口手册](https://www.gcan.com.cn/3d05/9168/82da/d78c/c32a)、[PCAN-Basic](https://documentation.help/PCAN-Basic/CAN_Read.html)、[gs_usb 协议](https://github.com/torvalds/linux/blob/master/drivers/net/can/usb/gs_usb.c)、[SLCAN 参考](https://python-can.readthedocs.io/en/stable/_modules/can/interfaces/slcan.html)。
