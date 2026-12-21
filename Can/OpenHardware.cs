using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class SlcanPort : ICanPort
{
    private readonly SerialPort port;
    private readonly StringBuilder line=new();
    private readonly Queue<CanPacket> packets = new();

    public SlcanPort(string name,int baud,int bitrate)
    {
        int code=Array.IndexOf(new[]{10000,20000,50000,100000,125000,250000,500000,800000,1000000},bitrate);
        if(code<0)throw new ArgumentException("SLCAN 不支持此位率");
        port=new(name,baud){ReadTimeout=600,WriteTimeout=600};
        try
        {
            port.Open();
            port.Write("C\r");
            try{ReadAck(false);}catch(TimeoutException){}
            port.Write($"S{code}\r");ReadAck(true);
            port.Write("O\r");ReadAck(true);
        }
        catch{port.Dispose();throw;}
    }

    private void ReadAck(bool required)
    {
        for(int i=0;i<128;i++)
        {
            int c=port.ReadByte();
            if(c==13)return;
            if(c==7&&!required)return;
            if(c==7)break;
        }
        throw new IOException("SLCAN 设备拒绝命令");
    }

    public void Send(CanPacket p)=>port.Write((p.Extended?(p.Remote?"R":"T"):(p.Remote?"r":"t"))+(p.Extended?$"{p.Id:X8}":$"{p.Id:X3}")+
        p.Dlc+Convert.ToHexString(p.Data)+"\r");

    internal static CanPacket? Parse(string s)
    {
        if(s.Length<5 || s[0] is not ('t' or 'T' or 'r' or 'R'))return null;
        int digits=char.IsUpper(s[0])?8:3;
        if(s.Length<2+digits || !uint.TryParse(s.AsSpan(1,digits),System.Globalization.NumberStyles.HexNumber,null,out uint id)
            || id>(digits==3?0x7ff:0x1fffffff))return null;
        int n=s[digits+1]-'0';
        if(n is >=0 and <=8 && s[0] is 'r' or 'R')return new(id,[],digits==8,Remote:true,RemoteLength:(byte)n);
        if(n is <0 or >8 || s.Length<2+digits+2*n)return null;
        try{return new(id,Convert.FromHexString(s.AsSpan(2+digits,n*2)),digits==8);}
        catch(FormatException){return null;}
    }

    public CanPacket? Receive()
    {
        if(packets.TryDequeue(out var p))return p;
        if(port.BytesToRead==0)return null;
        foreach(char c in port.ReadExisting())
        {
            if(c=='\a')throw new IOException("SLCAN 错误响应");
            if(c=='\r')
            {
                if(Parse(line.ToString()) is { } packet)packets.Enqueue(packet);
                line.Clear();
            }
            else if(c!='\n' && line.Length<64)line.Append(c);
        }
        return packets.TryDequeue(out p)?p:null;
    }

    public void Dispose(){try{port.Write("C\r");}catch(IOException){}finally{port.Dispose();}}
}

/// <summary>candleLight 1d50:606f, interface 0, bulk 0x81 / 0x02. No FD or timestamp flag.</summary>
internal sealed class GsPort : ICanPort
{
    private delegate int Init(out nint ctx);
    private delegate void Close(nint handle);
    private delegate nint Open(nint ctx,ushort vendor,ushort product);
    private delegate int Claim(nint dev,int index);
    private delegate int Control(nint dev,byte type,byte request,ushort value,ushort index,[In,Out] byte[] data,ushort length,uint ms);
    private delegate int Bulk(nint dev,byte ep,[In,Out]byte[] data,int len,out int actual,uint ms);
    private readonly nint dll,ctx,dev;
    private readonly Close exit,close;
    private readonly Claim release;
    private readonly Control ctrl;
    private readonly Bulk bulk;
    private readonly ushort channel;
    private readonly byte[] input=new byte[64];
    private uint seq;

    private static void Check(int rc){if(rc<0)throw new IOException($"libusb 错误 {rc}");}
    private void Transfer(byte request,ushort value,byte[] bytes,bool read=false)
    {
        int rc=ctrl(dev,(byte)(read?0xc1:0x41),request,value,0,bytes,(ushort)bytes.Length,500);
        Check(rc);
        if(rc!=bytes.Length)throw new IOException("gs_usb 控制报文长度错误");
    }

