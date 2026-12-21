using static System.Buffers.Binary.BinaryPrimitives;

public sealed partial class Link
{
    public event Action<byte[]>? ModbusSent;
    private ushort transaction;
    private readonly object sync = new();
    private Pending? pending;

    internal sealed class Pending(byte[] request, ushort count, bool tcp, ushort id)
    {
        public readonly TaskCompletionSource<byte[]> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<byte> buffer = new();

        public void Feed(byte[] chunk)
        {
            buffer.AddRange(chunk);
            while (buffer.Count >= (tcp ? 7 : 3))
            {
                int size;
                if (tcp)
                {
                    int length = buffer[4]*256 + buffer[5];
                    if (buffer[2]!=0 || buffer[3]!=0 || length is <2 or >254)
                        throw new IOException("Modbus TCP 报头无效");
                    size = 6 + length;
                }
                else
                {
                    if (buffer[0]!=request[0] || (buffer[1]&0x7f)!=request[1])
                    {
                        buffer.RemoveAt(0);
                        continue;
                    }
                    size = buffer[1] >= 128 ? 5 : request[1] <= 4 ? 5 + buffer[2] : 8;
                }
                if (buffer.Count < size) return;
                byte[] frame = buffer.GetRange(0,size).ToArray();
                buffer.RemoveRange(0,size);
                if (tcp && ReadUInt16BigEndian(frame)!=id) continue;
                if (!tcp && Crc(frame)!=0) throw new IOException("Modbus RTU CRC 校验失败");
                ReadOnlySpan<byte> pdu = tcp ? frame.AsSpan(6) : frame.AsSpan(0,size-2);
                if (pdu[0]!=request[0] || (pdu[1]&0x7f)!=request[1])
                    throw new IOException("Modbus 站号或功能码不匹配");
                if (pdu[1] >= 128)
                {
                    if (pdu.Length!=3) throw new IOException("Modbus 异常响应长度错误");
                    throw new IOException($"Modbus 异常码 0x{pdu[2]:X2}");
                }
                if (request[1] <= 4)
                {
                    int expected = request[1] <= 2 ? (count+7)/8 : 2*count;
                    if (pdu.Length != expected+3 || pdu[2]!=expected) throw new IOException("Modbus 应答字节数错误");
                    Reply.TrySetResult(pdu[3..].ToArray());
                }
                else
                {
                    if (!pdu.SequenceEqual(request.AsSpan(0,6))) throw new IOException("Modbus 写入回显与请求不符");
                    Reply.TrySetResult(pdu[2..].ToArray());
                }
                return;
            }
        }
    }

    private void Dispatch(byte[] bytes,string peer)
    {
        lock (sync)
        {
            if (pending != null && !pending.Reply.Task.IsCompleted)
            {
                try { pending.Feed(bytes); }
                catch (IOException ex) { pending.Reply.TrySetException(ex); }
            }
        }
        receive(bytes,peer);
    }

    internal static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xffff;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i=0; i<8; i++) crc=(ushort)((crc>>1)^((crc&1)==0 ? 0 : 0xa001));
        }
        return crc;
    }

    internal static byte[] BuildRequest(byte unit, byte function, ushort address, ushort count, ushort[] values, bool tcp, ushort id)
    {
        int limit = function switch
        {
            1 or 2 => 2000, 3 or 4 => 125, 5 or 6 => 1, 15 => 1968, 16 => 123,
            _ => throw new ArgumentException("未支持的 Modbus 功能码")
        };
        if (!tcp && unit is 0 or >247) throw new ArgumentException("RTU 站号应为 1 到 247");
        if (count < 1 || count > limit || address + count > 65536) throw new ArgumentException("地址或数量超出范围");
        if (function > 4 && values.Length!=count) throw new ArgumentException("写入值数量不匹配");
        if (function is 5 or 15 && values.Any(x=>x>1)) throw new ArgumentException("线圈值应为 0 或 1");
        int extra = function switch { 15 => 1+(count+7)/8, 16 => 1+count*2, _ => 0 };
        byte[] frame = new byte[6 + extra + (tcp ? 6 : 2)];
        var pdu = frame.AsSpan(tcp ? 6 : 0,6+extra);
        pdu[0] = unit;
        pdu[1] = function;
        WriteUInt16BigEndian(pdu[2..],address);
        WriteUInt16BigEndian(pdu[4..],function switch
        {
            5 => (ushort)(values[0]==0 ? 0 : 0xff00), 6 => values[0], _ => count
        });
        if (extra>0)
        {
            pdu[6]=(byte)(extra-1);
            for (int i=0;i<count;i++)
                if (function==15) pdu[7+i/8] |= (byte)(values[i]<<(i%8));
                else WriteUInt16BigEndian(pdu[(7+2*i)..],values[i]);
        }
        if (tcp)
        {
            WriteUInt16BigEndian(frame,id);
            WriteUInt16BigEndian(frame.AsSpan(4),(ushort)pdu.Length);
        }
        else WriteUInt16LittleEndian(frame.AsSpan(pdu.Length),Crc(pdu));
        return frame;
    }

    /// <summary>Reads return packed coils or big-endian registers. Writes return four echo bytes. No auto-retry.</summary>
    public async Task<byte[]> ModbusAsync(byte unit,byte function,ushort address,ushort count,ushort[] values,CancellationToken ct)
    {
        if (protocol == "raw") throw new InvalidOperationException("请先选择 Modbus 协议");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct,lifetime.Token);
        var token = linked.Token;
        await bus.WaitAsync(token).ConfigureAwait(false);
        try
        {
            bool tcp = protocol=="tcp";
            ushort id = ++transaction;
            var frame = BuildRequest(unit,function,address,count,values,tcp,id);
            var reply = new Pending(tcp ? frame[6..] : frame[..^2],count,tcp,id);
            if (!tcp) await Task.Delay(interFrameMs,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (sync) pending = reply;
            ModbusSent?.Invoke(frame.ToArray());
            await Transmit(frame,token).ConfigureAwait(false);
            return await reply.Reply.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs),token).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException(function > 4 ? "Modbus 写入超时，结果未知，请先读回确认" : "Modbus 读取超时",ex);
        }
        finally
        {
            lock (sync) pending = null;
            bus.Release();
        }
    }
}
