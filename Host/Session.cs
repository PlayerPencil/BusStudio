using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Text.Json;
using System.Threading.Channels;
using System.Text;

sealed class Recorder
{
    readonly Channel<Frame> queue=Channel.CreateBounded<Frame>(32768);
    readonly Task writer;
    public readonly string FileName;
    public int Lost;
    public Recorder(string file)
    {
        FileName=file;
        var stream=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),Encoding.UTF8);
        writer=Task.Run(async()=>{
            using(stream){
                await stream.WriteLineAsync("time,dir,id,hex");
                await foreach(var f in queue.Reader.ReadAllAsync())
                    await stream.WriteLineAsync($"{f.Time},{f.Dir},{f.Id},{f.Hex}");
            }
        });
    }
    public void Write(Frame f){if(!queue.Writer.TryWrite(f))Interlocked.Increment(ref Lost);}
    public async Task End(){queue.Writer.TryComplete();await writer;}
}

sealed partial class Session(Profile profile,JsonElement config) : IAsyncDisposable
{
    public Profile Profile=profile;
    public DevicePage? Page;
    public JsonElement Config=config;
    public string Kind=>Config.Str("kind","demo");
    public volatile bool Connected;
    public volatile Recorder? Recording;
    public string? Message;
    public string? CanReply;
    public string? LastFile;
    public CanDatabase? Database;
    public Dictionary<string,double>? Mapped;
    public readonly Channel<Frame> Frames=Channel.CreateBounded<Frame>(2048);
    public int Dropped;
    public Sample? Latest;
    public Link? Link;
    public CanLink? Can;
    public CancellationTokenSource Life=new();
    public bool Opening;
    readonly Dictionary<string,List<byte>> partials=new();
    readonly Queue<Frame> recent=new();
    int clock;
    public static string Stamp()=>DateTime.Now.ToString("HH:mm:ss.fff");
    public static string Hex(byte[] b)=>Convert.ToHexString(b);
    public Frame[] Recent(){lock(recent)return recent.ToArray();}
    public void Log(Frame f)
    {
        Recording?.Write(f);
        lock(recent){recent.Enqueue(f);if(recent.Count>4096)recent.Dequeue();}
        if(!Frames.Writer.TryWrite(f))Interlocked.Increment(ref Dropped);
    }
    void Publish(byte[] data,string time,double[]? cells=null)
        =>Interlocked.Exchange(ref Latest,new Sample(Profile.Decode(data),cells??[],Hex(data),time));
    public void TickDemo()
    {
        var demo=Profile.DemoFrames is {} frames?frames[(int)((uint)clock++%frames.Length)]:Profile.DemoHex;
        if(demo!=null){
            var sample=Convert.FromHexString(demo);var stamp=Stamp();
            Log(new(stamp,"RX","demo",demo));Publish(sample,stamp);return;
        }
        if(Profile.Id is not ("battery" or "motor" or "temperature"))return;
        var t=++clock*.1;
        double Wave(int n)=>Math.Sin(t*.8+n)+.28*Math.Cos(t*3+n)+.12*Math.Sin(t*19+n);
        int[] raw=Profile.Id switch{
            "motor"=>[2450+(int)(90*Wave(1)),1280+(int)(70*Wave(2)),460+(int)(15*Wave(0)),360+(int)(14*Wave(1))],
            "temperature"=>[230+(int)(12*Wave(0)),260+(int)(11*Wave(1)),290+(int)(13*Wave(2)),300+(int)(16*Wave(3))],
            _=>[5124+(int)(12*Wave(1)),-106+(int)(9*Wave(2)),296+(int)(7*Wave(0)),86]
        };
        var bytes=new byte[8];
        for(int i=0;i<4;i++)BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i*2),(short)raw[i]);
        var now=Stamp();Log(new(now,"RX","0x181",Hex(bytes)));
        Publish(bytes,now,Profile.Id=="battery"?Enumerable.Range(0,16).Select(i=>Math.Round(raw[0]/1600.0+Wave(i)*.004,3)).ToArray():[]);
    }
    void Receive(byte[] b,string peer)
    {
        var time=Stamp();
        Log(new(time,"RX",peer,Hex(b)));
        if(Profile.Signals.Length==0||Config.Str("protocol") is "tcp" or "rtu")return;
        if(Profile.FrameLength==0||Kind is "udp" or "multicast"){Publish(b,time);return;}
        lock(partials){
            if(!partials.TryGetValue(peer,out var buffer)){
                if(partials.Count>=256)partials.Clear();
                partials[peer]=buffer=[];
            }
            buffer.AddRange(b);
            int n=Profile.FrameLength, consumed=buffer.Count/n*n;
            if(consumed!=0){
                Publish(buffer.GetRange(consumed-n,n).ToArray(),time);
                buffer.RemoveRange(0,consumed);
            }
        }
    }
    void ReceiveCan(uint id,byte[] b,string flags)
    {
        string time=Stamp();
        if(flags.Contains(" RTR ")){Log(new(time,"RX",$"0x{id:X} {flags}","",id,flags.Contains(" EXT"),true,int.Parse(flags.Split("DLC=")[1])));return;}
        var info=Config.Str("protocol")=="canopen"?" "+CanOpen.Describe(id,b):"";
        if(id is >=0x581 and <=0x5ff)Interlocked.Exchange(ref CanReply,$"0x{id:X} {Hex(b)} {info}");
        Log(new(time,"RX",$"0x{id:X} {flags}"+info.Replace(',',' '),Hex(b),id,flags.Contains(" EXT"),false,b.Length));
        if(Profile.Sdk!=null)return;
        if(Database is {} db){
            var values=db.Decode(id,b);
            if(values.Count>0)Interlocked.Exchange(ref Mapped,values);
        }
        if(Profile.Signals.Length>0&&(Profile.CanId==null||Profile.CanId==id))Publish(b,time);
    }
    public async Task Open(JsonElement options)
    {
        if(Opening)throw new InvalidOperationException("正在连接");
        Opening=true;
        try{
            await Stop();
            Config=options.Clone();
            var ct=Life.Token;
            void Status(string msg){
                if(ct.IsCancellationRequested)return;
                Message=msg;if(msg.StartsWith("断开")||msg.StartsWith("CAN 接收中止"))Connected=false;
            }
            if(Kind=="can"){

                Can=new();
                await Can.StartAsync(Config,ReceiveCan,Status,ct);
            }else if(Kind!="demo"){
                Link=new(){Slave=Slave};
                Link.ModbusSent+=bytes=>Log(new(Stamp(),"TX",Kind,Hex(bytes)));
                await Link.StartAsync(Config,Receive,Status,ct);
            }
            ct.ThrowIfCancellationRequested();
            if(Profile.Sdk!=null)Scope=new();
            Connected=true;
            if(Profile.Poll is {} q&&Link!=null&&Config.Str("protocol") is "tcp" or "rtu")
                _=Task.Run(async()=>{
                    while(!ct.IsCancellationRequested&&Connected){
                        try{await Query(q.Unit,q.Function,q.Address,q.Count,[]);}
                        catch(Exception e){if(!ct.IsCancellationRequested)Message=e.Message;}
                        await Task.Delay(q.IntervalMs,ct);
                    }
                },ct);
        }catch{await Stop();throw;}
        finally{Opening=false;}
    }
    public async Task<byte[]> Query(byte unit,byte func,ushort address,ushort count,ushort[] values)
    {
        var ct=Life.Token;
        var reply=await (Link??throw new IOException("请连接 Modbus 通道")).ModbusAsync(unit,func,address,count,values,ct);
        ct.ThrowIfCancellationRequested();
        if(func<=4&&(Profile.Poll==null||Profile.Poll is {} q&&unit==q.Unit&&func==q.Function&&address==q.Address&&count==q.Count))Publish(reply,Stamp());
        return reply;
    }
    public async Task Send(uint id,byte[] bytes)
    {
        if(!Connected)throw new IOException("未连接");
        if(Can!=null)await Can.SendAsync(id,bytes,Life.Token);
        else if(Link!=null)await Link.SendAsync(bytes,Life.Token);
        else if(Kind=="demo")Publish(bytes,Stamp());
        else throw new IOException("当前不可发送");
        Log(new(Stamp(),"TX",Can!=null?$"0x{id:X}":Kind,Hex(bytes)));
    }
    public async Task Replay(string file)
    {
        await Stop();
        var ct=Life.Token;
        Connected=true;
        try{
            await Task.Run(async()=>{
                TimeSpan? previous=null;
                foreach(var line in File.ReadLines(file).Skip(1)){
                    ct.ThrowIfCancellationRequested();
                    var parts=line.Split(',');
                    if(parts.Length!=4||!TimeSpan.TryParse(parts[0],out var now))throw new InvalidDataException("记录格式错误");
                    if(previous.HasValue)await Task.Delay(Math.Clamp((int)(now-previous.Value).TotalMilliseconds,0,2000),ct);
                    previous=now;
                    var bytes=Convert.FromHexString(parts[3]);
                    Log(new(parts[0],parts[1],parts[2],parts[3]));
                    if(parts[1]=="RX"&&Config.Str("protocol") is not ("tcp" or "rtu"))Publish(bytes,parts[0]);
                }
            },ct);
        }finally{if(!ct.IsCancellationRequested)Connected=false;}
    }
    public bool Replaying;
    public async Task FinishRecord()
    {
        var r=Recording;Recording=null;
        if(r!=null){
            await r.End();LastFile=r.FileName;
            if(r.Lost!=0)throw new IOException($"记录写入队列溢出，丢失 {r.Lost} 帧");
        }
    }
    public async Task Stop()
    {
        Connected=false;
        Scope=null;CancelSequence();
        var old=Life;old.Cancel();
        var l=Link;var c=Can;Link=null;Can=null;
        if(l!=null)await l.DisposeAsync();
        if(c!=null)await c.DisposeAsync();
        old.Dispose();Life=new();
        partials.Clear();Latest=null;Mapped=null;
        while(Frames.Reader.TryRead(out _)){}
        await FinishRecord();
    }
    public async ValueTask DisposeAsync(){await Stop();Life.Dispose();}
}
