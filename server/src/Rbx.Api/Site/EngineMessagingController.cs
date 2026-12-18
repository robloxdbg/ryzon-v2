using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

public sealed class EngineMessageRouter
{
    public sealed class Connection(long universe, WebSocket socket)
    {
        public long Universe { get; } = universe;
        public ConcurrentDictionary<string, bool> Topics { get; } = new();
        readonly SemaphoreSlim _sending = new(1, 1);

        public async Task Send(string text, CancellationToken stop)
        {
            await _sending.WaitAsync(stop);
            try { await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, stop); }
            finally { _sending.Release(); }
        }
    }

    readonly ConcurrentDictionary<Connection, bool> _connections = new();

    public void Add(Connection connection) => _connections[connection] = true;
    public void Remove(Connection connection) => _connections.TryRemove(connection, out _);

    public async Task Publish(long universe, string topic, string message, CancellationToken stop)
    {
        var frame = JsonSerializer.Serialize(new { C = "m", M = new[] { new { H = "MessageRouterHub", M = "Message", A = new[] { topic, message } } } });
        foreach (var connection in _connections.Keys.Where(c => c.Universe == universe && c.Topics.ContainsKey(topic)))
        {
            try { await connection.Send(frame, stop); }
            catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        }
    }
}

[ApiController]
public class EngineMessagingController(EngineHost engine, EngineMessageRouter router, ILogger<EngineMessagingController> log) : ControllerBase
{
    const int MaxFrame = 64 * 1024;

    [Route("/_h/messagerouter/v1/router/signalr/connect")]
    public async Task Connect([FromQuery] long universeId)
    {
        if (!engine.Authorized(Request) || !HttpContext.WebSockets.IsWebSocketRequest || universeId <= 0)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        var connection = new EngineMessageRouter.Connection(universeId, socket);
        router.Add(connection);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        try
        {
            await connection.Send("{\"C\":\"init\",\"S\":1,\"M\":[]}", stop.Token);
            var keepAlive = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stop.Token);
                    await connection.Send("{}", stop.Token);
                }
            }, stop.Token);
            var buffer = new byte[MaxFrame];
            while (socket.State == WebSocketState.Open)
            {
                var length = 0;
                WebSocketReceiveResult received;
                do
                {
                    received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), stop.Token);
                    length += received.Count;
                }
                while (!received.EndOfMessage && length < buffer.Length);
                if (received.MessageType == WebSocketMessageType.Close) break;
                if (!received.EndOfMessage) break;
                await Handle(connection, Encoding.UTF8.GetString(buffer, 0, length), stop.Token);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or JsonException) { }
        finally
        {
            stop.Cancel();
            router.Remove(connection);
        }
    }

    async Task Handle(EngineMessageRouter.Connection connection, string text, CancellationToken stop)
    {
        using var frame = JsonDocument.Parse(text);
        var root = frame.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("M", out var method) || method.ValueKind != JsonValueKind.String) return;
        var id = root.TryGetProperty("I", out var i) ? i.ToString() : null;
        var args = root.TryGetProperty("A", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.ToString()).ToArray() : [];
        var topic = args.Length > 0 ? args[0] : "";
        if (topic.Length is 0 or > 80) return;
        switch (method.GetString())
        {
            case "Subscribe":
                connection.Topics[topic] = true;
                break;
            case "Unsubscribe":
                connection.Topics.TryRemove(topic, out _);
                break;
            case "Publish":
                await router.Publish(connection.Universe, topic, args.Length > 1 ? args[1] : "", stop);
                break;
            default:
                log.LogDebug("message router: unknown method {Method}", method.GetString());
                return;
        }
        if (id is not null) await connection.Send(JsonSerializer.Serialize(new { I = id }), stop);
    }
}
