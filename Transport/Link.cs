using System.Collections.Concurrent;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

/// <summary>One open/close lifetime. Callbacks are invoked on background threads.</summary>
public sealed partial class Link : IAsyncDisposable
{
    public RtuSlave? Slave { get; set; }
    private readonly ConcurrentDictionary<TcpClient,string> peerNames = new();
    public string? LocalEndpoint {get;private set;}
    public string[] Peers => peerNames.Values.Order(StringComparer.Ordinal).ToArray();
    public void SetLines(bool dtr,bool rts)
    {
        var port=serial??throw new IOException("请先连接串口");
        port.DtrEnable=dtr;
        if(port.Handshake is Handshake.None or Handshake.XOnXOff)port.RtsEnable=rts;
    }

    private readonly SemaphoreSlim bus = new(1, 1);
    private readonly ConcurrentDictionary<TcpClient, TaskCompletionSource> clients = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenRegistration external;
    private CancellationTokenRegistration shutdown;
    private SerialPort? serial;
    private TcpClient? client;
    private TcpListener? listener;
    private UdpClient? udp;
    private IPEndPoint? target;
    private Task? pump;
    private Action<byte[], string> receive = null!;
    private Action<string> report = null!;
    private int started;
    private int disposed;
    private string protocol = "raw";
    private int timeoutMs;
    private int interFrameMs;

