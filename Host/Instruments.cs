using System.Text.Json;
using System.IO.Ports;

sealed partial class Studio
{
    void RegisterInstruments()
    {
        void Add(string id,string title,params object[] configs){
            var p=new Profile(2,title,[],id,Connections:configs.Select(Wire.Element).ToArray());
            Register(p,DefaultConfig);
        }
        string serialPort=SerialPort.GetPortNames().Order().FirstOrDefault()??"COM1";
        Add("tool-can","CAN 调试助手",new{kind="can",backend="auto",bitrate=500000,protocol="raw"});
        Add("tool-serial","串口调试助手",new{kind="serial",serialPort,baud=115200});
        Add("tool-network","网口调试助手",new{kind="tcp",host="127.0.0.1",port=9000},
            new{kind="server",localIp="0.0.0.0",port=9000},new{kind="udp",host="127.0.0.1",port=9000,localPort=9001},
            new{kind="multicast",host="239.10.20.30",port=9000,localPort=9000,ttl=1});
        Add("tool-master","Modbus RTU 主机",new{kind="serial",serialPort,baud=9600,protocol="rtu",timeoutMs=1000});
        Add("tool-slave","Modbus RTU 从机",new{kind="serial",serialPort,baud=9600,protocol="raw"});
    }
    async Task InstrumentCommand(Session s,string type,JsonElement m)
    {
        switch(type){
            case "scan":{
                var ports=await Task.Run(CanDiscovery.SerialChoices);
                Post(new{type="ports",ports});
                if(m.Str("notify")=="True")Notice($"串口已刷新，共 {ports.Length} 个");
                if(m.Str("kind")=="can"){
                    try{var adapters=await Task.Run(CanDiscovery.Scan);Post(new{type="adapters",adapters});}
                    catch(Exception ex){Post(new{type="adapters",adapters=Array.Empty<object>(),error=ex.Message});}
                }
                break;
            }
            case "stopSchedule":s.CancelSequence();break;
            case "schedule":
                if(!s.IsTerminal||!s.Connected||s.Replaying)throw new IOException("请先打开调试通道");
                s.Schedule(m);break;
            case "lines":
                if(s.Link==null||s.Kind!="serial")throw new IOException("串口尚未打开");
                s.Link.SetLines(m.GetProperty("dtr").GetBoolean(),m.GetProperty("rts").GetBoolean());
                Notice("已更新串口控制线");break;
            case "slave":{
                var slave=s.Slave??throw new InvalidOperationException("未选择从机");
                if(m.TryGetProperty("unit",out var unit)){
                    if(s.Connected||s.Opening)throw new IOException("请先断开串口再更改站号");
                    slave.Unit=unit.GetByte();
                }
                var area=m.Num("area",3);var address=m.Num("address",0);var count=m.Num("count",16);
                if(count is <1 or >256||address<0||address>65536-count)throw new ArgumentException("地址或数量超出范围");
                if(m.TryGetProperty("values",out var raw)){
                    var values=raw.Deserialize<ushort[]>()!;
                    if(values.Length!=count)throw new ArgumentException("写入数量不一致");
                    slave.Write(area,address,values);
                }
                var result=slave.Read(area,address,count);
                Post(new{type="slave",unit=slave.Unit,area,address,values=result,requests=slave.Requests,replies=slave.Replies,
                    errors=slave.CrcErrors,exceptions=slave.Exceptions,broadcasts=slave.Broadcasts});
                break;
            }
        }
    }
}

sealed partial class Session
{
    public bool IsTerminal=>Profile.Id is "tool-can" or "tool-serial" or "tool-network";
    public RtuSlave? Slave {get;}=profile.Id=="tool-slave"?new():null;
    CancellationTokenSource? sequence;
    int sent;
    public object InstrumentState()=>new{type="instrument",scheduled=sequence!=null,sentCount=Volatile.Read(ref sent),
        localEndpoint=Link?.LocalEndpoint,peers=Link?.Peers??[],unit=Slave?.Unit};
    public void CancelSequence()=>sequence?.Cancel();
    public void Schedule(JsonElement m)
    {
        if(sequence!=null)throw new InvalidOperationException("请先停止当前发送任务");
        int interval=m.Num("interval"),count=m.Num("count");
        var items=m.GetProperty("items").EnumerateArray().Select(Outgoing.Parse).ToArray();
        if(interval is <10 or >60000||count is <0 or >1000000||items.Length is <1 or >32)throw new ArgumentException("发送周期或数量错误");
        sent=0;
        sequence=CancellationTokenSource.CreateLinkedTokenSource(Life.Token);
        _=RunSequence(sequence,items,count,interval);
    }
    async Task RunSequence(CancellationTokenSource run,Outgoing[] items,int count,int interval)
    {
        try{
            for(int i=0;count==0||i<count;i++){
                foreach(var item in items){
                    if(sent>0)await Task.Delay(interval,run.Token);
                    run.Token.ThrowIfCancellationRequested();
                    await SendItem(item,run.Token);
                    Interlocked.Increment(ref sent);
                }
            }
            Message=$"发送完成，共 {sent} 条";
        }catch(OperationCanceledException){}
        catch(Exception e){Message="发送停止 · "+e.Message;}
        finally{sequence=null;run.Dispose();}
    }
    public record Outgoing(uint Id,byte[] Bytes,bool? Extended,bool Remote,int Dlc,string? Peer)
    {
        public static Outgoing Parse(JsonElement m){
            var raw=m.Str("hex");
            if(raw.Length>131072)throw new ArgumentException("单次数据超过 64 KiB");
            return new(checked((uint)m.Num("id")),Convert.FromHexString(raw),
               m.TryGetProperty("extended",out var ext)?ext.GetBoolean():null,
               m.TryGetProperty("remote",out var r)&&r.GetBoolean(),m.Num("dlc"),m.Str("peer") is {Length:>0} peer?peer:null);
        }
    }
    public async Task SendItem(Outgoing item,CancellationToken ct)
    {
        if(!Connected||Replaying||Slave!=null||Config.Str("protocol") is "rtu" or "tcp")throw new IOException("当前通道不可直接发送");
        string target=item.Peer??(Kind switch{
            "udp" or "multicast" or "tcp"=>Config.Str("host")+":"+Config.Num("port"),
            "server"=>"全部客户端","serial"=>Config.Str("serialPort"),_=>Kind});
        if(Can!=null){
            await Can.SendAsync(item.Id,item.Bytes,ct,item.Extended,item.Remote,item.Dlc);
            target=$"0x{item.Id:X} CAN"+(Config.Str("fd")=="True"?" FD":"")+((item.Extended??item.Id>2047)?" EXT":" STD")+(item.Remote?$" RTR DLC={item.Dlc}":"");
        }else if(Link!=null)await Link.SendAsync(item.Bytes,ct,item.Peer);
        else throw new IOException("没有实际连接");
        Log(new(Stamp(),"TX",target,Hex(item.Bytes)));
    }
}
