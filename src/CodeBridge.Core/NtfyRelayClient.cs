using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeBridge.Core;

public enum RelayConnectionState
{
    Stopped,
    Connecting,
    Connected,
    Reconnecting,
}

public sealed record RelayStatus(RelayConnectionState State, string? Detail = null);

public sealed record RelayIncomingMessage(string Id, long TimeUnix, string Message, string Topic);

/// <summary>
/// Subscribes to an ntfy-compatible topic over WebSocket. The PC only makes
/// outbound HTTPS/WSS connections, so no port forwarding, public IP, or Windows
/// firewall rule is needed for messages to arrive from other networks.
/// </summary>
public sealed class NtfyRelayClient : IDisposable
{
    public const string DefaultBaseUrl = "https://ntfy.sh";
    public const int MaxMessageBytes = 64 * 1024;

    private static readonly int[] RetryDelaysMs = { 500, 1000, 2000, 4000, 8000, 15000, 30000 };

    private readonly object _sync = new();
    private readonly string _topic;
    private readonly Uri _baseUri;
    private readonly long _initialSinceUnix;
    private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private ClientWebSocket? _socket;
    private long _lastMessageTimeUnix;
    private bool _everConnected;
    private bool _disposed;

    public NtfyRelayClient(string baseUrl, string topic)
    {
        _baseUri = new Uri(NormalizeBaseUrl(baseUrl), UriKind.Absolute);
        _topic = NormalizeTopic(topic);
        _initialSinceUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
    }

    public string BaseUrl => _baseUri.ToString().TrimEnd('/');

    public string Topic => _topic;

    /// <summary>Raised on the relay worker thread.</summary>
    public event Action<RelayStatus>? StatusChanged;

    /// <summary>Raised for each new relay message, on the relay worker thread.</summary>
    public event Action<RelayIncomingMessage>? MessageReceived;

