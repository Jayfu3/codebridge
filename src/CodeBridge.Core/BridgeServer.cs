using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeBridge.Core;

public sealed class CodeReceivedEventArgs : EventArgs
{
    public required string Code { get; init; }
    public string? Sender { get; init; }
    public required IPAddress ClientAddress { get; init; }
    public DateTimeOffset ReceivedAt { get; init; } = DateTimeOffset.Now;
}

/// <summary>
/// A tiny HTTP server for iOS Shortcuts. It has no external dependencies and
/// binds to all IPv4 interfaces. Only loopback, private, link-local and
/// Tailscale (100.64.0.0/10) clients are accepted.
/// </summary>
public sealed class BridgeServer : IDisposable
{
    public const int DefaultPort = 8765;
    public const string ServiceName = "CodeBridge";
    public const string Version = "1.0.0";

    private const int MaxHeaderBytes = 32 * 1024;
    private const int MaxBodyBytes = 32 * 1024;
    private const int RequestTimeoutSeconds = 10;
    private const int DuplicateWindowSeconds = 12;
    private const int MaxRequestsPerMinute = 180;
    private const int MaxAuthFailuresPerFiveMinutes = 10;

    private readonly object _lifecycleLock = new();
    private readonly object _duplicateLock = new();
    private readonly object _rateLock = new();
    private readonly Dictionary<IPAddress, RateState> _rateStates = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private string _token;
    private string? _lastCode;
    private DateTime _lastCodeAt;
    private bool _disposed;

    public BridgeServer(int port, string token)
    {
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }

