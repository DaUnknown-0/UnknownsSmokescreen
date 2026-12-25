// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Kleiner Klient für obs-websocket 5 (seit OBS 28 fest in OBS eingebaut). Verbindet nur mit 127.0.0.1.
using System;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace UnknownsSmokescreen.Obs;

/// <summary>OBS answered, but refused the password.</summary>
internal sealed class ObsAuthException : Exception { }

/// <summary>OBS refused one request.</summary>
internal sealed class ObsRequestException : Exception
{
    internal ObsRequestException(string request, int code, string comment) : base($"{request}: {code} {comment}") { }
}

internal sealed class ObsClient : IDisposable
{
    private const int AuthenticationFailed = 4009;
    private readonly ClientWebSocket socket = new();
    private readonly byte[] buffer = new byte[16384];
    private int number;

    private ObsClient() { }

    internal static async Task<ObsClient> Connect(int port, string password, CancellationToken cancel)
    {
        var client = new ObsClient();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(4000);
            client.socket.Options.Proxy = null;
            client.socket.Options.AddSubProtocol("obswebsocket.json");
            await client.socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), limit.Token).ConfigureAwait(false);
            var hello = await client.Receive(0, limit.Token).ConfigureAwait(false);
            var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
            if (hello["authentication"] is JsonObject a)
                identify["authentication"] = Answer(password ?? "", (string)a["salt"], (string)a["challenge"]);
            await client.Send(1, identify, limit.Token).ConfigureAwait(false);
            await client.Receive(2, limit.Token).ConfigureAwait(false);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    private static string Answer(string password, string salt, string challenge)
    {
        using var sha = SHA256.Create();
        string secret = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    /// <summary>One request, one answer. Returns the response data (never null).</summary>
    internal async Task<JsonObject> Request(string type, JsonObject data, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(5000);
        string id = (++number).ToString();
        await Send(6, new JsonObject { ["requestType"] = type, ["requestId"] = id, ["requestData"] = data ?? new JsonObject() }, limit.Token).ConfigureAwait(false);
        while (true)
        {
            var d = await Receive(7, limit.Token).ConfigureAwait(false);
            if ((string)d["requestId"] != id) continue;
            var status = d["requestStatus"];
            if (!(bool)status["result"]) throw new ObsRequestException(type, (int)status["code"], (string)status["comment"]);
            return d["responseData"] as JsonObject ?? new JsonObject();
        }
    }

    private Task Send(int op, JsonObject d, CancellationToken cancel)
    {
        var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["op"] = op, ["d"] = d }.ToJsonString());
        return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancel);
    }

    private async Task<JsonObject> Receive(int op, CancellationToken cancel)
    {
        while (true)
        {
            using var all = new MemoryStream();
            WebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancel).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    if ((int)(part.CloseStatus ?? 0) == AuthenticationFailed) throw new ObsAuthException();
                    throw new IOException($"OBS closed the connection ({(int)(part.CloseStatus ?? 0)} {part.CloseStatusDescription})");
                }
                all.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            var message = JsonNode.Parse(Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length));
            if ((int)message["op"] == op) return message["d"] as JsonObject ?? new JsonObject();
        }
    }

    public void Dispose()
    {
        try { if (socket.State == WebSocketState.Open) socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).Wait(500); }
        catch { }
        socket.Dispose();
    }
}