    public static string NewTopic()
    {
        Span<byte> bytes = stackalloc byte[12];
        RandomNumberGenerator.Fill(bytes);
        return "cb" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string NormalizeBaseUrl(string? input)
    {
        var value = (input ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return DefaultBaseUrl;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return DefaultBaseUrl;
        }

        var builder = new UriBuilder(uri)
        {
            Query = string.Empty,
            Fragment = string.Empty,
            Path = uri.AbsolutePath.TrimEnd('/') + "/",
        };
        return builder.Uri.ToString().TrimEnd('/');
    }

    public static string NormalizeTopic(string? input)
    {
        var value = (input ?? string.Empty).Trim();
        if (value.Length is < 1 or > 64)
        {
            return NewTopic();
        }

        foreach (var ch in value)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            {
                return NewTopic();
            }
        }

        return value;
    }

    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loop is not null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => RunLoopAsync(_cts.Token), CancellationToken.None);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? loop;
        ClientWebSocket? socket;

        lock (_sync)
        {
            cts = _cts;
            loop = _loop;
            socket = _socket;
            _cts = null;
            _loop = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            socket?.Abort();
        }
        catch (Exception)
        {
        }

        if (loop is not null)
        {
            try
            {
                loop.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
            }
        }

        cts?.Dispose();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    /// <summary>
    /// The WebSocket endpoint. "since" lets a reconnect catch up on messages
    /// that arrived while the connection was down, without replaying the whole
    /// server-side cache on every start.
    /// </summary>
    public Uri BuildWebSocketUri(long? sinceUnix)
    {
        var scheme = _baseUri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        var basePath = _baseUri.AbsolutePath.TrimEnd('/');
        var path = basePath + "/" + Uri.EscapeDataString(_topic) + "/ws";
        var builder = new UriBuilder(scheme, _baseUri.Host, _baseUri.IsDefaultPort ? -1 : _baseUri.Port, path);
        if (sinceUnix is { } since)
        {
            builder.Query = "since=" + since.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return builder.Uri;
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        var attempt = 0;
        var firstAttempt = true;
        while (!cancellationToken.IsCancellationRequested)
        {
            var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            try
            {
                socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
            }
            catch (ArgumentOutOfRangeException)
            {
            }

            lock (_sync)
            {
                _socket = socket;
            }

            var connected = false;
            string? failure = null;
            try
            {
                if (firstAttempt)
                {
                    firstAttempt = false;
                    RaiseStatus(RelayConnectionState.Connecting);
                }

                // The first connection intentionally has no "since": the current
                // cache must never be mistaken for new codes on startup. After a
                // successful connection, reconnects ask for what was missed.
                var since = _everConnected ? CurrentSinceUnix() : (long?)null;
                using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    connectTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                    await socket.ConnectAsync(BuildWebSocketUri(since), connectTimeout.Token)
                        .ConfigureAwait(false);
                }

                connected = true;
                _everConnected = true;
                attempt = 0;
                RaiseStatus(RelayConnectionState.Connected);
                await ReceiveLoopAsync(socket, cancellationToken).ConfigureAwait(false);
                failure = "connection closed";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failure = ex is OperationCanceledException ? "connect timeout" : ex.GetType().Name;
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_socket, socket))
                    {
                        _socket = null;
                    }
                }

                try
                {
                    if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    {
                        using var closeTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", closeTimeout.Token)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                }

                socket.Dispose();
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var delay = RetryDelaysMs[Math.Min(attempt, RetryDelaysMs.Length - 1)];
            attempt++;
            RaiseStatus(RelayConnectionState.Reconnecting, connected ? failure ?? "connection closed" : failure);
            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        RaiseStatus(RelayConnectionState.Stopped);
    }

    private long CurrentSinceUnix()
    {
        // Catch up from the last server timestamp seen (minus one second to be
        // forgiving about same-second messages). On the first connection this
        // is essentially "now", so old cached codes never trigger a copy.
        var last = Interlocked.Read(ref _lastMessageTimeUnix);
        if (last <= 0)
        {
            last = _initialSinceUnix;
        }

        return Math.Max(0, last - 1);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            using var messageBuffer = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                if (result.Count > 0)
                {
                    if (messageBuffer.Length + result.Count > MaxMessageBytes)
                    {
                        throw new WebSocketException("relay message too large");
                    }

                    messageBuffer.Write(buffer, 0, result.Count);
                }
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text || messageBuffer.Length == 0)
            {
                continue;
            }

            var json = Encoding.UTF8.GetString(messageBuffer.GetBuffer(), 0, (int)messageBuffer.Length);
            ProcessEvent(json);
        }
    }

    private void ProcessEvent(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var eventName = TryGetString(root, "event");
            if (!string.Equals(eventName, "message", StringComparison.Ordinal))
            {
                return;
            }

            var id = TryGetString(root, "id") ?? string.Empty;
            var message = TryGetString(root, "message");
            var topic = TryGetString(root, "topic") ?? _topic;
            var time = TryGetInt64(root, "time") ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            if (!string.IsNullOrEmpty(id) && !RememberId(id))
            {
                return;
            }

            if (time > 0)
            {
                Interlocked.Exchange(ref _lastMessageTimeUnix, time);
            }

            if (message is null)
            {
                return;
            }

            try
            {
                MessageReceived?.Invoke(new RelayIncomingMessage(id, time, message, topic));
            }
            catch (Exception)
            {
                // A bug in a consumer must not tear down the relay connection.
            }
        }
        catch (JsonException)
        {
        }
    }

    private bool RememberId(string id)
    {
        lock (_seenIds)
        {
            if (!_seenIds.Add(id))
            {
                return false;
            }

            _seenOrder.Enqueue(id);
            while (_seenOrder.Count > 256)
            {
                _seenIds.Remove(_seenOrder.Dequeue());
            }

            return true;
        }
    }

    private void RaiseStatus(RelayConnectionState state, string? detail = null)
    {
        try
        {
            StatusChanged?.Invoke(new RelayStatus(state, detail));
        }
        catch (Exception)
        {
        }
    }

    private static string? TryGetString(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static long? TryGetInt64(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var number))
            {
                return number;
            }
        }

        return null;
    }
}