        Port = port;
        _token = ValidateToken(token);
    }

    public int Port { get; }

    /// <summary>Signed, secret-free shortcut served to the phone by the import page.</summary>
    public byte[]? ShortcutBytes { get; set; }

    /// <summary>HTML page used to install the shortcut and configure the Message automation.</summary>
    public string? ImportPageHtml { get; set; }

    /// <summary>Local copy of the QR renderer used by the import page.</summary>
    public byte[]? QrScriptBytes { get; set; }

    /// <summary>Raised for a freshly received code, on a worker thread.</summary>
    public event Action<CodeReceivedEventArgs>? CodeReceived;

    /// <summary>Diagnostics that never contain message bodies, tokens or codes.</summary>
    public event Action<string>? Diagnostic;

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _listener is not null;
            }
        }
    }

    public string Token
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _token;
            }
        }
    }

    public void SetToken(string token)
    {
        var normalized = ValidateToken(token);
        lock (_lifecycleLock)
        {
            _token = normalized;
        }
    }

    public static string GenerateToken()
    {
        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listener is not null)
            {
                return;
            }

            var listener = new TcpListener(IPAddress.Any, Port);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
            listener.Start(64);
            _listener = listener;
            _cts = new CancellationTokenSource();
            _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        }

        Diagnostic?.Invoke($"listening on 0.0.0.0:{Port}");
    }

    public void Stop()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? loop;

        lock (_lifecycleLock)
        {
            listener = _listener;
            cts = _cts;
            loop = _acceptLoop;
            _listener = null;
            _cts = null;
            _acceptLoop = null;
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
            listener?.Stop();
        }
        catch (SocketException)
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
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex)
            {
                Diagnostic?.Invoke($"accept failed: {ex.SocketErrorCode}");
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var remoteEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
                var remote = remoteEndPoint?.Address ?? IPAddress.None;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

                if (!IsAllowedAddress(remote))
                {
                    Diagnostic?.Invoke($"403 forbidden client {remote}");
                    await SendJsonAsync(stream, 403, """{"error":"forbidden"}""", timeout.Token).ConfigureAwait(false);
                    return;
                }

                HttpRequest request;
                try
                {
                    request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
                }
                catch (HttpProtocolException ex)
                {
                    Diagnostic?.Invoke($"bad request from {remote}: {ex.Message}");
                    await SendJsonAsync(stream, ex.StatusCode, ex.JsonBody, timeout.Token).ConfigureAwait(false);
                    return;
                }

                if (!AllowRequest(remote, out var retryAfter))
                {
                    Diagnostic?.Invoke($"429 rate limited client {remote}");
                    await SendJsonAsync(stream, 429, """{"error":"rate_limited"}""", timeout.Token, retryAfter: retryAfter)
                        .ConfigureAwait(false);
                    return;
                }

                await RouteAsync(stream, remote, request, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                Diagnostic?.Invoke($"request error: {ex.GetType().Name}");
            }
        }
    }

    private async Task RouteAsync(NetworkStream stream, IPAddress remote, HttpRequest request, CancellationToken token)
    {
        if (request.Path == "/health")
        {
            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(stream, 405, """{"error":"method_not_allowed"}""", token, allow: "GET")
                    .ConfigureAwait(false);
                return;
            }

            await SendJsonAsync(stream, 200,
                $$"""{"ok":true,"service":"{{ServiceName}}","version":"{{Version}}"}""", token)
                .ConfigureAwait(false);
            return;
        }

        if (request.Path is "/import" or "/import/")
        {
            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(stream, 405, """{"error":"method_not_allowed"}""", token, allow: "GET")
                    .ConfigureAwait(false);
                return;
            }

            var html = ImportPageHtml;
            if (string.IsNullOrEmpty(html))
            {
                await SendJsonAsync(stream, 404, """{"error":"not_found"}""", token).ConfigureAwait(false);
                return;
            }

            await SendContentAsync(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html),
                token, cacheControl: "no-store").ConfigureAwait(false);
            return;
        }

        if (request.Path == "/import/qrcode.js")
        {
            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(stream, 405, """{"error":"method_not_allowed"}""", token, allow: "GET")
                    .ConfigureAwait(false);
                return;
            }

            var script = QrScriptBytes;
            if (script is null || script.Length == 0)
            {
                await SendJsonAsync(stream, 404, """{"error":"not_found"}""", token).ConfigureAwait(false);
                return;
            }

            await SendContentAsync(stream, 200, "application/javascript; charset=utf-8", script, token,
                cacheControl: "public, max-age=3600").ConfigureAwait(false);
            return;
        }

        if (request.Path is "/shortcut" or "/shortcut/")
        {
            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(stream, 405, """{"error":"method_not_allowed"}""", token, allow: "GET")
                    .ConfigureAwait(false);
                return;
            }

            var shortcut = ShortcutBytes;
            if (shortcut is null || shortcut.Length == 0)
            {
                await SendJsonAsync(stream, 404, """{"error":"not_found"}""", token).ConfigureAwait(false);
                return;
            }

            await SendContentAsync(stream, 200, "application/octet-stream", shortcut, token,
                cacheControl: "no-store", downloadName: "CodeBridge.shortcut").ConfigureAwait(false);
            return;
        }

        if (request.Path is "/otp" or "/otp/")
        {
            if (!string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                await SendJsonAsync(stream, 405, """{"error":"method_not_allowed"}""", token, allow: "POST")
                    .ConfigureAwait(false);
                return;
            }

            await HandleOtpPostAsync(stream, remote, request, token).ConfigureAwait(false);
            return;
        }

        await SendJsonAsync(stream, 404, """{"error":"not_found"}""", token).ConfigureAwait(false);
    }

    private async Task HandleOtpPostAsync(NetworkStream stream, IPAddress remote, HttpRequest request, CancellationToken token)
    {
        var payload = ParsePayload(request);
        var currentToken = Token;

        if (!IsAuthorized(payload, request.Headers, currentToken, out var tokenSupplied))
        {
            var failures = RecordAuthFailure(remote);
            Diagnostic?.Invoke($"401 unauthorized client {remote} (token supplied: {(tokenSupplied ? "yes" : "no")})");
            var status = failures > MaxAuthFailuresPerFiveMinutes ? 429 : 401;
            var body = status == 429 ? """{"error":"rate_limited"}""" : """{"error":"unauthorized"}""";
            await SendJsonAsync(stream, status, body, token).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(payload.Text))
        {
            await SendJsonAsync(stream, 200, """{"code":null}""", token).ConfigureAwait(false);
            return;
        }

        var code = CodeParser.Extract(payload.Text);
        if (code is null)
        {
            Diagnostic?.Invoke($"no code in message from {remote} ({payload.Text.Length} chars)");
            await SendJsonAsync(stream, 200, """{"code":null}""", token).ConfigureAwait(false);
            return;
        }

        var sender = SanitizeSender(payload.Sender);
        var duplicate = false;
        var now = DateTime.UtcNow;
        lock (_duplicateLock)
        {
            if (string.Equals(_lastCode, code, StringComparison.Ordinal) &&
                (now - _lastCodeAt).TotalSeconds < DuplicateWindowSeconds)
            {
                duplicate = true;
            }
            else
            {
                _lastCode = code;
                _lastCodeAt = now;
            }
        }

        if (!duplicate)
        {
            Diagnostic?.Invoke($"code received from {remote} ({code.Length} chars)");
            try
            {
                CodeReceived?.Invoke(new CodeReceivedEventArgs
                {
                    Code = code,
                    Sender = sender,
                    ClientAddress = remote,
                    ReceivedAt = DateTimeOffset.Now,
                });
            }
            catch (Exception ex)
            {
                Diagnostic?.Invoke($"receiver callback failed: {ex.GetType().Name}");
            }
        }
        else
        {
            Diagnostic?.Invoke($"duplicate message ignored from {remote}");
        }

        var response = duplicate
            ? "{\"code\":" + JsonSerializer.Serialize(code) + ",\"duplicate\":true}"
            : "{\"code\":" + JsonSerializer.Serialize(code) + "}";
        await SendJsonAsync(stream, 200, response, token).ConfigureAwait(false);
    }

    private static bool IsAuthorized(ParsedPayload payload, Dictionary<string, string> headers, string expectedToken, out bool supplied)
    {
        var candidates = new List<string>(3);

        if (!string.IsNullOrEmpty(payload.Token))
        {
            candidates.Add(payload.Token);
        }

        if (headers.TryGetValue("X-Bridge-Token", out var xToken) && !string.IsNullOrWhiteSpace(xToken))
        {
            candidates.Add(xToken);
        }

        if (headers.TryGetValue("Authorization", out var authorization) && !string.IsNullOrWhiteSpace(authorization))
        {
            var value = authorization.Trim();
            if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                value = value["Bearer ".Length..].Trim();
            }

            if (value.Length > 0)
            {
                candidates.Add(value);
            }
        }

        supplied = candidates.Count > 0;
        var expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
        foreach (var candidate in candidates)
        {
            var normalized = RemoveWhitespace(candidate);
            var candidateBytes = Encoding.UTF8.GetBytes(normalized);
            if (candidateBytes.Length == expectedBytes.Length &&
                CryptographicOperations.FixedTimeEquals(candidateBytes, expectedBytes))
            {
                return true;
            }
        }

        return false;
    }

    private static string RemoveWhitespace(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (!char.IsWhiteSpace(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static string? SanitizeSender(string? sender)
    {
        if (string.IsNullOrWhiteSpace(sender))
        {
            return null;
        }

        var builder = new StringBuilder(Math.Min(sender.Length, 40));
        foreach (var ch in sender.Trim())
        {
            if (builder.Length >= 40)
            {
                break;
            }

            if (!char.IsControl(ch) && ch is not '\u202A' and not '\u202B' and not '\u202C' and not '\u202D' and not '\u202E')
            {
                builder.Append(ch);
            }
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    private ParsedPayload ParsePayload(HttpRequest request)
    {
        var contentType = request.Headers.TryGetValue("Content-Type", out var ct) ? ct : string.Empty;
        var raw = Encoding.UTF8.GetString(request.Body);
        string? bodyToken = null;
        string text = string.Empty;
        string? sender = null;

        if (contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            var form = ParseForm(raw);
            form.TryGetValue("token", out bodyToken);
            text = FirstNonEmpty(form, "text", "message", "content", "body") ?? string.Empty;
            sender = FirstNonEmpty(form, "sender", "from");
            return new ParsedPayload(TrimToken(bodyToken), text, sender);
        }

        if (TryParseJson(raw, out var document))
        {
            using (document)
            {
                if (document is not null)
                {
                    var root = document.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        bodyToken = GetToken(root);
                        text = GetMessageText(root) ?? string.Empty;
                        sender = GetStringProperty(root, "sender") ?? GetStringProperty(root, "from");
                        if (text.Length == 0)
                        {
                            foreach (var name in new[] { "message", "content", "body" })
                            {
                                if (TryGetProperty(root, name, out var nested) &&
                                    nested.ValueKind == JsonValueKind.Object)
                                {
                                    sender ??= GetStringProperty(nested, "sender") ?? GetStringProperty(nested, "from");
                                    text = GetMessageText(nested, requireTextKey: false) ?? string.Empty;
                                    if (text.Length > 0)
                                    {
                                        break;
                                    }
                                }
                            }
                        }

                        return new ParsedPayload(TrimToken(bodyToken), text, sender);
                    }

                    if (root.ValueKind == JsonValueKind.String)
                    {
                        return new ParsedPayload(null, root.GetString() ?? string.Empty, null);
                    }
                }
            }
        }

        // Not JSON (or malformed JSON): treat the body as a plain SMS body. The
        // token must then arrive through a header.
        return new ParsedPayload(null, raw, null);
    }

    private static string? TrimToken(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? GetToken(JsonElement root)
    {
        if (!TryGetProperty(root, "token", out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? GetMessageText(JsonElement root, bool requireTextKey = true)
    {
        var names = requireTextKey
            ? new[] { "text", "message", "content", "body" }
            : new[] { "content", "text", "message", "body" };

        foreach (var name in names)
        {
            if (!TryGetProperty(root, name, out var value))
            {
                continue;
            }

            var text = ReadTextElement(value);
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }
        }

        return null;
    }

    private static string? ReadTextElement(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Object:
                foreach (var name in new[] { "content", "text", "message", "body" })
                {
                    if (TryGetProperty(value, name, out var nested))
                    {
                        var text = ReadTextElement(nested);
                        if (!string.IsNullOrEmpty(text))
                        {
                            return text;
                        }
                    }
                }

                return null;
            case JsonValueKind.Array:
                var parts = new List<string>();
                foreach (var item in value.EnumerateArray())
                {
                    var text = ReadTextElement(item);
                    if (!string.IsNullOrEmpty(text))
                    {
                        parts.Add(text);
                    }
                }

                return parts.Count == 0 ? null : string.Join("\n", parts);
            default:
                return null;
        }
    }

    private static string? GetStringProperty(JsonElement root, string name)
    {
        return TryGetProperty(root, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryParseJson(string raw, out JsonDocument? document)
    {
        document = null;
        var trimmed = raw.TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '[' && trimmed[0] != '"'))
        {
            return false;
        }

        try
        {
            document = JsonDocument.Parse(raw, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 12,
            });
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static Dictionary<string, string> ParseForm(string raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=');
            var key = index >= 0 ? pair[..index] : pair;
            var value = index >= 0 ? pair[(index + 1)..] : string.Empty;
            key = DecodeForm(key);
            value = DecodeForm(value);
            if (key.Length > 0)
            {
                result[key] = value;
            }
        }

        return result;

        static string DecodeForm(string value)
        {
            try
            {
                return Uri.UnescapeDataString(value.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                return value;
            }
        }
    }

    private static string? FirstNonEmpty(Dictionary<string, string> values, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static async Task<HttpRequest> ReadRequestAsync(NetworkStream stream, CancellationToken token)
    {
        using var headerBuffer = new MemoryStream();
        var chunk = new byte[4096];
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false);
            if (read == 0)
            {
                throw new HttpProtocolException(400, "bad_request");
            }

            headerBuffer.Write(chunk, 0, read);
            if (headerBuffer.Length > MaxHeaderBytes)
            {
                throw new HttpProtocolException(431, "headers_too_large");
            }

            headerEnd = FindHeaderEnd(headerBuffer.GetBuffer(), (int)headerBuffer.Length);
        }

        var all = headerBuffer.ToArray();
        var headerText = Encoding.Latin1.GetString(all, 0, headerEnd);
        var lines = headerText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            throw new HttpProtocolException(400, "bad_request");
        }

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2 || requestLine.Length > 3)
        {
            throw new HttpProtocolException(400, "bad_request");
        }

        var method = requestLine[0].ToUpperInvariant();
        var rawTarget = requestLine[1];
        if (rawTarget.Length > 4096)
        {
            throw new HttpProtocolException(414, "uri_too_long");
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0)
            {
                continue;
            }

            if (headers.Count >= 100)
            {
                throw new HttpProtocolException(431, "headers_too_large");
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                throw new HttpProtocolException(400, "bad_request");
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Length == 0)
            {
                throw new HttpProtocolException(400, "bad_request");
            }

            if (headers.TryGetValue(name, out var existing))
            {
                headers[name] = existing + ", " + value;
            }
            else
            {
                headers[name] = value;
            }
        }

        if (headers.TryGetValue("Transfer-Encoding", out var transferEncoding) &&
            !string.Equals(transferEncoding, "identity", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpProtocolException(400, "chunked_not_supported");
        }

        long contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var contentLengthValue))
        {
            if (!long.TryParse(contentLengthValue, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out contentLength) ||
                contentLength < 0)
            {
                throw new HttpProtocolException(400, "bad_content_length");
            }

            if (contentLength > MaxBodyBytes)
            {
                throw new HttpProtocolException(413, "body_too_large");
            }
        }

        var bodyStart = headerEnd + 4;
        var leftover = all.Length - bodyStart;
        var body = new byte[contentLength];
        var copied = (int)Math.Min(leftover, contentLength);
        if (copied > 0)
        {
            Buffer.BlockCopy(all, bodyStart, body, 0, copied);
        }

        var remaining = (int)contentLength - copied;
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(body.AsMemory(copied, remaining), token).ConfigureAwait(false);
            if (read == 0)
            {
                throw new HttpProtocolException(400, "bad_request");
            }

            copied += read;
            remaining -= read;
        }

        var queryIndex = rawTarget.IndexOf('?');
        var path = queryIndex >= 0 ? rawTarget[..queryIndex] : rawTarget;
        var query = queryIndex >= 0 ? rawTarget[(queryIndex + 1)..] : string.Empty;
        path = Uri.UnescapeDataString(path);
        if (!path.StartsWith('/'))
        {
            throw new HttpProtocolException(400, "bad_request");
        }

        return new HttpRequest(method, path, query, headers, body);
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (var i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task SendJsonAsync(NetworkStream stream, int status, string json, CancellationToken token,
        string? allow = null, int? retryAfter = null)
    {
        await SendContentAsync(stream, status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), token,
            cacheControl: "no-store", allow: allow, retryAfter: retryAfter).ConfigureAwait(false);
    }

    private static async Task SendContentAsync(NetworkStream stream, int status, string contentType, byte[] body,
        CancellationToken token, string cacheControl = "no-store", string? allow = null, int? retryAfter = null,
        string? downloadName = null)
    {
        var reason = status switch
        {
            200 => "OK",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            408 => "Request Timeout",
            413 => "Payload Too Large",
            414 => "URI Too Long",
            429 => "Too Many Requests",
            431 => "Request Header Fields Too Large",
            500 => "Internal Server Error",
            _ => "Error",
        };

        var headers = new StringBuilder();
        headers.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        headers.Append("Content-Type: ").Append(contentType).Append("\r\n");
        headers.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        headers.Append("Cache-Control: ").Append(cacheControl).Append("\r\n");
        headers.Append("X-Content-Type-Options: nosniff\r\n");
        headers.Append("Connection: close\r\n");
        if (allow is not null)
        {
            headers.Append("Allow: ").Append(allow).Append("\r\n");
        }

        if (retryAfter is not null)
        {
            headers.Append("Retry-After: ").Append(retryAfter.Value).Append("\r\n");
        }

        if (downloadName is not null)
        {
            headers.Append("Content-Disposition: attachment; filename=\"").Append(downloadName).Append("\"\r\n");
        }

        headers.Append("\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(headers.ToString());
        try
        {
            await stream.WriteAsync(headerBytes, token).ConfigureAwait(false);
            await stream.WriteAsync(body, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private bool AllowRequest(IPAddress remote, out int retryAfter)
    {
        retryAfter = 0;
        var now = DateTime.UtcNow;
        lock (_rateLock)
        {
            if (!_rateStates.TryGetValue(remote, out var state))
            {
                state = new RateState();
                _rateStates[remote] = state;
            }

            state.Prune(now);
            if (state.Requests.Count >= MaxRequestsPerMinute)
            {
                retryAfter = Math.Max(1, 60 - (int)(now - state.Requests.Peek()).TotalSeconds);
                return false;
            }

            state.Requests.Enqueue(now);
            if (_rateStates.Count > 512)
            {
                var stale = _rateStates
                    .Where(pair => pair.Value.IsStale(now))
                    .Select(pair => pair.Key)
                    .ToList();
                foreach (var key in stale)
                {
                    _rateStates.Remove(key);
                }
            }

            return true;
        }
    }

    private int RecordAuthFailure(IPAddress remote)
    {
        var now = DateTime.UtcNow;
        lock (_rateLock)
        {
            if (!_rateStates.TryGetValue(remote, out var state))
            {
                state = new RateState();
                _rateStates[remote] = state;
            }

            state.Prune(now);
            state.AuthFailures.Enqueue(now);
            return state.AuthFailures.Count;
        }
    }

    public static bool IsAllowedAddress(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254) ||
                   (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return address.IsIPv6LinkLocal || (bytes[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    private static string ValidateToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Token must not be empty.", nameof(token));
        }

        var normalized = RemoveWhitespace(token);
        if (normalized.Length < 8)
        {
            throw new ArgumentException("Token must contain at least 8 characters.", nameof(token));
        }

        return normalized;
    }

    private sealed record HttpRequest(string Method, string Path, string Query, Dictionary<string, string> Headers, byte[] Body);

    private sealed record ParsedPayload(string? Token, string Text, string? Sender);

    private sealed class RateState
    {
        public Queue<DateTime> Requests { get; } = new();
        public Queue<DateTime> AuthFailures { get; } = new();

        public void Prune(DateTime now)
        {
            while (Requests.Count > 0 && (now - Requests.Peek()).TotalSeconds > 60)
            {
                Requests.Dequeue();
            }

            while (AuthFailures.Count > 0 && (now - AuthFailures.Peek()).TotalSeconds > 300)
            {
                AuthFailures.Dequeue();
            }
        }

        public bool IsStale(DateTime now)
        {
            Prune(now);
            return Requests.Count == 0 && AuthFailures.Count == 0;
        }
    }

    private sealed class HttpProtocolException : Exception
    {
        public HttpProtocolException(int statusCode, string message) : base(message)
        {
            StatusCode = statusCode;
            JsonBody = "{\"error\":\"" + message + "\"}";
        }

        public int StatusCode { get; }
        public string JsonBody { get; }
    }
}