    public async Task StartAsync(JsonElement config, Action<byte[], string> rx, Action<string> status, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("请为每次连接创建新的 Link");
        string Get(string key, string fallback = "") =>
            config.TryGetProperty(key, out var x) && !string.IsNullOrWhiteSpace(x.ToString()) ? x.ToString().Trim() : fallback;
        int Number(string key, int fallback) => int.Parse(Get(key, fallback.ToString()));
        receive = rx;
        report = status;
        string kind = Get("kind").ToLowerInvariant();
        protocol = Get("protocol", "raw").ToLowerInvariant();
        timeoutMs = Math.Clamp(Number("timeoutMs", 1500), 50, 60000);
        if (protocol != "raw" && (kind, protocol) is not (("tcp","tcp") or ("serial","rtu")))
            throw new ArgumentException("请选择串口 RTU 或 TCP 客户端 Modbus TCP，其他接口使用原始模式");

        if(Slave!=null&&(kind!="serial"||protocol!="raw"))throw new ArgumentException("RTU 从机仅可绑定原始串口");
        Slave?.ResetParser();
        var token = lifetime.Token;
        external = ct.Register(lifetime.Cancel);
        shutdown = token.Register(Stop);
        try
        {
            token.ThrowIfCancellationRequested();
            string host = Get("host", "127.0.0.1");
            IPAddress Local() => IPAddress.Parse(Get("localIp", "0.0.0.0"));
            int Port() => Number("port", 502);
            switch (kind)
            {
                case "serial":
                    var parity = Get("parity", "None").ToLowerInvariant() switch
                    {
                        "n" or "无" => Parity.None,
                        "e" or "偶" or "偶校验" => Parity.Even,
                        "o" or "奇" or "奇校验" => Parity.Odd,
                        "m" or "标记" => Parity.Mark,
                        "s" or "空格" => Parity.Space,
                        var p => Enum.Parse<Parity>(p, true)
                    };
                    var stop = Get("stopBits", "1").ToLowerInvariant() switch
                    {
                        "1" or "one" => StopBits.One, "1.5" or "onepointfive" => StopBits.OnePointFive,
                        "2" or "two" => StopBits.Two, _ => throw new ArgumentException("停止位应为 1、1.5 或 2")
                    };
                    serial = new SerialPort(Get("serialPort"), Number("baud",9600), parity, Number("dataBits",8), stop)
                    { ReadTimeout = 150, WriteTimeout = timeoutMs };
                    serial.Handshake=Enum.Parse<Handshake>(Get("handshake","None"),true);
                    serial.DtrEnable=bool.Parse(Get("dtr","false"));
                    if(serial.Handshake is Handshake.None or Handshake.XOnXOff)
                        serial.RtsEnable=bool.Parse(Get("rts","false"));
                    if(Slave!=null&&serial.DataBits!=8)throw new ArgumentException("RTU 从机需要 8 位数据位");
                    interFrameMs = (int)Math.Max(2, Math.Ceiling(42000.0 / serial.BaudRate));
                    await Task.Run(serial.Open, token).ConfigureAwait(false);
                    break;
                case "tcp":
                    client = new TcpClient { NoDelay = true };
                    using (var connect = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        connect.CancelAfter(Math.Max(timeoutMs, 5000));
                        await client.ConnectAsync(host, Port(), connect.Token).ConfigureAwait(false);
                        LocalEndpoint=client.Client.LocalEndPoint?.ToString();
                    }
                    break;
                case "server":
                    listener = new TcpListener(Local(), Port());
                    listener.Start();LocalEndpoint=listener.LocalEndpoint.ToString();
                    break;
                case "udp":
                case "multicast":
                    bool group = kind == "multicast";
                    var ip = (await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, token).ConfigureAwait(false)).First();
                    if (group && ip.GetAddressBytes()[0] is < 224 or > 239) throw new ArgumentException("请输入 IPv4 组播地址");
                    target = new IPEndPoint(ip, Port());
                    udp = new UdpClient(AddressFamily.InterNetwork);
                    var local = Local();
                    int bind = Number("localPort",0);
                    if (group)
                    {
                        if (bind == 0) bind = Port();
                        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    }
                    udp.Client.Bind(new IPEndPoint(group ? IPAddress.Any : local, bind));
                    LocalEndpoint=udp.Client.LocalEndPoint?.ToString();
                    if (group)
                    {
                        udp.JoinMulticastGroup(ip,local);
                        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, Math.Clamp(Number("ttl",1),0,255));
                        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface,local.GetAddressBytes());
                    }
                    else udp.EnableBroadcast = true;
                    break;
                default: throw new ArgumentException("未知接口类型");
            }
            token.ThrowIfCancellationRequested();
            pump = Task.Run(() => ReceiveLoop(token));
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ReceiveLoop(CancellationToken token)
    {
        try
        {
            if (serial != null)
            {
                var buffer = new byte[4096];
                while (!token.IsCancellationRequested)
                {
                    int n;
                    var slave=Slave;
                    bool gap=false;
                    if(slave!=null)
                    {
                        int timeout=slave.HasPending?interFrameMs:150;
                        if(serial.ReadTimeout!=timeout)serial.ReadTimeout=timeout;
                    }
                    try { n = serial.Read(buffer,0,buffer.Length); }
                    catch (TimeoutException) { if(slave==null||!slave.HasPending)continue; gap=true;n=0; }
                    if(n==0&&!gap)throw new EndOfStreamException("串口已断开");
                    var chunk=buffer[..n];
                    if(!gap)Dispatch(chunk,serial.PortName);
                    if(slave==null)continue;
                    foreach(var response in gap?slave.EndFrame():slave.Feed(chunk))
                    {
                        if(!gap)await Task.Delay(interFrameMs,token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        serial.Write(response,0,response.Length);
                        ModbusSent?.Invoke(response);
                    }
                }
            }
            else if (client != null) await ReadPeer(client,token).ConfigureAwait(false);
            else if (listener != null)
            {
                while (!token.IsCancellationRequested)
                {
                    var peer = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                    if (clients.Count >= 64) { peer.Dispose(); continue; }
                    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    clients[peer] = done;
                    _ = Serve(peer,done,token);
                }
            }
            else
            {
                while (!token.IsCancellationRequested)
                {
                    var result = await udp!.ReceiveAsync(token).ConfigureAwait(false);
                    Dispatch(result.Buffer,result.RemoteEndPoint.ToString());
                }
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                lifetime.Cancel();
                report("断开：" + ex.Message);
            }
        }
    }

    private async Task Serve(TcpClient peer, TaskCompletionSource done, CancellationToken token)
    {
        try
        {
            peerNames[peer]=peer.Client.RemoteEndPoint!.ToString()!;
            report("客户端接入 " + peerNames[peer]);
            await ReadPeer(peer,token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) report("客户端离开 " + ex.Message);
        }
        finally
        {
            peerNames.TryRemove(peer,out _);
            peer.Dispose();
            done.TrySetResult();
            clients.TryRemove(peer,out _);
        }
    }

    private async Task ReadPeer(TcpClient peer, CancellationToken token)
    {
        var data = new byte[8192];
        var name = peer.Client.RemoteEndPoint!.ToString()!;
        var stream = peer.GetStream();
        while (!token.IsCancellationRequested)
        {
            int n = await stream.ReadAsync(data,token).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException(name + " 已关闭连接");
            Dispatch(data[..n],name);
        }
    }

    public Task SendAsync(byte[] bytes,CancellationToken ct)=>SendAsync(bytes,ct,null);

    public async Task SendAsync(byte[] bytes, CancellationToken ct,string? peer)
    {
        if(Slave!=null)throw new InvalidOperationException("从机应答期间不能发送原始数据");
        if(!string.IsNullOrEmpty(peer)&&listener==null)throw new IOException("仅 TCP 服务端可指定客户端");
        if (protocol != "raw") throw new InvalidOperationException("发送原始数据请切换至原始模式");
        await bus.WaitAsync(ct).ConfigureAwait(false);
        try { await Transmit(bytes, ct,peer).ConfigureAwait(false); }
        finally { bus.Release(); }
    }

    private async Task Transmit(byte[] bytes, CancellationToken ct,string? selected=null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct,lifetime.Token);
        cts.CancelAfter(timeoutMs);
        var token = cts.Token;
        token.ThrowIfCancellationRequested();
        if (serial != null) await Task.Run(() => serial.Write(bytes,0,bytes.Length),token).ConfigureAwait(false);
        else if (client != null) await client.GetStream().WriteAsync(bytes,token).ConfigureAwait(false);
        else if (listener != null)
        {
            var peers = peerNames.Where(e=>string.IsNullOrEmpty(selected)||e.Value==selected).Select(e=>e.Key).ToArray();
            if (peers.Length == 0) throw new IOException("目标客户端未连接");
            await Task.WhenAll(peers.Select(async peer => await peer.GetStream().WriteAsync(bytes,token).ConfigureAwait(false))).ConfigureAwait(false);
        }
        else if (udp != null) await udp.SendAsync(bytes,target,token).ConfigureAwait(false);
        else throw new InvalidOperationException("通道未打开");
    }

    private void Stop()
    {
        listener?.Stop();
        client?.Dispose();
        udp?.Dispose();
        foreach (var peer in clients.Keys) peer.Dispose();
        try { serial?.Dispose(); } catch (IOException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed,1) != 0) return;
        external.Dispose();
        await lifetime.CancelAsync().ConfigureAwait(false);
        if (pump != null) await pump.ConfigureAwait(false);
        Stop();
        await Task.WhenAll(clients.Values.Select(x=>x.Task)).ConfigureAwait(false);
        shutdown.Dispose();
        lifetime.Dispose();
    }
}
