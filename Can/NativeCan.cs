using System.Runtime.InteropServices;

internal static class CanNative
{
    public static ushort Timing(int bitrate)=>bitrate switch
    {
        1000000=>0x0014,800000=>0x0016,500000=>0x001c,250000=>0x011c,125000=>0x031c,
        100000=>0x432f,50000=>0x472f,20000=>0x532f,10000=>0x672f,
        _=>throw new ArgumentException("不支持的 CAN 位率")
    };

    public static T Function<T>(nint dll,string name) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll,name));

    // Limit native loading to our application and Windows system directory.
    public static nint Load(string name)
    {
        if(!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("CAN 厂商 SDK 需要 Windows x64");
        foreach(var directory in new[]{AppContext.BaseDirectory, Environment.SystemDirectory})
        if(NativeLibrary.TryLoad(Path.Combine(directory,name),typeof(CanNative).Assembly,
            DllImportSearchPath.System32|DllImportSearchPath.UseDllDirectoryForDependencies,
            out var handle)) return handle;
        throw new DllNotFoundException($"缺少 {name} 或依赖，请安装对应 x64 驱动及 SDK");
    }
}

internal sealed class PeakPort : ICanPort
{
    private delegate uint Init(ushort bus,ushort rate,byte type,uint address,ushort irq);
    private delegate uint Close(ushort bus);
    private delegate uint Read(ushort bus,[Out]byte[] frame,nint timestamp);
    private delegate uint Write(ushort bus,byte[] frame);
    private readonly ushort bus;
    private readonly nint dll;
    private readonly Read read;
    private readonly Write write;
    private readonly Close close;
    private readonly byte[] buffer = new byte[16];

    private static void Check(uint rc){if(rc!=0) throw new IOException($"PCAN 错误 0x{rc:X8}");}

    public PeakPort(int channel,int rate)
    {
        if(channel>=16)throw new ArgumentException("PCAN USB 通道范围为 0–15");
        bus=(ushort)(channel<8?0x51+channel:0x501+channel);
        dll=CanNative.Load("PCANBasic.dll");
        try
        {
            read=CanNative.Function<Read>(dll,"CAN_Read");
            write=CanNative.Function<Write>(dll,"CAN_Write");
            close=CanNative.Function<Close>(dll,"CAN_Uninitialize");
            Check(CanNative.Function<Init>(dll,"CAN_Initialize")(bus,CanNative.Timing(rate),0,0,0));
        }
        catch{NativeLibrary.Free(dll);throw;}
    }

    public void Send(CanPacket frame)
    {
        var b=new byte[16];
        BitConverter.TryWriteBytes(b,frame.Id);
        b[4]=(byte)((frame.Extended?2:0)|(frame.Remote?1:0));
        b[5]=frame.Dlc;
        frame.Data.CopyTo(b,6);
        Check(write(bus,b));
    }

    public CanPacket? Receive()
    {
        uint rc=read(bus,buffer,0);
        if(rc==0x20)return null;
        Check(rc);
        if((buffer[4]&0xFC)!=0||buffer[5]>8)return null;
        bool rtr=(buffer[4]&1)!=0;
        return new(BitConverter.ToUInt32(buffer),rtr?[]:buffer[6..(6+buffer[5])],(buffer[4]&2)!=0,Remote:rtr,RemoteLength:buffer[5]);
    }

    public void Dispose(){try{close(bus);}finally{NativeLibrary.Free(dll);}}
}

/// <summary>Legacy ControlCAN (ZLG) and ECanVci (GCAN), classic CAN I and II.</summary>
internal sealed class VciPort : ICanPort
{
    private delegate uint Basic(uint type,uint device,uint channel);
    private delegate uint Close(uint type,uint device);
    private delegate uint Init(uint type,uint device,uint channel,byte[] options);
    private delegate uint Read(uint type,uint device,uint channel,[Out]byte[] output,uint count,int waitMs);
    private delegate uint Write(uint type,uint device,uint channel,byte[] input,uint count);
    private readonly uint type,device,channel;
    private readonly nint dll;
    private readonly Read read;
    private readonly Write write;
    private readonly Close close;
    private readonly byte[] frames=new byte[24*128];
    private int count,position;

    private static void Check(uint rc,string op)
    {
        if(rc!=1)throw new IOException($"VCI {op}失败 0x{rc:X8}，请检查设备型号、通道及占用状态");
    }

    public VciPort(string backend,int index,int number,int rate,int model)
    {
        if(model is not (3 or 4) || number>model-3)throw new ArgumentException("仅支持 USBCAN-I(3)/II(4) 有效通道");
        type=(uint)model; device=(uint)index; channel=(uint)number;
        ushort timing=CanNative.Timing(rate);
        byte[] options=new byte[16]; // AccCode / AccMask / Reserved / Filter / Timing0 / Timing1 / Mode
        Array.Fill(options,(byte)255,4,4);
        options[12]=1; options[13]=(byte)(timing>>8); options[14]=(byte)timing;
        string prefix=backend=="zlg"?"VCI_":"";
        dll=CanNative.Load(backend=="zlg"?"ControlCAN.dll":"ECanVci.dll");
        try
        {
            read=CanNative.Function<Read>(dll,prefix+"Receive");
            write=CanNative.Function<Write>(dll,prefix+"Transmit");
            close=CanNative.Function<Close>(dll,prefix+"CloseDevice");
            Check(CanNative.Function<Basic>(dll,prefix+"OpenDevice")(type,device,0),"打开");
            try
            {
                Check(CanNative.Function<Init>(dll,prefix+"InitCAN")(type,device,channel,options),"初始化");
                Check(CanNative.Function<Basic>(dll,prefix+"StartCAN")(type,device,channel),"启动");
            }
            catch{close(type,device);throw;}
        }
        catch{NativeLibrary.Free(dll);throw;}
    }

    public void Send(CanPacket packet)
    {
        byte[] frame=new byte[24];
        BitConverter.TryWriteBytes(frame,packet.Id);
        frame[10]=(byte)(packet.Remote?1:0);
        frame[11]=(byte)(packet.Extended?1:0);
        frame[12]=packet.Dlc;
        packet.Data.CopyTo(frame,13);
        Check(write(type,device,channel,frame,1),"发送");
    }

    public CanPacket? Receive()
    {
        if(position>=count)
        {
            uint received=read(type,device,channel,frames,128,0);
            if(received>128)throw new IOException($"VCI 接收异常 0x{received:X8}");
            count=(int)received;
            position=0;
        }
        while(position<count)
        {
            int offset=position++*24;
            var frame=frames.AsSpan(offset,24);
            if(frame[12]>8)continue;
            return new(BitConverter.ToUInt32(frame),frame[10]!=0?[]:frame.Slice(13,frame[12]).ToArray(),frame[11]!=0,Remote:frame[10]!=0,RemoteLength:frame[12]);
        }
        return null;
    }

    public void Dispose(){try{close(type,device);}finally{NativeLibrary.Free(dll);}}
}
