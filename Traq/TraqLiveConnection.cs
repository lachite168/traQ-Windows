using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace TraQ.Windows.Traq;

internal sealed class TraqLiveConnection(Uri endpoint, Uri server, CookieContainer cookies)
{
    private string _channel = "";
    private readonly SemaphoreSlim _changed = new(0, 1);

    public void Watch(Guid? channel)
    {
        var target = channel?.ToString() ?? "";
        if (Interlocked.Exchange(ref _channel, target) == target)
        {
            return;
        }

        // Watch is called on the UI thread. A pending signal already covers this change.
        if (_changed.CurrentCount == 0)
        {
            _changed.Release();
        }
    }

    public async Task RunAsync(Action<TraqEvent> onEvent, Action<bool> onConnection, CancellationToken token)
    {
        var backoff = TimeSpan.FromSeconds(2);
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var socket = new ClientWebSocket();
                socket.Options.Cookies = cookies;
                socket.Options.SetRequestHeader("Origin", server.GetLeftPart(UriPartial.Authority));
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
                socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
                try
                {
                    using var cycle = CancellationTokenSource.CreateLinkedTokenSource(token);
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(12));
                        await socket.ConnectAsync(endpoint, timeout.Token).ConfigureAwait(false);
                    }

                    onConnection(true);
                    backoff = TimeSpan.FromSeconds(2);
                    var send = SendLoopAsync(socket, cycle.Token);
                    var receive = ReceiveLoopAsync(socket, onEvent, cycle.Token);
                    await Task.WhenAny(send, receive).ConfigureAwait(false);
                    await cycle.CancelAsync().ConfigureAwait(false);
                    await Task.WhenAll(send, receive).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WebSocketException or HttpRequestException
                    or IOException or OperationCanceledException)
                {
                    // A dropped or stalled socket is reconnected below. REST remains available.
                }

                onConnection(false);
                await Task.Delay(backoff, token).ConfigureAwait(false);
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            onConnection(false);
        }
    }

    private async Task SendLoopAsync(ClientWebSocket socket, CancellationToken token)
    {
        string? sent = null;
        while (!token.IsCancellationRequested)
        {
            var channel = Volatile.Read(ref _channel);
            if (channel != sent)
            {
                var command = channel.Length == 0 ? "viewstate:" : $"viewstate:{channel}:monitoring";
                await SendAsync(socket, command, token).ConfigureAwait(false);
                sent = channel;
            }

            if (!await _changed.WaitAsync(TimeSpan.FromSeconds(20), token).ConfigureAwait(false))
            {
                await SendAsync(socket, "ping", token).ConfigureAwait(false);
            }
        }
    }

    private static async Task ReceiveLoopAsync(ClientWebSocket socket, Action<TraqEvent> onEvent, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();

        while (!token.IsCancellationRequested)
        {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            if (frame.MessageType != WebSocketMessageType.Text)
            {
                continue;
            }

            if (message.Length + frame.Count > 256 * 1024)
            {
                throw new IOException("traQ WebSocket event exceeds the receive limit.");
            }

            message.Write(buffer, 0, frame.Count);
            if (!frame.EndOfMessage)
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                if (TryParseEvent(json.RootElement) is { } update)
                {
                    onEvent(update);
                }
            }
            catch (JsonException)
            {
                // Unknown or malformed events do not prevent later events from being delivered.
            }

            message.SetLength(0);
        }
    }

    private static TraqEvent? TryParseEvent(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object ||
            !json.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String ||
            !json.TryGetProperty("body", out var body) ||
            body.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var key = body.TryGetProperty("message_id", out var messageId)
            ? messageId
            : body.TryGetProperty("id", out var id) ? id : default;
        Guid? parsed = key.ValueKind == JsonValueKind.String && key.TryGetGuid(out var guid)
            ? guid
            : null;
        return new TraqEvent(type.GetString()!, parsed);
    }

    private static ValueTask SendAsync(ClientWebSocket socket, string value, CancellationToken token) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(value).AsMemory(), WebSocketMessageType.Text, true, token);
}
