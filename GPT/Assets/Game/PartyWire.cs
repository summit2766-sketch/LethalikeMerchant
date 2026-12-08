using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;

// Length-prefixed UTF-8 frames. Neither reading nor writing waits for a slow peer.
internal sealed class PartyWire : IDisposable
{
    const int Limit = 256 * 1024;
    readonly Socket socket;
    readonly byte[] input = new byte[Limit + 4];
    readonly Queue<byte[]> output = new Queue<byte[]>();
    int buffered, queued, sent;
    public float LastRead { get; private set; }

    public PartyWire(Socket socket, float now)
    {
        this.socket = socket;
        socket.NoDelay = true;
        socket.Blocking = false;
        LastRead = now;
    }

    public void Send(string message)
    {
        int size = Encoding.UTF8.GetByteCount(message);
        if (size == 0 || size > Limit || queued + size + 4 > 4 * Limit)
            throw new IOException("연결 전송 대기량을 초과했습니다.");
        var frame = new byte[4 + size];
        frame[0] = (byte)(size >> 24);
        frame[1] = (byte)(size >> 16);
        frame[2] = (byte)(size >> 8);
        frame[3] = (byte)size;
        Encoding.UTF8.GetBytes(message, 0, message.Length, frame, 4);
        output.Enqueue(frame);
        queued += frame.Length;
    }

    public void Pump(float now, Action<string> receive)
    {
        if (now - LastRead > 25f) throw new IOException("연결 응답 시간이 초과되었습니다.");
        try
        {
            int sendBudget = Limit;
            while (output.Count > 0 && sendBudget > 0)
            {
                byte[] first = output.Peek();
                int wrote = socket.Send(first, sent, Math.Min(first.Length - sent, sendBudget), SocketFlags.None);
                if (wrote == 0) throw new EndOfStreamException();
                queued -= wrote;
                sent += wrote;
                sendBudget -= wrote;
                if (sent == first.Length) { output.Dequeue(); sent = 0; }
            }
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { }

        int budget = Limit;
        while (budget > 0 && socket.Poll(0, SelectMode.SelectRead))
        {
            int n = socket.Receive(input, buffered, Math.Min(input.Length - buffered, budget), SocketFlags.None);
            if (n == 0) throw new EndOfStreamException();
            LastRead = now;
            buffered += n;
            budget -= n;
            int offset = 0;
            while (buffered - offset >= 4)
            {
                int size = (input[offset] << 24) | (input[offset + 1] << 16) |
                    (input[offset + 2] << 8) | input[offset + 3];
                if (size < 1 || size > Limit) throw new InvalidDataException("잘못된 메시지 크기입니다.");
                if (buffered - offset - 4 < size) break;
                string message = Encoding.UTF8.GetString(input, offset + 4, size);
                offset += size + 4;
                receive(message);
            }
            if (offset > 0)
            {
                buffered -= offset;
                Buffer.BlockCopy(input, offset, input, 0, buffered);
            }
        }
    }

    public void Dispose() { socket.Dispose(); }
}
