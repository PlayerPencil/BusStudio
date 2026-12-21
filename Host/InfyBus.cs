using System.Buffers.Binary;
using System.Text.Json;

// InfyPower V1.08, sections 2.3, 3.1 and 3.6. No output enable or broadcast writes.
sealed class InfyBus(Session session)
{
    internal const string Key="infypower-v108";
    internal sealed class Module(int address)
    {
        public int Address=>address;
        public long StatusAt,SampleAt,LimitsAt,Deadline;
        public bool Online=>StatusAt>0&&Environment.TickCount64-StatusAt<12000;
        public bool Fresh=>Online&&SampleAt>0&&Environment.TickCount64-SampleAt<12000;
        public int Age=>(int)((Environment.TickCount64-StatusAt)/1000);
        public int Group {get;set;}
        public int Temperature {get;set;}
        public int Flags {get;set;}
        public bool Off=>(Flags&0x100)!=0;
        public double Voltage {get;set;}
        public double Current {get;set;}
        public int MinV {get;set;}
        public int MaxV {get;set;}
        public double MaxA {get;set;}
        public int Watts {get;set;}
        public double? External {get;set;}
        public double? Available {get;set;}
        public double? SetV {get;set;}
        public double? SetA {get;set;}
        public string Result {get;set;}="";
        public bool Ready=>Fresh&&LimitsAt>0&&Environment.TickCount64-LimitsAt<60000&&MaxV>=MinV&&MaxV>0&&MaxA>0&&Watts>0
            &&(Flags&0x7EBE3D)==0;
        public int RequestedV,RequestedA;
    }
    readonly object gate=new();
    readonly SortedDictionary<int,Module> nodes=new();
    readonly Queue<(int address,int mv,int ma)> writes=new();
    readonly Queue<(int address,int cmd)> reads=new();
    readonly CancellationTokenSource cancel=new();
    bool running,scanning;
    int cursor,round;
    string note="";
    public string Token {get;}=Guid.NewGuid().ToString("N");
    public bool Running {get{lock(gate)return running;}}
    public JsonElement Snapshot(bool preview=false,bool readOnly=false){
        lock(gate){
            Expire();
            return Wire.Element(new{type="infy",preview,readOnly,token=Token,id=session.Profile.Id,running,scanning,note,
                busy=writes.Count>0||nodes.Values.Any(n=>n.Deadline>0),modules=nodes.Values.ToArray()});
        }
    }
    void Expire(){
        foreach(var n in nodes.Values)if(n.Deadline!=0&&Environment.TickCount64>=n.Deadline){
            n.Deadline=0;n.Result="应答超时，结果未知";
        }
    }
    internal static uint Id(int cmd,int address)=>(uint)(0x028000F0|(cmd<<16)|(address<<8));
    internal static byte[] Encode(int mv,int ma){
        var data=new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(data,mv);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4),ma);
        return data;
    }
    public void Receive(uint id,byte[] data){
        int a=(int)(id&255),cmd=(int)((id>>16)&63),err=(int)(id>>26);
        if(data.Length!=8||(id&0x03C0FF00)!=0x0280F000||a>59||cmd is not (4 or 9 or 10 or 12 or 28))return;
        int Word(int i)=>BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i));
        uint DWord(int i)=>BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i));
        lock(gate){
            if(!running)return;
            Expire();
            long now=Environment.TickCount64;
            if(!nodes.TryGetValue(a,out var n)){
                if(cmd!=4||err!=0)return;
                nodes[a]=n=new(a);
            }
            if(err!=0){
                if(cmd==28&&n.Deadline>0){n.Result=$"模块拒绝 · 错误 {err}";n.Deadline=0;}
                return;
            }
            switch(cmd){
                case 4:
                    if(!n.Online){n.LimitsAt=n.SampleAt=0;n.External=n.Available=n.SetV=n.SetA=null;}
                    n.StatusAt=now;n.Group=data[2];n.Temperature=(sbyte)data[4];
                    n.Flags=(data[5]<<16)|Word(6);break;
                case 9:n.SampleAt=now;n.Voltage=DWord(0)/1000d;n.Current=DWord(4)/1000d;break;
                case 10:n.MaxV=Word(0);n.MinV=Word(2);n.MaxA=Word(4)/10d;n.Watts=Word(6)*10;n.LimitsAt=now;break;
                case 12:n.External=Word(0)/10d;n.Available=Word(2)/10d;break;
                case 28:
                    if(n.Deadline==0)return;
                    n.Deadline=0;n.SetV=DWord(0)/1000d;n.SetA=DWord(4)/1000d;
                    n.Result=DWord(0)==n.RequestedV&&DWord(4)==n.RequestedA?"设定值已确认":"回报值有差异，请核对";break;
            }
        }
    }
    internal static void Check(Module n,int mv,int ma){
        if(!n.Ready||mv<=0||ma<=0||mv<n.MinV*1000||mv>n.MaxV*1000||ma>Math.Round(n.MaxA*1000)
            ||(long)mv*ma>(long)n.Watts*1000000)
            throw new IOException($"地址 {n.Address} 状态或限值不满足要求，请检查电压、电流和额定功率");
    }
    public void Set(int[] targets,int mv,int ma,bool commit){
        lock(gate){
            Expire();
            if(!running||scanning||writes.Count>0||nodes.Values.Any(n=>n.Deadline>0))throw new IOException("请等待扫描或上一批设定完成");
            if(targets.Length is <1 or >60||targets.Distinct().Count()!=targets.Length)throw new IOException("请选择有效地址");
            foreach(var a in targets){
                if(!nodes.TryGetValue(a,out var n))throw new IOException("模块未识别");
                Check(n,mv,ma);
            }
            if(commit)foreach(var a in targets){nodes[a].Result="等待发送";writes.Enqueue((a,mv,ma));}
        }
    }
    public void Start(){
        lock(gate){
            if(running)return;
            nodes.Clear();
            running=scanning=true;cursor=0;note="扫描地址 0–59";
        }
        _=Task.Run(Loop);
    }
    public void Stop(){
        lock(gate){running=scanning=false;writes.Clear();reads.Clear();nodes.Clear();}
        cancel.Cancel();
    }
    (int address,int cmd,byte[] data)? Next(){
        lock(gate){
            Expire();
            if(!running)return null;
            if(writes.TryDequeue(out var w)){
                var n=nodes[w.address];
                try{Check(n,w.mv,w.ma);}catch(IOException){n.Result="状态变化，未发送";return null;}
                n.Deadline=Environment.TickCount64+1500;n.RequestedV=w.mv;n.RequestedA=w.ma;
                n.SetV=n.SetA=null;n.Result="等待应答";
                return (w.address,28,Encode(w.mv,w.ma));
            }
            if(scanning&&cursor<60)return(cursor++,4,new byte[8]);
            scanning=false;
            if(reads.Count==0){
                var active=nodes.Values.Where(n=>n.Online).ToArray();
                note=active.Length==0?"未发现在线模块，正在重新扫描":"持续轮询中";
                if(active.Length==0){scanning=true;cursor=0;return null;}
                int stride=Math.Max(1,(active.Length+11)/12);
                for(int i=0;i<active.Length;i++){
                    var n=active[i];
                    reads.Enqueue((n.Address,4));reads.Enqueue((n.Address,9));
                    if(i%stride!=round%stride)continue;
                    if(n.LimitsAt==0||Environment.TickCount64-n.LimitsAt>20000)reads.Enqueue((n.Address,10));
                    else reads.Enqueue((n.Address,12));
                }
                round++;
            }
            var r=reads.Dequeue();return(r.address,r.cmd,new byte[8]);
        }
    }
    async Task Loop(){
        try{
            while(session.Connected&&!cancel.IsCancellationRequested){
                if(Next() is {} p)await session.SendItem(new(Id(p.cmd,p.address),p.data,true,false,8,null),cancel.Token);
                await Task.Delay(52,cancel.Token);
            }
        }catch(OperationCanceledException){}
        catch(Exception e){lock(gate)note="轮询中断 · "+e.Message;}
        finally{lock(gate){running=scanning=false;writes.Clear();}}
    }
}

