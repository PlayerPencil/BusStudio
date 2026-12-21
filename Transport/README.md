# Link 接口与测试

依赖 .NET 10 和 System.IO.Ports 10.0.0。每个连接单独创建 Link，关闭后重建。StartAsync 成功表示端口打开，回调运行于后台线程。串口和 TCP 的 rx 是字节块，不能假设一块等于一帧；UDP 保留数据报边界。第二个参数是对端名称。断开事件以“断开：”开头。

- serial 配置 serialPort、baud、parity、dataBits、stopBits，协议 raw 或 rtu。
- tcp 使用 host、port，协议 raw 或 tcp。server 使用 localIp、port，仅 raw，最多 64 个客户端，发送为广播。
- udp、multicast 使用 host、port 作为目标，localIp、localPort 指定本地 IPv4 绑定。组播 localPort=0 默认使用目标端口，ttl 默认 1。关闭套接字后释放组成员资格。UDP 未筛选来源。
- Modbus 主站支持 01、02、03、04、05、06、15、16。地址从 0 开始。线圈写入每个值为 0 或 1。读返回打包位或大端寄存器，写返回四个回显字节。队列串行，timeoutMs 默认 1500。RTU 无事务号，遇到逾时应先确认总线恢复，避免相同格式的迟到响应。写超时不自动重试。原始收发模式与协议模式互斥。
- 真实串口、线路时序和现场网卡需要工位验收。

## 环回回归

将 Loopback.cs.txt 与本目录两个 .cs 文件复制到临时 .NET 10 控制台项目（测试文本改为 Program.cs），添加 System.IO.Ports 10.0.0 后执行 dotnet run -c Release。测试只使用 127.0.0.1，涵盖 TCP、UDP、IPv4 组播、RTU 请求向量、Modbus TCP 分片、迟到应答、写回显、异常响应、队列和超时。
