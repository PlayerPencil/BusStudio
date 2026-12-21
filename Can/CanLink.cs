using System.Text.Json;
using System.Threading.Channels;

/// <summary>One CAN channel. Zero-based hardware channel; IDs above 0x7FF use extended frames.</summary>
public sealed class CanLink : IAsyncDisposable
{
    private readonly object gate = new();
    private CancellationTokenSource? life;
    private ICanPort? port;
    private Task? reader;
    private bool closed, fd, brs;

    public Task StartAsync(JsonElement config, Action<uint,byte[],string> rx, Action<string> status, CancellationToken ct)
    {
        var options = config.Clone();
        return Task.Run(() =>
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                if (life != null) throw new InvalidOperationException("CAN 通道已打开");
                int Number(string key,int fallback) => options.TryGetProperty(key,out var v) ? v.GetInt32() : fallback;
                string Str(string key,string fallback) => options.TryGetProperty(key,out var v) ? v.GetString() ?? fallback : fallback;
                var backend = Str("backend","auto");
                var detected=backend=="auto"?CanDiscovery.Select(CanDiscovery.Scan()):null;
                if(detected!=null)backend=detected.Backend;
                string serial=detected?.SerialPort??Str("serialPort","");
                int channel=Number("channel",0), rate=Number("bitrate",500000), device=Number("deviceIndex",0);
                if(detected!=null){
                    if(backend=="pcan")channel=detected.Channel;
                    device=detected.DeviceIndex;
                }
                if(channel is <0 or >255 || device is <0 or >255 || rate is <1000 or >1000000)
                    throw new ArgumentException("CAN 通道、设备索引或位率错误");
                fd=options.TryGetProperty("fd",out var f)&&f.ValueKind==JsonValueKind.True;
                brs=!options.TryGetProperty("brs",out var brsOpt)||brsOpt.ValueKind==JsonValueKind.True;
                if(fd && backend is not ("zcan" or "virtual"))throw new NotSupportedException("此后端仅支持经典 CAN");
                port = backend switch {
                    "virtual" => new VirtualCan(channel),
                    "zcan" => new ZcanPort(device,channel,rate,Number("dataBitrate",2000000),detected?.DeviceType??Number("deviceType",41)),
                    "pcan" => new PeakPort(channel,rate),
                    "zlg" or "gcan" => new VciPort(backend,device,channel,rate,detected?.DeviceType??Number("deviceType",4)),
                    "slcan" => new SlcanPort(serial,Number("baud",115200),rate),
                    "gs_usb" when device==0 => new GsPort(channel,rate),
                    _ => throw new NotSupportedException("CAN 后端或设备索引不支持")
                };
                if(detected!=null)status(backend=="pcan"?$"已识别 {detected.Name}":$"已识别 {detected.Name} · 通道 {channel}");
                life = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var token = life.Token;
                reader=Task.Run(async ()=>{
                    try
                    {
                        while(!token.IsCancellationRequested)
                        {
                            CanPacket? packet;
                            lock(gate) packet = token.IsCancellationRequested ? null : port.Receive();
                            if(packet is { } frame)
                            {
                                rx(frame.Id,frame.Data,(frame.Fd?"CAN FD":"CAN")+(frame.Extended?" EXT":" STD")+(frame.Brs?" BRS":"")+(frame.Esi?" ESI":"")+(frame.Remote?$" RTR DLC={frame.Dlc}":""));
                            }
                            else await Task.Delay(2,token);
                        }
                    }
                    catch(OperationCanceledException) when(token.IsCancellationRequested) {}
                    catch(Exception ex){ life.Cancel(); status($"CAN 接收中止：{ex.Message}"); }
                });
            }
        },ct);
    }

    public Task SendAsync(uint id,byte[] data,CancellationToken ct,bool? extended=null,bool remote=false,int dlc=0)
    {
        if(id>0x1fffffff || (data.Length>8 && (!fd || data.Length is not (12 or 16 or 20 or 24 or 32 or 48 or 64))))
            throw new ArgumentException("CAN ID 限 29 位，经典帧限 8 字节，FD 长帧支持 12/16/20/24/32/48/64 字节");
        if(extended==false&&id>0x7ff)throw new ArgumentException("标准帧 ID 不能超过 0x7FF");
        if(remote&&(fd||data.Length!=0||dlc is <0 or >8))throw new ArgumentException("远程帧仅用于经典 CAN，数据为空，DLC 0–8");
        var frame = new CanPacket(id,data.ToArray(),extended??id>0x7ff,fd,fd&&brs,Remote:remote,RemoteLength:(byte)dlc);
        return Task.Run(()=>{
            lock(gate)
            {
                ct.ThrowIfCancellationRequested();
                if(closed || life is not {IsCancellationRequested:false}) throw new IOException("CAN 通道未连接");
                port!.Send(frame);
            }
        },ct);
    }

    public async ValueTask DisposeAsync()
    {
        lock(gate)
        {
            if(closed)return;
            closed=true;
            life?.Cancel();
        }
        try { if(reader!=null) await reader.ConfigureAwait(false); }
        finally { life?.Dispose(); port?.Dispose(); }
    }
}

internal readonly record struct CanPacket(uint Id, byte[] Data, bool Extended,bool Fd=false,bool Brs=false,bool Esi=false,bool Remote=false,byte RemoteLength=0)
{
    public byte Dlc=>Remote?RemoteLength:(byte)Data.Length;
}
internal interface ICanPort : IDisposable
{
    void Send(CanPacket frame);
    CanPacket? Receive();
}

/// <summary>All participants including the sender see the frame on their own queue.</summary>
internal sealed class VirtualCan : ICanPort
{
    private static readonly HashSet<VirtualCan> Group=[];
    private readonly Channel<CanPacket> queue=Channel.CreateBounded<CanPacket>(8192);
    private readonly int channel;
    public VirtualCan(int number){channel=number;lock(Group)Group.Add(this);}
    public void Send(CanPacket frame)
    {
        lock(Group)
        {
            foreach(var target in Group.Where(t=>t.channel==channel))
                if(target.queue.Reader.Count>=8192)throw new IOException("虚拟 CAN 接收队列已满");
            foreach(var target in Group.Where(t=>t.channel==channel))
                target.queue.Writer.TryWrite(frame with { Data=frame.Data.ToArray() });
        }
    }
    public CanPacket? Receive()=>queue.Reader.TryRead(out var p)?p:null;
    public void Dispose(){lock(Group)Group.Remove(this);}
}