sealed partial class Session
{
    public InfyBus? Infy;
    public void ClearInfy(){Interlocked.Exchange(ref Infy,null)?.Stop();}
}

sealed partial class Studio
{
    bool infyDialog;
    void InfyCommand(Session s,JsonElement m){
        if(smoke||infyDialog||s.Page==null||s.Profile.Driver!=InfyBus.Key||s.Infy is not {} bus||
            !s.Connected||s.Replaying||s.Can==null||m.Str("token")!=bus.Token||m.Str("id")!=s.Profile.Id)return;
        string action=m.Str("action");
        if(action=="stop"&&bus.Running){
            if(MessageBox.Show(this,"停止轮询不会发送关机命令。通信中断可能导致模块超时关机。确认停止？","停止模块轮询",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes&&s.Infy==bus){s.ClearInfy();s.Infy=new(s);}return;
        }
        string text;int[] addresses=[];int mv=0,ma=0;
        if(action=="start"&&!bus.Running){
            text="将以监控地址 0xF0 扫描 0–59 并持续轮询。切换页面后仍继续。\n\n通信恢复可能让先前处于开机状态的模块按上次设定恢复输出。请确认现场允许恢复输出，且无其他主控冲突。\n\n开始通信？";
        }else if(action=="set"&&!runtime){
            addresses=m.GetProperty("addresses").Deserialize<int[]>()!;
            mv=m.Num("mv");ma=m.Num("ma");bus.Set(addresses,mv,ma,false);
            text=$"将逐台设置 {addresses.Length} 台模块，地址 {string.Join(", ",addresses)}\n每台电压 {mv/1000m} V，每台限流 {ma/1000m} A。\n\n开机中的模块可能立即改变输出。请确认设备型号、负载能力、并联母线和目标地址。批量操作可能部分成功。\n\n确认下发？";
        }else return;
        infyDialog=true;
        try{
            if(MessageBox.Show(this,text,"英飞源 CAN · 确认实际操作",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(active!=s||!s.Connected||s.Infy!=bus)return;
            if(action=="start")bus.Start();else bus.Set(addresses,mv,ma,true);
        }finally{infyDialog=false;}
    }
}
