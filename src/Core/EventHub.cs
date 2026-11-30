using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace McHost;

/// <summary>Pushes live events (console lines, status changes, progress...) to every open UI over WebSockets.</summary>
public sealed class EventHub
{
    readonly ConcurrentDictionary<int, Channel<byte[]>> clients = new();
    int nextId;

    public int ClientCount => clients.Count;

    /// <summary>Also gets every event (the phone remote forwards them while a phone is open).</summary>
    public Action<string, object> Tap { get; set; }

    public void Broadcast(string type, object data)
    {
        try { Tap?.Invoke(type, data); } catch { }
        if (clients.IsEmpty) return;
        byte[] bytes;
        try { bytes = JsonSerializer.SerializeToUtf8Bytes(new { type, data }, Json.Api); }
        catch (Exception ex) { Log.Error("Event serialize failed: " + type, ex); return; }
        foreach (var c in clients.Values) c.Writer.TryWrite(bytes);
    }

    public async Task HandleAsync(WebSocket ws, CancellationToken ct)
    {
        int id = Interlocked.Increment(ref nextId);
        var ch = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(4000) { FullMode = BoundedChannelFullMode.DropOldest });
        clients[id] = ch;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var msg in ch.Reader.ReadAllAsync(cts.Token))
                {
                    if (ws.State != WebSocketState.Open) break;
                    await ws.SendAsync(msg, WebSocketMessageType.Text, true, cts.Token);
                }
            }
            catch { }
        });
        try
        {
            var buf = new byte[4096];
            while (ws.State == WebSocketState.Open && !cts.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { }
        finally
        {
            clients.TryRemove(id, out _);
            ch.Writer.TryComplete();
            cts.Cancel();
            try { await sender; } catch { }
            try { if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { }
        }
    }
}
