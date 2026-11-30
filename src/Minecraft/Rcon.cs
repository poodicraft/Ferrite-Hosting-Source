using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace McHost;

/// <summary>
/// Minecraft RCON client. Keeps one connection open so the server log is not spammed with
/// "RCON client started" lines. Long answers arrive in several packets, so after the first packet
/// of an answer we send an empty command as a marker and read until its (empty) answer comes back.
/// Two rules of Minecraft's RCON: every network read must contain exactly one packet (so never send
/// two packets back-to-back), and unknown packet types close the connection.
/// </summary>
public sealed class RconClient : IDisposable
{
    TcpClient tcp;
    NetworkStream stream;
    int nextId = 10;
    readonly SemaphoreSlim gate = new(1, 1);
    public bool Connected => tcp?.Connected == true && stream != null;

    public async Task ConnectAsync(string host, int port, string password, CancellationToken ct)
    {
        Dispose();
        var c = new TcpClient { NoDelay = true };
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            await c.ConnectAsync(host, port, cts.Token);
        }
        tcp = c;
        stream = c.GetStream();
        int id = Interlocked.Increment(ref nextId);
        await SendAsync(id, 3, password, ct);
        var (rid, _, _) = await ReadPacketAsync(ct, TimeSpan.FromSeconds(8));
        if (rid == -1)
        {
            Dispose();
            throw new InvalidOperationException("RCON password was rejected");
        }
    }

    public async Task<string> ExecAsync(string command, CancellationToken ct = default, int timeoutMs = 10000)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!Connected) throw new InvalidOperationException("RCON is not connected");
            int id = Interlocked.Increment(ref nextId);
            int marker = Interlocked.Increment(ref nextId);
            var deadline = TimeSpan.FromMilliseconds(timeoutMs);
            await SendAsync(id, 2, command, ct);
            var sb = new StringBuilder();
            // first packet of the answer
            while (true)
            {
                var (rid, _, body) = await ReadPacketAsync(ct, deadline);
                if (rid == id) { sb.Append(body); break; }
            }
            // the server has now written the whole answer; the marker's reply comes after it
            await SendAsync(marker, 2, "", ct);
            while (true)
            {
                var (rid, _, body) = await ReadPacketAsync(ct, deadline);
                if (rid == marker) break;
                if (rid == id) sb.Append(body);
            }
            return sb.ToString();
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    async Task SendAsync(int id, int type, string body, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        var buf = new byte[4 + 4 + 4 + payload.Length + 2];
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0), 4 + 4 + payload.Length + 2);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4), id);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8), type);
        payload.CopyTo(buf, 12);
        await stream.WriteAsync(buf, ct);
        await stream.FlushAsync(ct);
    }

    async Task<(int id, int type, string body)> ReadPacketAsync(CancellationToken ct, TimeSpan timeout)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var head = new byte[4];
        await stream.ReadExactlyAsync(head, cts.Token);
        int len = BinaryPrimitives.ReadInt32LittleEndian(head);
        if (len < 10 || len > 1 << 22) throw new InvalidDataException("Bad RCON packet");
        var data = new byte[len];
        await stream.ReadExactlyAsync(data, cts.Token);
        int id = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0));
        int type = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        string body = Encoding.UTF8.GetString(data, 8, Math.Max(0, len - 10));
        return (id, type, body);
    }

    public void Dispose()
    {
        try { stream?.Dispose(); } catch { }
        try { tcp?.Dispose(); } catch { }
        stream = null;
        tcp = null;
    }
}
