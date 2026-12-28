using System;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace VTubeDeck;

sealed class Studio : IDisposable
{
    readonly ClientWebSocket socket = new();
    public void Dispose() => socket.Dispose();

    public async Task Connect(int port)
    {
        using var limit = new CancellationTokenSource(3000);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), limit.Token);
    }

    public async Task<JsonNode> Call(string method, object? data = null)
    {
        using var limit = new CancellationTokenSource(method is "AuthenticationToken" or "ModelLoad" ? 120000 : 10000);
        var id = Guid.NewGuid().ToString("N");
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            apiName = "VTubeStudioPublicAPI",
            apiVersion = "1.0",
            requestID = id,
            messageType = method + "Request",
            data = data ?? new { }
        });
        await socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, true, limit.Token);
        var buffer = new byte[16384];
        while (true)
        {
            using var stream = new MemoryStream();
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(), limit.Token);
                if (result.MessageType == WebSocketMessageType.Close) throw new IOException();
                stream.Write(buffer, 0, result.Count);
                if (stream.Length > 16000000) throw new InvalidDataException();
            } while (!result.EndOfMessage);
            var reply = JsonNode.Parse(stream.ToArray())!;
            if (reply["requestID"]?.ToString() != id) continue;
            var body = reply["data"]!;
            if (reply["messageType"]?.ToString() == "APIError")
                throw new InvalidOperationException(body["message"]?.ToString());
            return body;
        }
    }
}
