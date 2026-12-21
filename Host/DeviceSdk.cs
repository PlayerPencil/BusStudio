using System.Text.Json;

// A query rule is a finite list of exact payloads with an optional CAN ID progression.
record QueryRule(string Kind,string Hex,uint Id=0,uint Step=0,int Count=1,bool Extended=false)
{
    public Session.Outgoing Packet(int index){
        if(index<0||index>=Count||Count is <1 or >256||string.IsNullOrEmpty(Hex)||Hex.Length>512)
            throw new InvalidDataException("查询序号、数量或数据长度无效");
        uint id=checked(Id+Step*(uint)index);
        var data=Convert.FromHexString(Hex);
        if(Kind=="can"?(id>(Extended?0x1fffffff:0x7ff)||data.Length>64):(id!=0||Extended||Count!=1||Step!=0))
            throw new InvalidDataException("查询标识或长度无效");
        return new(id,data,Extended,false,0,null);
    }
    public string Describe()=>Kind=="can"?$"{(Extended?"EXT":"STD")} 0x{Id:X} + 0x{Step:X} × [0..{Count-1}]  {Hex}":Kind+"  "+Hex;
}
record SdkSpec(int Version,QueryRule[]? Queries=null,bool Write=false,int IntervalMs=60,string Warning="",bool ClassicOnly=false,JsonElement? Options=null)
{
    public QueryRule[] For(string kind)=>(Queries??[]).Where(q=>q.Kind==kind).ToArray();
    public void Validate(Profile p){
        if(Version!=1||IntervalMs is <20 or >60000||Warning.Length>500||Queries?.Length>32||p.Poll!=null||
            p.Connections is not {Length:>0} links||links.Any(c=>c.Str("kind")=="demo"||c.Str("protocol","raw")!="raw"))
            throw new InvalidDataException("SDK v1 需要明确的原始通信接口及 20–60000 ms 发送间隔");
        foreach(var q in Queries??[]){
            if(q==null||!p.Allows(q.Kind)||q.Kind=="server")throw new InvalidDataException("不允许此查询接口");
            q.Packet(q.Count-1);
        }
    }
}
sealed class SdkScope
{
    public readonly string Token=Guid.NewGuid().ToString("N");
    public bool Polling,Sending,Writing;
    public long Last,Expires;
    public readonly Queue<Session.Outgoing> Approved=new();
    public void Clear(){Approved.Clear();Polling=false;}
    public static Session.Outgoing Parse(JsonElement frame,string kind){
        var packet=Session.Outgoing.Parse(frame);
        if(packet.Bytes.Length>4096||packet.Remote||packet.Peer?.Length>256||
           (kind=="can"?(packet.Bytes.Length>64||packet.Id>(packet.Extended==true?0x1fffffff:0x7ff)||packet.Peer!=null):
           (packet.Bytes.Length==0||packet.Id!=0||packet.Extended==true||(kind=="server")!=(packet.Peer!=null))))
            throw new InvalidDataException("写入帧无效，TCP 服务端需指定单个客户端");
        return packet;
    }
}
sealed partial class Session
{
    public SdkScope? Scope;
}
sealed partial class Studio
{
    bool asking;
    bool Approve(Session s,string title,string details){
        if(asking||smoke||s!=active||!s.Connected||closing)return false;
        asking=true;
        try{
            using var form=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,Size=new(720,490),MinimizeBox=false,MaximizeBox=false};
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new(6)};
            var no=new Button{Text="取消",DialogResult=DialogResult.Cancel,AutoSize=true};
            var yes=new Button{Text="确认"+title,DialogResult=DialogResult.OK,AutoSize=true};
            buttons.Controls.AddRange([no,yes]);form.CancelButton=no;
            var view=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
                Font=new Font("Microsoft YaHei UI",10),Text=(s.Profile.Title+" · "+s.Kind+"\n"+details).Replace("\n","\r\n")};
            form.Controls.Add(view);form.Controls.Add(buttons);form.ActiveControl=no;
            return form.ShowDialog(this)==DialogResult.OK&&active==s&&s.Connected&&!closing;
        }finally{asking=false;}
    }
    async Task SdkCommand(JsonElement m){
        string id=m.Str("id"),token=m.Str("token"),op=m.Str("op");
        int req=m.Num("req");
        void Reply(bool ok,string error="")=>Post(new{type="sdkReply",id,token,req,ok,error});
        if(smoke||!devices.TryGetValue(id,out var s)||s.Scope is not {} scope||scope.Token!=token||
            s.Profile.Sdk is not {} spec||s.Page?.Protocol==null||!s.Connected||s.Replaying||s.Opening){Reply(false,"设备会话未连接");return;}
        bool Live()=>s.Connected&&s.Scope==scope&&!closing;
        try{
            var rules=spec.For(s.Kind);
            if(op=="start"){
                if(!scope.Polling){
                    if(rules.Length==0)throw new IOException("未声明查询帧");
                    var prompt="确认此设备包可信并已核对以下查询帧。切换页面后仍会持续通信。\n"+spec.Warning+"\n\n"+string.Join("\n",rules.Select(r=>r.Describe()));
                    if(!Approve(s,"启动轮询",prompt)||!Live()){Reply(false,"取消启动");return;}
                    scope.Polling=true;
                }
            }else if(op=="stop"){
                if(!Approve(s,"停止轮询",spec.Warning+"\n停止通信不等同于设备关机。")||!Live()){Reply(false,"取消停止");return;}
                scope.Clear();
            }else if(op=="authorize"){
                if(runtime||!spec.Write||scope.Writing||asking)throw new IOException("未授权写入");
                var frames=m.GetProperty("frames");
                if(frames.GetArrayLength() is <1 or >128)throw new IOException("批次限 1–128 帧");
                var packets=frames.EnumerateArray().Select(f=>SdkScope.Parse(f,s.Kind)).ToArray();
                var summary=m.Str("summary");
                if(summary.Length>800||packets.Sum(p=>p.Bytes.Length)>12000)throw new IOException("请缩小写入批次");
                string Describe(Session.Outgoing p)=>(s.Kind=="can"?$"{(p.Extended==true?"EXT":"STD")} 0x{p.Id:X8}":p.Peer??s.Kind)+"  "+Convert.ToHexString(p.Bytes);
                var text=$"即将写入 {packets.Length} 帧。可能立即改变硬件输出，批次可能部分成功。\n{spec.Warning}\n\n设备页提供的说明\n{summary}\n\n实际发送内容（按顺序，每帧仅一次）\n"+string.Join("\n",packets.Select(Describe));
                scope.Approved.Clear();
                if(!Approve(s,"写入设备",text)||!Live()){Reply(false,"取消写入");return;}
                foreach(var p in packets)scope.Approved.Enqueue(p);
                scope.Expires=Environment.TickCount64+Math.Min(120000,10000+packets.Length*spec.IntervalMs*3);
            }else if(op=="discard"){scope.Approved.Clear();}
            else if(op is "query" or "next"){
                if(scope.Sending)throw new IOException("上次发送尚未完成");
                Session.Outgoing packet;
                if(op=="query"){
                    int rule=m.Num("rule",-1);
                    if(!scope.Polling||rule<0||rule>=rules.Length)throw new IOException("查询尚未批准");
                    packet=rules[rule].Packet(m.Num("index"));
                }else{
                    if(runtime||!spec.Write||s!=active||Environment.TickCount64>scope.Expires||!scope.Approved.TryDequeue(out packet!))
                        throw new IOException("写入许可过期或设备已切换");
                }
                scope.Sending=true;scope.Writing=op=="next";
                try{
                    int delay=(int)Math.Clamp(scope.Last+spec.IntervalMs-Environment.TickCount64,0,spec.IntervalMs);
                    if(delay>0)await Task.Delay(delay,s.Life.Token);
                    if(!Live()||(op=="query"?!scope.Polling:s!=active||Environment.TickCount64>scope.Expires))throw new IOException("会话已变化");
                    await s.SendItem(packet,s.Life.Token);
                    scope.Last=Environment.TickCount64;
                }finally{scope.Sending=scope.Writing=false;}
            }else throw new IOException("未知 SDK 操作");
            Reply(true);
        }catch(Exception e){if(op=="next")scope.Approved.Clear();Reply(false,e.Message);}
    }
}
