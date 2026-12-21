using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public sealed record CanAdapter(string Backend,string Name,int Channel=0,int DeviceIndex=0,
    int DeviceType=0,string SerialPort="",bool Available=true,string Note="");

/// <summary>Enumerate active PnP devices without opening a transport, probing COM ports or transmitting.</summary>
public static class CanDiscovery
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public int Size; public Guid Class; public uint Node; public nuint Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Key { public Guid Id; public uint Pid; }

    [DllImport("setupapi.dll",SetLastError=true)]
    private static extern nint SetupDiGetClassDevsW(nint guid,nint enumerator,nint hwnd,uint flags);
    [DllImport("setupapi.dll",SetLastError=true)]
    private static extern bool SetupDiEnumDeviceInfo(nint devices,uint index,ref Info info);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(nint devices);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(nint devices,ref Info info,int key,out int type,[Out]byte[] data,int size,out int used);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiGetDevicePropertyW(nint devices,ref Info info,ref Key key,out int type,[Out]byte[] data,int size,out int used,uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_Status(out uint status,out uint problem,uint node,int flags);

    private delegate uint GetValue(ushort bus,byte parameter,out uint value,uint size);

    public sealed record SerialChoice(string Port,string Name);
    public static SerialChoice[] SerialChoices()
    {
        var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var list=SetupDiGetClassDevsW(0,0,0,6);
        if(list!=-1){
            try{
                var data=new byte[4096];
                Info di=new(){Size=Marshal.SizeOf<Info>()};
                for(uint i=0;SetupDiEnumDeviceInfo(list,i,ref di);i++){
                    if(!SetupDiGetDeviceRegistryPropertyW(list,ref di,12,out _,data,data.Length,out int used))continue;
                    string title=Encoding.Unicode.GetString(data,0,used).TrimEnd('\0');
                    var match=Regex.Match(title,@"(?i)[(（]?\b(COM\d+)\b[)）]?");
                    if(!match.Success)continue;
                    string label=title.Remove(match.Index,match.Length).Trim(' ','-','–');
                    if(label.Length>0)names[match.Groups[1].Value]=label;
                }
            }finally{SetupDiDestroyDeviceInfoList(list);}
        }
        return System.IO.Ports.SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(port=>port.Length).ThenBy(port=>port)
            .Select(port=>new SerialChoice(port,names.GetValueOrDefault(port,"设备名称未知"))).ToArray();
    }

    static IEnumerable<CanAdapter> Peak()
    {
        nint dll;
        try{dll=CanNative.Load("PCANBasic.dll");}
        catch(DllNotFoundException){yield break;}
        try
        {
            if(!NativeLibrary.TryGetExport(dll,"CAN_GetValue",out var ptr))yield break;
            var get=Marshal.GetDelegateForFunctionPointer<GetValue>(ptr);
            for(int i=0;i<16;i++)
            {
                // PCAN_CHANNEL_CONDITION works before CAN_Initialize.
                ushort handle=(ushort)(i<8?0x51+i:0x501+i);
                if(get(handle,0x0D,out uint condition,4)==0 && condition!=0)
                    yield return new("pcan",$"PEAK PCAN-USB · 通道 {i}",Channel:i,Available:condition==1,
                        Note:condition==1?"PCAN-Basic":"通道已占用或不可用");
            }
        }
        finally{NativeLibrary.Free(dll);}
    }

    internal static CanAdapter? Identify(string hardware,string title,string vendor,bool ready,Func<string,bool> installed)
    {
        var text=(vendor+" "+title).ToUpperInvariant();
        var port=Regex.Match(text,@"\bCOM\d+\b").Value;
        CanAdapter Match(string key,string label,string dll,int model=0)
        {
            string msg=!ready?"设备未就绪，请检查系统驱动":!installed(dll)?"缺少 "+dll:"已识别，连接时校验 SDK";
            return new(key,label,DeviceType:model,Available:ready&&installed(dll),Note:msg);
        }
        if(hardware.Contains("VID_1D50&PID_606F",StringComparison.OrdinalIgnoreCase))
            return Match("gs_usb","candleLight / gs_usb","libusb-1.0.dll");
        if(text.Contains("PCAN-USB")||text.Contains("PCAN USB"))
            return new("pcan","PEAK PCAN-USB",Available:false,Note:"未取得 PCAN 通道，请检查 PCANBasic.dll 和驱动");
        if(port.Length>0 && (text.Contains("SLCAN")||text.Contains("LAWICEL")&&text.Contains("CANUSB")))
            return new("slcan","SLCAN · "+port,SerialPort:port,Available:ready,Note:ready?"串口未探测，请核对波特率":"端口未就绪");
        bool zlg=text.Contains("ZLG")||text.Contains("周立功")||text.Contains("致远电子")||text.Contains("ZHOU LIGONG");
        bool gcan=text.Contains("GCAN")||text.Contains("广成")||text.Contains("GUANGCHENG");
        if(Regex.IsMatch(text,@"USB[\s-]*CANFD[\s-]*200U\b"))
            return Match("zcan","周立功 USBCANFD-200U","zlgcan.dll",41);
        if(zlg==gcan||!text.Contains("CAN")||text.Contains("CANFD")||text.Contains("CAN FD"))return null;
        var model=Regex.Match(text,@"USB[\s-]*CAN[\s-]*(II|I|1|2)(?![A-Z0-9])");
        if(!model.Success||Regex.IsMatch(text,@"(?:II?|[12])[\s-]*(?:PRO|FD|E|C)\b"))
            return new(zlg?"zlg":"gcan",title,Available:false,Note:"型号不明确，请手动核对 SDK 和设备类型");
        int type=model.Groups[1].Value is "II" or "2"?4:3;
        return Match(zlg?"zlg":"gcan",(zlg?"周立功 ":"广成 ")+(type==4?"USBCAN-II":"USBCAN-I"),
            zlg?"ControlCAN.dll":"ECanVci.dll",type);
    }

    public static CanAdapter[] Scan()
    {
        if(!OperatingSystem.IsWindows())return [];
        var found=Peak().ToList();
        bool peakSeen=found.Count>0;
        var list=SetupDiGetClassDevsW(0,0,0,6); // PRESENT | ALLCLASSES
        if(list==-1)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var buf=new byte[8192];
            Info di=new(){Size=Marshal.SizeOf<Info>()};
            string Read(int key)=>SetupDiGetDeviceRegistryPropertyW(list,ref di,key,out _,buf,buf.Length,out int used)?
                Encoding.Unicode.GetString(buf,0,used).Replace('\0',' ').Trim():"";
            for(uint i=0;SetupDiEnumDeviceInfo(list,i,ref di);i++)
            {
                string hardware=Read(1);
                if(!hardware.StartsWith(@"USB\",StringComparison.OrdinalIgnoreCase)
                   &&!hardware.StartsWith(@"FTDIBUS\",StringComparison.OrdinalIgnoreCase))continue;
                var prop=new Key{Id=new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),Pid=4};
                string bus=SetupDiGetDevicePropertyW(list,ref di,ref prop,out _,buf,buf.Length,out int n,0)?
                    Encoding.Unicode.GetString(buf,0,n).TrimEnd('\0'):"";
                bool ready=CM_Get_DevNode_Status(out var flags,out _,di.Node,0)==0 && (flags&8)!=0;
                var item=Identify(hardware,(Read(12)+" "+Read(0)+" "+bus).Trim(),Read(11),ready,
                    dll=>File.Exists(Path.Combine(AppContext.BaseDirectory,dll))||File.Exists(Path.Combine(Environment.SystemDirectory,dll)));
                if(item==null || (peakSeen&&item.Backend=="pcan"))continue;
                found.Add(item);
            }
        }
        finally{SetupDiDestroyDeviceInfoList(list);}
        // Windows PnP order must not be used to guess a vendor SDK index.
        return found.Select(x=>x.Backend is "gcan" or "zlg" or "zcan" or "gs_usb" &&
            found.Count(y=>x.Backend==y.Backend)>1?
            x with {Available=false,Note="多个同类设备，请按厂商 SDK 手选设备索引"}:x).ToArray();
    }

    internal static CanAdapter Select(CanAdapter[] list)
    {
        var ready=list.Where(x=>x.Available).ToArray();
        if(ready.Length==1)return ready[0];
        if(ready.Length>1)throw new IOException("检测到多个 CAN 通道，请手动选择");
        throw new IOException(list.Length==0?"未检测到可识别的 CAN 设备，请连接适配器或手动选择":
            "CAN 不可用："+string.Join("，",list.Select(x=>x.Note).Distinct()));
    }
}
