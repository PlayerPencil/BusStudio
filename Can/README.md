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

发送 ID 小于等于 0x7FF 为标准帧，更高为扩展帧。fd 由虚拟和 zcan 后端支持，打开后所有发送帧使用 FD，建议 CANopen 使用经典帧。数据长度 0–8，FD 另允许 12、16、20、24、32、48、64。当前接口不含远程帧、硬件时间戳、硬件过滤或自动总线恢复。

CanOpen 支持默认 COB-ID 的 NMT、1–4 字节加速 SDO、心跳、EMCY、PDO 帧识别。未覆盖分段、块传输、动态 PDO 映射、总线主站调度。ParseEds 提取对象名称，键格式为 1800:01。ParseDbc 支持 Intel、Motorola、有符号整数、线性缩放和简单多路复用，浮点与扩展复用会拒绝。标准与扩展帧数值相同的 ID 不能共用映射。

## 复测

在项目根目录运行 `dotnet run --project Can/tests/Can.Tests.csproj -c Release`。测试工程写入本机 LocalAppData 下的 BusStudio/CanTests，避免影响主工程。覆盖虚拟 1000 帧、错误长度、CANopen、DBC、EDS、SLCAN 解析与 gs_usb 时序。开发期另以临时原生测试桩验证五套 DLL 的调用及收发逻辑，测试桩未打包。真实设备需对照现场 SDK 头文件、型号、设备固件和驱动版本重新核验。逐项验证标准与扩展帧、断开恢复、双向编号计数和 FD 长帧。

## 参考

[周立功经典接口](https://www.zlg.cn/data/upload/software/Can/USBCAN_I_II__um.pdf)、[ZLG FD 设备](https://www.zlg.cn/can/can/product/id/223.html)、[ZLGCAN 手册镜像](https://www.scribd.com/document/978871144/使用手册-ZLGCAN接口函数使用手册)、[ZCAN 结构示例](https://github.com/guochuangjian/zlgcan_py/blob/master/zlgcan.py)、[广成接口手册](https://www.gcan.com.cn/3d05/9168/82da/d78c/c32a)、[PCAN-Basic](https://documentation.help/PCAN-Basic/CAN_Read.html)、[gs_usb 协议](https://github.com/torvalds/linux/blob/master/drivers/net/can/usb/gs_usb.c)、[SLCAN 参考](https://python-can.readthedocs.io/en/stable/_modules/can/interfaces/slcan.html)。