    public GsPort(int number,int rate)
    {
        channel=(ushort)number;
        dll=CanNative.Load("libusb-1.0.dll");
        try
        {
            exit=CanNative.Function<Close>(dll,"libusb_exit");
            close=CanNative.Function<Close>(dll,"libusb_close");
            release=CanNative.Function<Claim>(dll,"libusb_release_interface");
            ctrl=CanNative.Function<Control>(dll,"libusb_control_transfer");
            bulk=CanNative.Function<Bulk>(dll,"libusb_bulk_transfer");
            Check(CanNative.Function<Init>(dll,"libusb_init")(out ctx));
            try
            {
                dev=CanNative.Function<Open>(dll,"libusb_open_device_with_vid_pid")(ctx,0x1d50,0x606f);
                if(dev==0)throw new IOException("未找到 1D50:606F 设备，请检查 WinUSB 驱动");
                try
                {
                    Check(CanNative.Function<Claim>(dll,"libusb_claim_interface")(dev,0));
                    try
                    {
                        Transfer(0,1,[0xef,0xbe,0,0]);
                        var deviceInfo=new byte[12];
                        Transfer(5,1,deviceInfo,true);
                        if(number>deviceInfo[3])throw new ArgumentException("gs_usb 通道不存在");
                        var constants=new byte[40];
                        Transfer(4,channel,constants,true);
                        var timing=Timing(constants,rate);
                        Transfer(2,channel,new byte[8]);
                        Transfer(1,channel,timing);
                        Transfer(2,channel,[1,0,0,0,0,0,0,0]);
                    }
                    catch{release(dev,0);throw;}
                }
                catch{close(dev);throw;}
            }
            catch{exit(ctx);throw;}
        }
        catch{NativeLibrary.Free(dll);throw;}
    }

    internal static byte[] Timing(byte[] buf,int bitrate)
    {
        int Get(int i)=>BitConverter.ToInt32(buf,i*4);
        int hz=Get(1), step=Get(9);
        double error=2;
        byte[]? best=null;
        if(step<1 || step>65536 || Get(7)<1 || Get(5)>128 || Get(4)<1 || Get(2)<1 || hz<=0)
            throw new IOException("gs_usb 位时序参数异常");
        for(int brp=Get(7);brp<=Math.Min(65536,Get(8));brp+=step)
        {
            long clock=(long)brp*bitrate;
            if(hz%clock!=0)continue;
            int total=(int)(hz/clock);
            for(int t2=Get(4);t2<=Get(5);t2++)
            {
                int t1=total-t2-1;
                if(t1<Math.Max(2,Get(2))||t1>Get(3))continue;
                double score=Math.Abs(1.0*t2/total-(bitrate>800000?.25:bitrate>500000?.20:.125));
                if(score>=error)continue;
                error=score;
                best=new[]{t1/2,t1-t1/2,t2,1,brp}.SelectMany(BitConverter.GetBytes).ToArray();
            }
        }
        return best ?? throw new ArgumentException("设备无法精确生成所选位率");
    }

    public void Send(CanPacket p)
    {
        var bytes=new byte[20];
        BitConverter.TryWriteBytes(bytes,seq++%10);
        BitConverter.TryWriteBytes(bytes.AsSpan(4),p.Id|(p.Extended?0x80000000u:0u)|(p.Remote?0x40000000u:0u));
        bytes[8]=p.Dlc;
        bytes[9]=(byte)channel;
        p.Data.CopyTo(bytes,12);
        Check(bulk(dev,2,bytes,20,out int n,250));
        if(n!=20)throw new IOException("gs_usb 发送不完整");
    }

    public CanPacket? Receive()
    {
        int rc=bulk(dev,0x81,input,input.Length,out int n,3);
        if(rc==-7 && n==0)return null;
        Check(rc);
        if(n<20 || input[9]!=channel || BitConverter.ToUInt32(input)!=uint.MaxValue)return null;
        if((input[10]&1)!=0)throw new IOException("gs_usb 接收溢出");
        uint id=BitConverter.ToUInt32(input,4);
        if((id&0x20000000)!=0||input[8]>8||(input[10]&2)!=0)return null;
        bool rtr=(id&0x40000000)!=0;
        return new(id&0x1fffffff,rtr?[]:input[12..(12+input[8])],(id&0x80000000)!=0,Remote:rtr,RemoteLength:input[8]);
    }

    public void Dispose()
    {
        try{Transfer(2,channel,new byte[8]);}
        finally{release(dev,0);close(dev);exit(ctx);NativeLibrary.Free(dll);}
    }
}
