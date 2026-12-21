# Link 接口与测试

依赖 .NET 10 和 System.IO.Ports 10.0.0。每个连接单独创建 Link，关闭后重建。StartAsync 成功表示端口打开，回调运行于后台线程。串口和 TCP 的 rx 是字节块，不能假设一块等于一帧；UDP 保留数据报边界。第二个参数是对端名称。断开事件以“断开：”开头。

- serial 配置 serialPort、baud、parity、dataBits、stopBits，协议 raw 或 rtu。parity 支持 None/Even/Odd/Mark/Space，handshake 可选 None/XOnXOff/RequestToSend/RequestToSendXOnXOff。dtr、rts 默认 false，硬件流控接管 RTS 时不可手动调整；无硬件流控时还可在连接中调用 SetLines(dtr,rts)。
- tcp 使用 host、port，协议 raw 或 tcp。server 使用 localIp、port，仅 raw，最多 64 个客户端，未指定客户端时群发。Link.Peers 为已连接的 IP:端口数组，通过 SendAsync(bytes,ct,peer) 单发，若目标下线则报错，不回退到群发。
- udp、multicast 使用 host、port 作为目标，localIp、localPort 指定本地 IPv4 绑定。组播 localPort=0 默认使用目标端口，ttl 默认 1。关闭套接字后释放组成员资格。UDP 未筛选来源。
- Modbus 主站支持 01、02、03、04、05、06、15、16。地址从 0 开始。线圈写入每个值为 0 或 1。读返回打包位或大端寄存器，写返回四个回显字节。队列串行，timeoutMs 默认 1500。RTU 无事务号，遇到逾时应先确认总线恢复，避免相同格式的迟到响应。写超时不自动重试。原始收发模式与协议模式互斥。
- 真实串口、线路时序和现场网卡需要工位验收。

## RTU 从机

在打开前指定 Link.Slave 为 RtuSlave 实例并设置 Unit（1–247，默认 1）。通道为 serial，协议 raw，8 数据位。使用独立串口接收任务按功能码和长度解析请求，分片可以跨读取累积，串口空闲后丢弃不完整帧。CRC 错误及其他站号静默忽略，广播写入不应答。不支持功能、地址越界和非法值分别返回 01、02、03 异常。串口任务串行应答，硬件流控或设备阻塞时受串口写超时约束。Windows 调度和 USB 串口缓冲会影响实际帧间隔，不属于硬实时实现。

|区号|区域|主站功能码|本地值|
|---|---|---|---|
|1|线圈|01、05、15|0 或 1|
|2|离散输入|02|0 或 1|
|3|保持寄存器|03、06、16|0–65535|
|4|输入寄存器|04|0–65535|

四区独立，各 65536 个地址，按 0 基寻址，初值均为 0。允许本地 Read(area,address,count) 和 Write(area,address,values) 预置及编辑全部区域。保留同一 RtuSlave 实例即可在通道重连后保留内存状态。Requests 统计目标站和广播中 CRC 有效的请求，Replies 为生成的应答帧数量，不代表物理设备确认；CrcErrors 包含不完整的超时帧。Exceptions 为生成的异常响应，Broadcasts 为广播帧数量。RS-485 需要支持自动收发方向的转换器，不处理本地回显。

## 环回回归

PowerShell 7.4+ 在仓库根目录执行 ./Transport/Check.ps1，或加 -DotNet 指向 .NET 10 的 dotnet.exe，-Work 指定临时目录。测试只使用本机环回和内存帧，覆盖 TCP 双向、服务端指定客户端与群发、UDP、IPv4 组播、RTU 请求与响应、Modbus TCP 分片和超时、从机四区读写、异常、广播、错误 CRC、最大写入及重同步。使用实体串口前应在隔离工位用一对串口交叉验证。
