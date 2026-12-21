using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>CANopen predefined connection set and expedited SDO (1 .. 4 bytes).</summary>
public static class CanOpen
{
    private static void Validate(byte node)
    {
        if(node is 0 or >127)throw new ArgumentException("节点号须在 1–127 范围内");
    }
    public static (uint id,byte[] data) Nmt(byte command,byte node)
    {
        if(node>127||command is not(1 or 2 or 128 or 129 or 130))
            throw new ArgumentException("NMT 命令或节点错误，节点 0 表示广播");
        return (0,[command,node]);
    }
    public static (uint id,byte[] data) Read(byte node,ushort index,byte sub)
    {
        Validate(node);
        return (0x600u+node,[0x40,(byte)index,(byte)(index>>8),sub,0,0,0,0]);
    }
    public static (uint id,byte[] data) Write(byte node,ushort index,byte sub,uint value,int size)
    {
        if(size is <1 or >4 || (size<4 && value>=(1u<<(size*8))))
            throw new ArgumentException("SDO 数据长度或数值超出范围");
        var request=Read(node,index,sub);
        request.data[0]=(byte)(0x23+4*(4-size));
        BitConverter.TryWriteBytes(request.data.AsSpan(4),value);
        return request;
    }
    public static string Describe(uint id,byte[] data)
    {
        if(id==0 && data.Length==2)return $"NMT 命令 0x{data[0]:X2} 节点 {data[1]}";
        if(id==0x80)return "SYNC";
        if(id>0x77f || (id&127)==0)return "";
        string prefix=$"节点 {id&127} ";
        if(id>=0x701 && data.Length==1)
            return prefix+"心跳 "+(data[0] switch{0=>"启动",4=>"停止",5=>"运行",127=>"预运行",_=>"未知"});
        if(id<0x100 && id>0x80 && data.Length==8)
            return prefix+$"EMCY 0x{BitConverter.ToUInt16(data):X4} 错误寄存器 0x{data[2]:X2}";
        if(id is >=0x181 and <0x580)
            return prefix+((id&128)!=0?"TPDO":"RPDO")+((id-0x180)/256+1);
        if(id is >=0x581 and <=0x67f && data.Length==8)
        {
            string key=prefix+$"SDO {BitConverter.ToUInt16(data,1):X4}:{data[3]:X2} ";
            if(data[0]==0x80)return key+$"中止 0x{BitConverter.ToUInt32(data,4):X8}";
            if(id<0x600 && data[0]==0x60)return key+"写入确认";
            if(id>=0x600 && data[0]==0x40)return key+"读取";
            if((data[0]&0xf3)==(id<0x600?0x43:0x23))
            {
                int n=4-(data[0]>>2&3);
                return key+(id<0x600?"返回 ":"写入 ")+Convert.ToHexString(data,4,n);
            }
            return key+"其他传输";
        }
        return "";
    }
}

