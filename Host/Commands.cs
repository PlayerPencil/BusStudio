using System.Text.Json;
using System.Diagnostics;
using System.Text;

sealed partial class Studio
{
    string Logs=>Directory.CreateDirectory(Path.Combine(folder,"Logs")).FullName;
    string? Pick(string filter,string? dir=null)
    {
        using var file=new OpenFileDialog{Filter=filter,InitialDirectory=dir??Root};
        return file.ShowDialog(this)==DialogResult.OK?file.FileName:null;
    }
    async Task Dispatch(JsonElement m)
    {
        var selectedSession=active;
        string type=m.Str("type");
        if(type=="sdk"){await SdkCommand(m);return;}
        if(runtime&&type is not ("scan" or "ready" or "window" or "connect" or "disconnect" or "update" or "modbus" or "canopen"))
            throw new UnauthorizedAccessException("专版未授权此操作");
        if(selectedSession==null&&type is not ("window" or "ready" or "restore" or "import" or "update"))return;
        var s=selectedSession!;
        if(selectedSession?.Opening==true&&type is not ("window" or "ready" or "disconnect"))throw new IOException("通道正在连接");
        if(selectedSession?.Profile.Sdk!=null&&type is "send" or "canopen" or "replay")throw new IOException("请使用模块页面中的受限操作");
        switch(type){

            case "scan":case "schedule":case "stopSchedule":case "slave":case "lines":
                await InstrumentCommand(s,type,m);break;
            case "window":Window(m.Str("action"));break;
            case "ready":Init(true);break;
            case "restore":LoadBuiltins(true);active??=devices.Values.FirstOrDefault()!;Init(true);break;
            case "remove":await Remove(m.Str("id"));break;
            case "select":s.CancelSequence();active=devices[m.Str("id")];Init();break;
            case "connect":{
                if(s.Replaying)throw new IOException("请先断开回放");
                var cfg=m.GetProperty("config");
                if(!Allowed(s.Profile,cfg.Str("kind")))throw new IOException("该设备不支持所选接口");
                cfg=Expand(s.Profile,cfg);
                if(s.Profile.Sdk is {} sdk&&(s.Page?.Protocol==null||cfg.Str("protocol")!="raw"||sdk.ClassicOnly&&cfg.Str("fd")=="True"))
                    throw new IOException("请核对 SDK 设备包和原始通信接口配置");
                var previousToken=s.Scope?.Token;
                try{await s.Open(cfg);}
                finally{
                    if(previousToken!=null&&previousToken!=s.Scope?.Token)
                        Post(new{type="sdkEnd",id=s.Profile.Id,token=previousToken});
                }
                if(!smoke)Wire.Save(Path.Combine(folder,s.Profile.Id+".local.json"),s.Config);
                if(active==s){Init();Status("已连接");}
                break;
            }
            case "disconnect":
                if(s.Opening){s.Life.Cancel();break;}
                var prior=s.Scope?.Token;
                await s.Stop();
                if(prior!=null)Post(new{type="sdkEnd",id=s.Profile.Id,token=prior});
                if(active==s)Status("已断开");break;
            case "send":
                if(s.Replaying)throw new IOException("回放期间不能发送");
                await s.SendItem(Session.Outgoing.Parse(m),s.Life.Token);break;
            case "canopen":{
                if(s.Can==null||!s.Connected)throw new IOException("请先连接 CAN 通道");
                var action=m.Str("action");
                if(runtime&&action!="read")throw new UnauthorizedAccessException("专版只读");
                byte node=checked((byte)m.Num("node")),sub=checked((byte)m.Num("sub"));
                ushort index=checked((ushort)m.Num("index"));
                var (id,data)=action switch{
                    "nmt"=>CanOpen.Nmt(checked((byte)m.Num("command")),node),
                    "read"=>CanOpen.Read(node,index,sub),
                    "write"=>CanOpen.Write(node,index,sub,m.GetProperty("value").GetUInt32(),m.Num("size")),
                    _=>throw new ArgumentException("未知操作")};
                await s.Send(id,data);Notice($"已发送 0x{id:X}，请核对节点应答");break;
            }
            case "modbus":{
                var func=m.GetProperty("function").GetByte();
                if(runtime&&func is not (1 or 2 or 3 or 4))throw new UnauthorizedAccessException("专版只读");
                try{
                var bytes=await s.Query(m.GetProperty("unit").GetByte(),func,m.GetProperty("address").GetUInt16(),m.GetProperty("count").GetUInt16(),m.GetProperty("values").Deserialize<ushort[]>()??[]);
                if(active==s)Post(new{type="modbus",request=m.Str("request"),hex=Convert.ToHexString(bytes)});
                }catch(Exception ex) when(m.Str("request")!=""){if(active==s)Post(new{type="modbus",request=m.Str("request"),error=ex.Message});}
                break;
            }
            case "import":
                if(Pick("设备页面或映射|index.html;*.json",Path.Combine(Root,"examples")) is {} path)ImportPage(path);
                break;
            case "reload":await Reload(s);break;
            case "importMap":
                if(Pick("CAN 数据库|*.dbc;*.eds") is {} map){
                    if(new FileInfo(map).Length>8388608)throw new IOException("文件超过 8 MB");
                    string text=await File.ReadAllTextAsync(map);
                    if(Path.GetExtension(map).Equals(".dbc",StringComparison.OrdinalIgnoreCase)){
                        s.Database=await Task.Run(()=>CanDatabase.ParseDbc(text));Notice("DBC 已载入");
                    }else{
                        var entries=await Task.Run(()=>CanDatabase.ParseEds(text));
                        if(active==s)Post(new{type="map",entries});
                    }
                }
                break;
            case "record":
                if(s.Recording!=null){await s.FinishRecord();Status("已保存记录");}
                else if(s.Connected&&!s.Replaying){
                    var file=Path.Combine(Logs,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".csv");
                    s.Recording=new(file);
                    Post(new{type="log",path=file});Status("正在记录");
                }
                break;
            case "openLog":Process.Start(new ProcessStartInfo(Logs){UseShellExecute=true});break;
            case "saveLog":{
                using var save=new SaveFileDialog{Filter="报文记录|*.csv",FileName="frames.csv"};
                if(save.ShowDialog(this)!=DialogResult.OK)break;
                var rows=s.Recent();
                await File.WriteAllLinesAsync(save.FileName,rows.Select(f=>$"{f.Time},{f.Dir},{f.Id},{f.Hex}").Prepend("time,dir,id,hex"),Encoding.UTF8);
                Notice($"已保存最近 {rows.Length} 帧");break;
            }
            case "replay":
                if(s.Replaying||s.Recording!=null||s.Connected&&s.Kind!="demo")throw new IOException("请先停止记录并断开当前通道");
                if(Pick("报文记录|*.csv",Logs) is {} input){
                    s.Replaying=true;
                    try{
                        var task=s.Replay(input);
                        Post(new{type="status",connected=true,message="正在回放 CSV",recording=false});
                        await task;
                        if(active==s)Status("回放完成");
                    }finally{s.Replaying=false;}
                }
                break;
            case "export":{
                using var dest=new FolderBrowserDialog{Description="选择专版输出的父目录",UseDescriptionForTitle=true};
                if(dest.ShowDialog(this)!=DialogResult.OK)break;
                var name=m.Str("name");
                var selected=devices[m.Str("id",s.Profile.Id)];
                if(selected.Profile.Id.StartsWith("tool-"))throw new IOException("调试工具不属于设备专版");
                var executable=await Task.Run(()=>Product.Export(Root,dest.SelectedPath,name,selected.Profile,selected.Config,selected.Page));
                MessageBox.Show(this,executable,"导出成功");break;
            }
            case "update":
                if(devices.Values.Any(x=>x.Recording!=null||x.Opening||x.Replaying||x.Connected&&x.Kind!="demo"))
                    throw new IOException("请先停止记录并断开实际通道");
                await StudioUpdates.ShowAsync(this,product?.ProductId??"BusStudio",VersionText,runtime,folder);break;
        }
    }
}
