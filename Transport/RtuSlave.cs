using static System.Buffers.Binary.BinaryPrimitives;

/// <summary>Modbus RTU simulator. Local UI values and requests are serialized on the same lock.</summary>
public sealed class RtuSlave
{
    private readonly object gate=new();
    private readonly ushort[][] map=[new ushort[65536],new ushort[65536],new ushort[65536],new ushort[65536]];
    private readonly byte[] packet=new byte[256];
    private int pending;
    private byte unit=1;
    public long Requests, Replies, CrcErrors, Exceptions, Broadcasts;

    public byte Unit
    {
        get { lock(gate) return unit; }
        set
        {
            if(value is 0 or >247)throw new ArgumentOutOfRangeException(nameof(value),"从站地址应为 1–247");
            lock(gate){if(unit!=value)pending=0;unit=value;}
        }
    }

    private static void Check(int area,int address,int count)
    {
        if(area is <1 or >4)throw new ArgumentOutOfRangeException(nameof(area),"区域应为 1–4");
        if(address is <0 or >65535||count<=0||count>65536-address)
            throw new ArgumentOutOfRangeException(nameof(address),"地址范围限 0–65535");
    }

    public ushort[] Read(int area,int address,int count)
    {
        Check(area,address,count);
        lock(gate)return map[area-1][address..(address+count)];
    }

    public void Write(int area,int address,ushort[] values)
    {
        Check(area,address,values.Length);
        if(area<=2&&values.Any(x=>x>1))throw new ArgumentException("线圈和离散输入只能填写 0 或 1");
        lock(gate)values.CopyTo(map[area-1],address);
    }

    public void ResetParser(){lock(gate)pending=0;}
    public bool HasPending{get{lock(gate)return pending!=0;}}

    /// <summary>Handles fragments and adjacent frames. Call EndFrame at idle for truncated/unknown frames.</summary>
    public byte[][] Feed(byte[] chunk)
    {
        lock(gate)
        {
            List<byte[]> responses=[];
            foreach(byte b in chunk)
            {
                packet[pending++]=b;
                if(pending<4)continue;
                int length=packet[1] switch{
                    >=1 and <=6=>8,
                    15 or 16=>pending<7?256:Math.Min(256,9+packet[6]),
                    _=>Link.Crc(packet.AsSpan(0,pending))==0?pending:256
                };
                if(pending<length)continue;
                var reply=Dispatch();
                if(reply!=null)responses.Add(reply);
            }
            return responses.ToArray();
        }
    }

    public byte[][] EndFrame()
    {
        lock(gate)
        {
            if(pending==0)return [];
            byte[]? reply=Dispatch();
            return reply==null?[]:[reply];
        }
    }

    private byte[]? Dispatch()
    {
        var frame=packet.AsSpan(0,pending);
        pending=0;
        if(frame.Length<4||Link.Crc(frame)!=0){CrcErrors++;return null;}
        byte addr=frame[0],fc=frame[1];
        if(addr!=unit&&addr!=0)return null;
        Requests++;
        bool broadcast=addr==0;
        if(broadcast)
        {
            Broadcasts++;
            if(fc is not (5 or 6 or 15 or 16))return null;
        }
        var reply=Apply(frame[..^2],fc);
        if(broadcast)return null;
        WriteUInt16LittleEndian(reply.AsSpan(reply.Length-2),Link.Crc(reply.AsSpan(0,reply.Length-2)));
        Replies++;
        return reply;
    }

    private byte[] Apply(ReadOnlySpan<byte> pdu,byte fc)
    {
        byte[] Error(byte code){Exceptions++;return [unit,(byte)(fc|0x80),code,0,0];}
        if(fc is not (>=1 and <=6 or 15 or 16))return Error(1);
        if(pdu.Length<6||fc<=6&&pdu.Length!=6)return Error(3);
        int start=ReadUInt16BigEndian(pdu[2..]),quantity=ReadUInt16BigEndian(pdu[4..]);
        if(fc<=4)
        {
            if(quantity<1||quantity>(fc<=2?2000:125))return Error(3);
            if(start+quantity>65536)return Error(2);
            var data=map[fc-1];
            int bytes=fc<=2?(quantity+7)/8:quantity*2;
            var reply=new byte[bytes+5];
            reply[0]=unit;reply[1]=fc;reply[2]=(byte)bytes;
            for(int i=0;i<quantity;i++)
            {
                if(fc<=2)reply[3+i/8]|=(byte)(data[start+i]<<(i%8));
                else WriteUInt16BigEndian(reply.AsSpan(3+i*2),data[start+i]);
            }
            return reply;
        }
        var dest=map[fc is 5 or 15?0:2];
        if(fc is 5 or 6)
        {
            if(fc==5&&quantity is not (0 or 0xff00))return Error(3);
            dest[start]=fc==5?(ushort)(quantity==0?0:1):(ushort)quantity;
        }
        else
        {
            int bytes=fc==15?(quantity+7)/8:quantity*2;
            if(quantity<1||quantity>(fc==15?1968:123)||pdu.Length!=bytes+7||pdu[6]!=bytes)return Error(3);
            if(start+quantity>65536)return Error(2);
            for(int i=0;i<quantity;i++)
                dest[start+i]=fc==15?(ushort)((pdu[7+i/8]>>(i%8))&1):ReadUInt16BigEndian(pdu[(7+i*2)..]);
        }
        var ack=new byte[8];
        pdu[..6].CopyTo(ack);
        return ack;
    }
}