/// <summary>Integer DBC signals, including simple multiplexing; EDS object names.</summary>
public sealed class CanDatabase
{
    private record Signal(string Name,int Start,int Length,bool Intel,bool Signed,
        double Factor,double Offset,string Mux)
    {
        public ulong? Extract(byte[] bytes)
        {
            ulong raw=0;
            int bit=Start;
            for(int i=0;i<Length;i++)
            {
                if(bit<0 || bit>=bytes.Length*8)return null;
                var b=(ulong)((bytes[bit/8]>>(bit%8))&1);
                raw|=b<<(Intel?i:Length-1-i);
                bit=Intel ? bit+1 : (bit%8==0 ? bit+15 : bit-1);
            }
            return raw;
        }
        public double Physical(ulong raw)
        {
            double value=Signed?((long)(raw<<(64-Length))>>(64-Length)):(double)raw;
            return value*Factor+Offset;
        }
    }
    private readonly Dictionary<uint,List<Signal>> messages=[];
    private static readonly Regex Header=new(@"^\s*BO_\s+(\d+)\s+",RegexOptions.NonBacktracking);
    private static readonly Regex Field=new(@"^\s*SG_\s+(\w+)\s*(M|m\d+)?\s*:\s*(\d+)\|(\d+)@([01])([+-])\s*\(\s*([^,]+),([^)]+)\)",RegexOptions.NonBacktracking);
    public static CanDatabase ParseDbc(string text)
    {
        if(text.Length>8_388_608)throw new InvalidDataException("DBC 文件过大");
        var result=new CanDatabase();
        List<Signal>? signals=null;
        using var reader=new StringReader(text);
        while(reader.ReadLine() is { } line)
        {
            var m=Header.Match(line);
            if(m.Success)
            {
                uint id=uint.Parse(m.Groups[1].Value)&0x7fffffffu;
                if(id>0x1fffffff || !result.messages.TryAdd(id,signals=[]))
                    throw new InvalidDataException("DBC 消息 ID 越界或存在冲突");
                continue;
            }
            if(line.TrimStart().StartsWith("SIG_VALTYPE_ ",StringComparison.Ordinal)||
                line.TrimStart().StartsWith("SG_MUL_VAL_ ",StringComparison.Ordinal))
                throw new NotSupportedException("暂不支持浮点 DBC 或扩展多路复用");
            if(signals==null || !line.TrimStart().StartsWith("SG_ ",StringComparison.Ordinal) &&
                !line.TrimStart().StartsWith("SG_\t",StringComparison.Ordinal))continue;
            m=Field.Match(line);
            if(!m.Success)throw new InvalidDataException("无法识别 DBC 信号行");
            string G(int i)=>m.Groups[i].Value;
            var signal=new Signal(G(1),int.Parse(G(3)),int.Parse(G(4)),G(5)=="1",G(6)=="-",
                double.Parse(G(7),CultureInfo.InvariantCulture),double.Parse(G(8),CultureInfo.InvariantCulture),G(2));
            if(signal.Length is <1 or >64 || signal.Start>=512 ||
                !double.IsFinite(signal.Factor)|| !double.IsFinite(signal.Offset) || signals.Count>=1024)
                throw new InvalidDataException("DBC 信号范围错误");
            signals.Add(signal);
        }
        if(!result.messages.Values.Any(v=>v.Count>0))throw new InvalidDataException("未找到 DBC 信号");
        return result;
    }

    public Dictionary<string,double> Decode(uint id,byte[] data)
    {
        Dictionary<string,double> values=[];
        if(!messages.TryGetValue(id,out var signals))return values;
        var selector=signals.Find(s=>s.Mux=="M")?.Extract(data);
        foreach(var signal in signals)
        {
            if(signal.Mux.StartsWith('m')&&signal.Mux!="m"+selector)continue;
            if(signal.Extract(data) is { } raw && signal.Physical(raw) is var value && double.IsFinite(value))
                values[signal.Name]=value;
        }
        return values;
    }

    public static Dictionary<string,string> ParseEds(string text)
    {
        if(text.Length>8_388_608)throw new InvalidDataException("EDS 文件过大");
        var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string? key=null;
        using var reader=new StringReader(text);
        while(reader.ReadLine() is { } raw)
        {
            var line=raw.Trim();
            if(line.StartsWith('['))
            {
                var match=Regex.Match(line,@"^\[([0-9a-fA-F]{4})(?:sub([0-9a-fA-F]{1,2}))?\]",RegexOptions.IgnoreCase);
                key=match.Success ? $"{match.Groups[1].Value.ToUpperInvariant()}:{match.Groups[2].Value.PadLeft(2,'0').ToUpperInvariant()}":null;
                continue;
            }
            if(key==null)continue;
            int eq=line.IndexOf('=');
            if(eq>0&&line[..eq].Trim().Equals("ParameterName",StringComparison.OrdinalIgnoreCase))
                names[key]=line[(eq+1)..].Trim();
        }
        if(names.Count==0)throw new InvalidDataException("EDS 缺少对象名称");
        return names;
    }
}
