using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

static class Wire
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web){
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling=JsonNumberHandling.Strict,RespectNullableAnnotations=true,
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull
    };
    public static string Str(this JsonElement e,string key,string fallback="") =>
        e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var x)?x.ToString():fallback;
    public static int Num(this JsonElement e,string key,int fallback=0) =>
        int.Parse(e.Str(key,fallback.ToString()));
    public static JsonElement Element(object value)=>JsonSerializer.SerializeToElement(value,Json);
    public static void Save(string path,object value)
    {
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,JsonSerializer.Serialize(value,new JsonSerializerOptions(Json){WriteIndented=true}));
        File.Move(tmp,path,true);
    }
}

record Signal(string Name,int Offset,string Type,double Scale,string Unit,string Id="",double Bias=0)
{
    [JsonIgnore] public int Size=>Type switch{
        "u8" or "i8"=>1, "u16le" or "u16be" or "i16le" or "i16be"=>2,
        "u32le" or "u32be" or "i32le" or "i32be" or "f32le" or "f32be"=>4,
        _=> throw new InvalidDataException("不支持的信号格式 "+Type)
    };
    public double? Decode(byte[] b)
    {
        if(Offset+Size>b.Length)return null;
        var s=b.AsSpan(Offset);
        double raw=Type switch{
            "u8"=>s[0],"i8"=>(sbyte)s[0],
            "u16le"=>BinaryPrimitives.ReadUInt16LittleEndian(s),"u16be"=>BinaryPrimitives.ReadUInt16BigEndian(s),
            "i16le"=>BinaryPrimitives.ReadInt16LittleEndian(s),"i16be"=>BinaryPrimitives.ReadInt16BigEndian(s),
            "u32le"=>BinaryPrimitives.ReadUInt32LittleEndian(s),"u32be"=>BinaryPrimitives.ReadUInt32BigEndian(s),
            "i32le"=>BinaryPrimitives.ReadInt32LittleEndian(s),"i32be"=>BinaryPrimitives.ReadInt32BigEndian(s),
            "f32le"=>BinaryPrimitives.ReadSingleLittleEndian(s),"f32be"=>BinaryPrimitives.ReadSingleBigEndian(s),
            _=>throw new InvalidDataException()
        };
        var value=raw*Scale+Bias;
        return double.IsFinite(value)?value:null;
    }
}
record Poll(byte Unit,byte Function,ushort Address,ushort Count,int IntervalMs=500);
record Profile(int Version,string Title,Signal[] Signals,string Id="",int FrameLength=0,uint? CanId=null,Poll? Poll=null,string? DemoHex=null,string[]? DemoFrames=null,JsonElement[]? Connections=null,string? Icon=null,string? Driver=null,SdkSpec? Sdk=null)
{
    public static Profile Load(string file)
    {
        if(new FileInfo(file).Length>524288)throw new InvalidDataException("模板超过 512 KB");
        return Parse(File.ReadAllText(file),Path.GetFileNameWithoutExtension(file));
    }
    public static Profile Parse(string json,string fallback)
    {
        var p=JsonSerializer.Deserialize<Profile>(json,Wire.Json);
        if(p is not {Version:1 or 2,Signals.Length:<=256,FrameLength:>=0 and <=65535,Title.Length:>0 and <=80}
            ||p.CanId>0x1fffffff)throw new InvalidDataException("请检查模板的版本、标题、帧长及信号数量");
        if(p.Driver!=null)throw new InvalidDataException("旧驱动已移出框架，请导入配套的 SDK 设备包 index.html");
        if(p.Sdk==null&&p.Signals.Length==0)throw new InvalidDataException("缺少信号映射");
        p.Sdk?.Validate(p);
        var ids=new HashSet<string>();
        for(int i=0;i<p.Signals.Length;i++){
            var s=p.Signals[i]??throw new InvalidDataException("空信号");
            if(s.Id=="")s=p.Signals[i]=s with {Id="s"+i};
            if(!ids.Add(s.Id)||s.Id is "__proto__" or "prototype" or "constructor"||string.IsNullOrWhiteSpace(s.Name)||s.Unit==null||
               s.Offset<0||s.Offset>(p.FrameLength==0?65535:p.FrameLength)-s.Size||!double.IsFinite(s.Scale)||!double.IsFinite(s.Bias))
                throw new InvalidDataException($"第 {i+1} 个信号无效，请检查名称、偏移、格式或重复 ID");
        }
        if(p.DemoFrames!=null&&(p.DemoFrames.Length is <1 or >2048||p.DemoFrames.Any(hex=>hex==null||hex.Length>131070||Convert.FromHexString(hex).Length==0)))throw new InvalidDataException("无效的模拟帧列表");
        if(p.DemoHex!=null&&(p.DemoHex.Length>131070||Convert.FromHexString(p.DemoHex).Length==0))throw new InvalidDataException("示例帧不正确");
        if(p.Poll is {} q&&(q.Function is not (3 or 4)||q.Count is <1 or >125||q.IntervalMs is <100 or >60000||q.Address+q.Count>65536))
            throw new InvalidDataException("轮询仅支持 03/04，间隔 100–60000 ms");
        if(p.Connections is {} presets){
            if(presets.Length==0||presets.Select(c=>c.Str("kind")).Distinct().Count()!=presets.Length)
                throw new InvalidDataException("连接列表不能为空，每种接口只能配置一次");
            foreach(var c in presets)ValidateConnection(c);
        }
        var id=p.Id==""?fallback:p.Id;
        if(!Regex.IsMatch(id,@"^[\w-]{1,80}$"))id=Guid.NewGuid().ToString("N");
        return p with {Id=id};
    }
    public static void ValidateConnection(JsonElement c)
    {
        var kind=c.Str("kind");
        var protocol=c.Str("protocol","raw");
        if(kind is not ("demo" or "serial" or "tcp" or "server" or "udp" or "multicast" or "can")||
            protocol!="raw"&&(kind,protocol) is not (("serial","rtu") or ("tcp","tcp") or ("can","canopen")))
            throw new InvalidDataException("不支持的接口或协议组合");
        if(c.Num("port",502) is <1 or >65535||c.Num("localPort",0) is <0 or >65535||c.Num("baud",115200)<1||
           c.Num("bitrate",500000)<1||c.Num("channel",0)<0||c.Num("ttl",1) is <0 or >255)
            throw new InvalidDataException("连接参数超出范围");
    }
    public bool Allows(string kind)=>Connections==null||Connections.Any(c=>c.Str("kind")==kind);
    public double?[] Decode(byte[] frame)=>Signals.Select(s=>s.Decode(frame)).ToArray();
}
record Frame(string Time,string Dir,string Id,string Hex,uint? CanId=null,bool? Extended=null,bool? Remote=null,int? Dlc=null);
record Sample(double?[] Values,double[] Cells,string Hex,string Time)
{
    public string Type=>"data";
}
