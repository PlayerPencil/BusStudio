using System.Globalization;

/// <summary>ZLG CAN FD, handle-based Windows API (zlgcan.dll with ZCAN_SetValue).</summary>
internal sealed class ZcanPort : ICanPort
{
    private delegate nint Open(uint model,uint index,uint reserved);
    private delegate uint Operation(nint handle);
    private delegate uint Set(nint device,string key,string value);
    private delegate nint Init(nint device,uint number,byte[] config);
    private delegate uint Read(nint channel,[System.Runtime.InteropServices.Out]byte[] data,uint count,int wait);
    private delegate uint Write(nint channel,byte[] data,uint count);

    private readonly nint dll,device,channel;
    private readonly Operation close;
    private readonly Read read,readFd;
    private readonly Write write,writeFd;
    private readonly byte[] buffer=new byte[80*64];
    private readonly Queue<CanPacket> queue=new();
    private bool fdFirst;

    private static void Check(uint status,string step)
    {
        if(status!=1)throw new IOException($"ZCAN {step}失败（0x{status:X8}）");
    }

    public ZcanPort(int index,int number,int rate,int dataRate,int model)
    {
        if(model!=41 || number>1)throw new ArgumentException("ZCAN 目前支持 USBCANFD-200U（41），通道 0 或 1");
        if(dataRate<rate || dataRate>5000000)throw new ArgumentException("CAN FD 数据位率应介于仲裁位率与 5 Mbps 之间");
        dll=CanNative.Load("zlgcan.dll");
        try
        {
            close=CanNative.Function<Operation>(dll,"ZCAN_CloseDevice");
            read=CanNative.Function<Read>(dll,"ZCAN_Receive");
            readFd=CanNative.Function<Read>(dll,"ZCAN_ReceiveFD");
            write=CanNative.Function<Write>(dll,"ZCAN_Transmit");
            writeFd=CanNative.Function<Write>(dll,"ZCAN_TransmitFD");
            var set=CanNative.Function<Set>(dll,"ZCAN_SetValue");
            device=CanNative.Function<Open>(dll,"ZCAN_OpenDevice")((uint)model,(uint)index,0);
            if(device==0)throw new IOException("ZCAN 打开失败，请检查驱动、设备类型及占用");
            try
            {
                Check(set(device,$"{number}/canfd_abit_baud_rate",rate.ToString(CultureInfo.InvariantCulture)),"设置仲裁位率");
                Check(set(device,$"{number}/canfd_dbit_baud_rate",dataRate.ToString(CultureInfo.InvariantCulture)),"设置数据位率");
                // uint can_type followed by a 28-byte union; normal mode, all IDs.
                var config=new byte[32];
                config[0]=1;
                Array.Fill(config,(byte)255,8,4);
                channel=CanNative.Function<Init>(dll,"ZCAN_InitCAN")(device,(uint)number,config);
                if(channel==0)throw new IOException("ZCAN 初始化通道失败");
                Check(CanNative.Function<Operation>(dll,"ZCAN_StartCAN")(channel),"启动");
            }
            catch{close(device);throw;}
        }
        catch{System.Runtime.InteropServices.NativeLibrary.Free(dll);throw;}
    }

    public void Send(CanPacket p)
    {
        var frame=new byte[p.Fd?76:20];
        BitConverter.TryWriteBytes(frame,p.Id|(p.Extended?0x80000000u:0)|(p.Remote?0x40000000u:0));
        frame[4]=p.Dlc;
        frame[5]=(byte)(p.Brs?1:0);
        p.Data.CopyTo(frame,8);
        Check((p.Fd?writeFd:write)(channel,frame,1),"发送");
    }

    private void Fetch(bool fd)
    {
        uint n=(fd?readFd:read)(channel,buffer,64,0);
        if(n>64)throw new IOException($"ZCAN 接收异常 0x{n:X8}");
        int stride=fd?80:24;
        for(int i=0;i<n;i++)
        {
            var frame=buffer.AsSpan(i*stride,stride);
            uint id=BitConverter.ToUInt32(frame);
            bool rtr=(id&0x40000000)!=0;
            if((id&0x20000000)!=0 || (rtr&&fd) || frame[4]>(fd?64:8))continue;
            queue.Enqueue(new(id&0x1fffffff,rtr?[]:frame.Slice(8,frame[4]).ToArray(),(id&0x80000000)!=0,
                fd,fd&&(frame[5]&1)!=0,fd&&(frame[5]&2)!=0,rtr,frame[4]));
        }
    }

    public CanPacket? Receive()
    {
        if(queue.Count==0)
        {
            Fetch(fdFirst);
            if(queue.Count==0)Fetch(!fdFirst);
            fdFirst=!fdFirst;
        }
        return queue.TryDequeue(out var p)?p:null;
    }

    public void Dispose(){try{close(device);}finally{System.Runtime.InteropServices.NativeLibrary.Free(dll);}}
}
