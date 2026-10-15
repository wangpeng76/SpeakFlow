using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace SpeakFlow.Services;

internal static class EdgeSpeechClient
{
    // Keep the client identity values in sync as a set for the Edge speech protocol.
    internal const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    internal const string SecMsGecVersion = "1-143.0.3650.75";
    internal const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";
    private const string Origin = "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold";
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0";
    private const int MaxMessageBytes = 1024 * 1024;
    private const int MaxAudioBytes = 64 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static IReadOnlyList<VoiceInfo> Voices { get; } = Array.AsReadOnly(new[]
    {
        EdgeVoice("zh-CN-XiaoxiaoNeural", "zh-CN", "Female"),
        EdgeVoice("zh-CN-XiaoyiNeural", "zh-CN", "Female"),
        EdgeVoice("zh-CN-YunjianNeural", "zh-CN", "Male"),
        EdgeVoice("zh-CN-YunxiNeural", "zh-CN", "Male"),
        EdgeVoice("zh-CN-YunxiaNeural", "zh-CN", "Male"),
        EdgeVoice("zh-CN-YunyangNeural", "zh-CN", "Male"),
        EdgeVoice("zh-CN-liaoning-XiaobeiNeural", "zh-CN-liaoning", "Female"),
        EdgeVoice("zh-CN-shaanxi-XiaoniNeural", "zh-CN-shaanxi", "Female"),
        EdgeVoice("zh-HK-HiuGaaiNeural", "zh-HK", "Female"),
        EdgeVoice("zh-HK-HiuMaanNeural", "zh-HK", "Female"),
        EdgeVoice("zh-HK-WanLungNeural", "zh-HK", "Male"),
        EdgeVoice("zh-TW-HsiaoChenNeural", "zh-TW", "Female"),
        EdgeVoice("zh-TW-HsiaoYuNeural", "zh-TW", "Female"),
        EdgeVoice("zh-TW-YunJheNeural", "zh-TW", "Male"),
        EdgeVoice("en-US-AriaNeural", "en-US", "Female"),
        EdgeVoice("en-US-JennyNeural", "en-US", "Female"),
        EdgeVoice("en-US-GuyNeural", "en-US", "Male"),
        EdgeVoice("en-US-DavisNeural", "en-US", "Male"),
        EdgeVoice("en-US-JaneNeural", "en-US", "Female"),
        EdgeVoice("en-US-JasonNeural", "en-US", "Male"),
        EdgeVoice("en-US-NancyNeural", "en-US", "Female"),
        EdgeVoice("en-GB-SoniaNeural", "en-GB", "Female"),
        EdgeVoice("en-GB-RyanNeural", "en-GB", "Male")
    });

    private static VoiceInfo EdgeVoice(string id, string culture, string gender) =>
        new($"Edge|{id}", id, "Edge", culture, gender, id);

    internal static async Task<byte[]> SynthesizeAsync(string text, VoiceInfo voice, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var requestId = Guid.NewGuid().ToString("N");
        var timestamp = DateTimeOffset.UtcNow;
        var ssmlMessage = CreateSsmlMessage(text, voice, requestId, timestamp);
        // The service has a 64 KiB SSML message limit. Reject oversized input instead of truncating it.
        if (StrictUtf8.GetByteCount(ssmlMessage) > 64 * 1024)
            throw new ArgumentException("文本超出 Edge 单次语音请求的大小限制，请分段朗读。", nameof(text));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        ClientWebSocket? socket = null;

        try
        {
            socket = await ConnectAsync(requestId, timeout.Token).ConfigureAwait(false);

            var config = "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\""
                + OutputFormat + "\"}}}}";
            await SendAsync(socket, $"X-Timestamp:{FormatTimestamp(timestamp)}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n{config}", timeout.Token).ConfigureAwait(false);
            await SendAsync(socket, ssmlMessage, timeout.Token).ConfigureAwait(false);

            using var audio = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var (type, payload) = await ReceiveMessageAsync(socket, buffer, timeout.Token).ConfigureAwait(false);
                if (type == WebSocketMessageType.Close)
                    throw new InvalidDataException("Edge 连接在 turn.end 之前关闭，未返回完整音频。请重试。");
                if (type == WebSocketMessageType.Binary)
                {
                    var (offset, count) = GetAudioPayloadRange(payload, requestId);
                    if (audio.Length + count > MaxAudioBytes)
                        throw new InvalidDataException("Edge 返回的音频超出大小限制。");
                    audio.Write(payload, offset, count);
                }
                else if (IsTurnEnd(payload, requestId))
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (audio.Length == 0)
                        throw new InvalidDataException("Edge 在线语音没有返回音频。");
                    return audio.ToArray();
                }
            }
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Edge 在线语音生成超时，请缩短文本或检查网络后重试。", exception);
        }
        finally
        {
            // Disposal aborts pending network I/O; do not await an unbounded close handshake.
            socket?.Abort();
            socket?.Dispose();
        }
    }

    private static async Task<ClientWebSocket> ConnectAsync(string requestId, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            var socket = new ClientWebSocket();
            socket.Options.CollectHttpResponseDetails = true;
            socket.Options.SetRequestHeader("Origin", Origin);
            socket.Options.SetRequestHeader("User-Agent", UserAgent);
            socket.Options.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
            socket.Options.SetRequestHeader("Pragma", "no-cache");
            socket.Options.SetRequestHeader("Cache-Control", "no-cache");
            var muid = Guid.NewGuid().ToString("N").ToUpperInvariant();
            socket.Options.SetRequestHeader("Cookie", $"muid={muid};");
            var uri = new Uri("wss://api.msedgeservices.com/tts/cognitiveservices/websocket/v1"
                + $"?Ocp-Apim-Subscription-Key={TrustedClientToken}&ConnectionId={requestId}"
                + $"&Sec-MS-GEC={CreateSecMsGec(DateTimeOffset.UtcNow)}&Sec-MS-GEC-Version={SecMsGecVersion}");

            try
            {
                using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    connectTimeout.CancelAfter(TimeSpan.FromSeconds(20));
                    try { await socket.ConnectAsync(uri, connectTimeout.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
                    {
                        throw new TimeoutException("连接 Edge 在线语音服务超时。", exception);
                    }
                }

                return socket;
            }
            catch (WebSocketException exception) when (socket.HttpStatusCode == HttpStatusCode.TooManyRequests)
            {
                var delay = GetRetryDelay(null, attempt, DateTimeOffset.UtcNow);
                if (socket.HttpResponseHeaders?.TryGetValue("Retry-After", out var values) == true)
                {
                    foreach (var value in values)
                    {
                        delay = GetRetryDelay(value, attempt, DateTimeOffset.UtcNow);
                        break;
                    }
                }
                socket.Dispose();
                if (attempt >= 2 || delay > TimeSpan.FromSeconds(30))
                    throw new InvalidOperationException("Edge 在线语音服务暂时限流（HTTP 429），请稍后重试。", exception);
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    internal static TimeSpan GetRetryDelay(string? retryAfter, int attempt, DateTimeOffset timestamp)
    {
        if (int.TryParse(retryAfter, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
            return TimeSpan.FromSeconds(seconds);
        if (DateTimeOffset.TryParse(retryAfter, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date > timestamp ? date - timestamp : TimeSpan.Zero;
        return TimeSpan.FromSeconds(2 * (attempt + 1));
    }

    internal static string CreateSecMsGec(DateTimeOffset timestamp)
    {
        var seconds = timestamp.ToUnixTimeSeconds() + 11644473600L;
        seconds -= seconds % 300;
        var ticks = checked(seconds * 10000000L);
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(
            ticks.ToString(CultureInfo.InvariantCulture) + TrustedClientToken)));
    }

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.UtcDateTime.ToString("ddd MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture)
        + " GMT+0000 (Coordinated Universal Time)";

    internal static string CreateSsmlMessage(string text, VoiceInfo voice, string requestId, DateTimeOffset timestamp)
    {
        XmlConvert.VerifyXmlChars(text);
        var ssml = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis'"
            + $" xml:lang='{SecurityElement.Escape(voice.Culture)}'><voice name='{SecurityElement.Escape(voice.Id)}'>"
            + $"{SecurityElement.Escape(text)}</voice></speak>";
        return $"X-RequestId:{requestId}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:{FormatTimestamp(timestamp)}Z\r\nPath:ssml\r\n\r\n{ssml}";
    }

    private static Task SendAsync(ClientWebSocket socket, string message, CancellationToken token) =>
        socket.SendAsync(new ArraySegment<byte>(StrictUtf8.GetBytes(message)), WebSocketMessageType.Text, true, token);

    private static async Task<(WebSocketMessageType Type, byte[] Payload)> ReceiveMessageAsync(
        ClientWebSocket socket, byte[] buffer, CancellationToken token)
    {
        using var message = new MemoryStream();
        WebSocketMessageType? type = null;
        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                return (WebSocketMessageType.Close, Array.Empty<byte>());
            if (type is not null && type != result.MessageType)
                throw new InvalidDataException("Edge WebSocket 分片类型不一致。");
            type = result.MessageType;
            if (message.Length + result.Count > MaxMessageBytes)
                throw new InvalidDataException("Edge WebSocket 消息超出大小限制。");
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
                return (type.Value, message.ToArray());
        }
    }

    // Pure protocol helpers are shared by production parsing and offline regression checks.
    internal static (int Offset, int Count) GetAudioPayloadRange(byte[] message, string? requestId = null)
    {
        if (message.Length < 2)
            throw new InvalidDataException("Edge 音频帧缺少二进制头长度。");
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(message);
        if (headerLength == 0 || headerLength > message.Length - 2)
            throw new InvalidDataException("Edge 音频帧头长度无效。");
        var headers = ParseHeaders(StrictUtf8.GetString(message, 2, headerLength), requestId);
        if (headers["Path"] != "audio")
            throw new InvalidDataException("Edge 二进制消息不是音频帧。");
        var offset = headerLength + 2;
        var count = message.Length - offset;
        headers.TryGetValue("Content-Type", out var contentType);
        if (count > 0 && !string.Equals(contentType, "audio/mpeg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Edge 音频格式不是预期的 MP3。");
        if (count == 0 && !string.IsNullOrEmpty(contentType)
            && !string.Equals(contentType, "audio/mpeg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Edge 音频结束帧格式无效。");
        return (offset, count);
    }

    internal static bool IsTurnEnd(byte[] message, string? requestId = null)
    {
        var text = StrictUtf8.GetString(message);
        var boundary = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (boundary < 0)
            throw new InvalidDataException("Edge 文本消息缺少头部结束标记。");
        var headers = ParseHeaders(text[..boundary], requestId);
        var body = text[(boundary + 4)..];
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Edge 返回了无效的响应内容。");
            if (root.TryGetProperty("error", out _) || root.TryGetProperty("Error", out _))
                throw new InvalidDataException("Edge 服务返回了错误，语音生成失败。");
        }
        return headers["Path"] switch
        {
            "turn.end" => true,
            "turn.start" or "response" or "audio.metadata" => false,
            _ => throw new InvalidDataException("Edge 返回了未知或错误的消息类型。")
        };
    }

    private static Dictionary<string, string> ParseHeaders(string text, string? requestId)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || line.Contains('\0') || line.Contains('\n') || line.Contains('\r')
                || !headers.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim()))
                throw new InvalidDataException("Edge 消息头无效或重复。");
        }
        if (!headers.TryGetValue("Path", out var path) || path.Length == 0)
            throw new InvalidDataException("Edge 消息缺少 Path。");
        if (requestId is not null && headers.TryGetValue("X-RequestId", out var actualId)
            && !string.Equals(requestId, actualId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Edge 返回的请求标识不匹配。");
        if (headers.ContainsKey("X-ErrorDetails") || headers.ContainsKey("X-ErrorCode")
            || (headers.TryGetValue("X-StatusCode", out var status) && status != "200"))
            throw new InvalidDataException("Edge 服务返回了错误状态，语音生成失败。");
        return headers;
    }

    /// <summary>Deterministic, offline checks; throws on regression and never contacts the service.</summary>
    internal static void ValidateProtocol()
    {
        static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException("Edge protocol regression check failed.");
        }
        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Edge protocol accepted an invalid message.");
        }
        static byte[] Frame(string header, byte[] audio)
        {
            var bytes = StrictUtf8.GetBytes(header);
            var frame = new byte[2 + bytes.Length + audio.Length];
            BinaryPrimitives.WriteUInt16BigEndian(frame, checked((ushort)bytes.Length));
            bytes.CopyTo(frame, 2);
            audio.CopyTo(frame, 2 + bytes.Length);
            return frame;
        }

        var payload = new byte[] { 0xff, 0xf3, 0x44, 0x00, 13, 10, 13, 10 };
        var frame = Frame("X-RequestId:test\r\nContent-Type:audio/mpeg\r\nPath:audio\r\n", payload);
        var range = GetAudioPayloadRange(frame, "test");
        Require(frame.AsSpan(range.Offset, range.Count).SequenceEqual(payload));
        var longHeader = Frame("X-Padding:" + new string('x', 300) + "\r\nContent-Type:audio/mpeg\r\nPath:audio\r\n", payload);
        Require(GetAudioPayloadRange(longHeader).Count == payload.Length);
        Require(GetAudioPayloadRange(Frame("Path:audio\r\n", Array.Empty<byte>())).Count == 0);
        Reject(() => GetAudioPayloadRange(Array.Empty<byte>()));
        Reject(() => GetAudioPayloadRange(new byte[] { 0, 20, 1 }));
        Reject(() => GetAudioPayloadRange(Frame("Path:audio.bad\r\n", payload)));
        Reject(() => GetAudioPayloadRange(Frame("Path:audio\r\nContent-Type:text/plain\r\n", payload)));
        Reject(() => GetAudioPayloadRange(Frame("Path:audio\r\nPath:audio\r\n", payload)));
        Reject(() => GetAudioPayloadRange(frame, "different"));
        Require(IsTurnEnd(StrictUtf8.GetBytes("X-RequestId:test\r\nPath:turn.end\r\n\r\n"), "test"));
        Require(!IsTurnEnd(StrictUtf8.GetBytes("Path:response\r\n\r\n{\"value\":\"Path:turn.end\"}")));
        Reject(() => IsTurnEnd(StrictUtf8.GetBytes("Path:turn.end.invalid\r\n\r\n")));
        Reject(() => IsTurnEnd(StrictUtf8.GetBytes("Path:turn.end\r\nX-StatusCode:500\r\n\r\n")));
        Reject(() => IsTurnEnd(StrictUtf8.GetBytes("Path:response\r\n\r\n{\"error\":{}}")));
        Reject(() => IsTurnEnd(StrictUtf8.GetBytes("Path:turn.end")));
        Require(Voices.Count == 23);
        Require(Voices[0].Name == "zh-CN-XiaoxiaoNeural");
        Require(Voices[0].DisplayName == "Microsoft Xiaoxiao Neural (zh-CN, Edge在线)");
        Require(Voices[0].Key == "Edge|zh-CN-XiaoxiaoNeural" && Voices[0].Id == "zh-CN-XiaoxiaoNeural");
        Require(Voices[6].Name == "zh-CN-liaoning-XiaobeiNeural");
        Require(Voices[6].DisplayName == "Microsoft Xiaobei Neural (zh-CN-liaoning, Edge在线)");
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(0);
        Require(GetRetryDelay("0", 0, timestamp) == TimeSpan.Zero);
        Require(GetRetryDelay("5", 0, timestamp) == TimeSpan.FromSeconds(5));
        Require(GetRetryDelay("Thu, 01 Jan 1970 00:00:10 GMT", 0, timestamp) == TimeSpan.FromSeconds(10));
        Require(GetRetryDelay("invalid", 0, timestamp) == TimeSpan.FromSeconds(2));
        Require(GetRetryDelay(null, 1, timestamp) == TimeSpan.FromSeconds(4));
        Require(GetRetryDelay("-1", 0, timestamp) == TimeSpan.FromSeconds(2));
        Require(CreateSecMsGec(timestamp) == Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(
            "116444736000000000" + TrustedClientToken))));
        Require(CreateSecMsGec(timestamp) == CreateSecMsGec(timestamp.AddSeconds(299)));
        Require(CreateSecMsGec(timestamp) != CreateSecMsGec(timestamp.AddSeconds(300)));
        var ssml = CreateSsmlMessage("<&'\"测试", Voices[0], "test", timestamp);
        var xml = new XmlDocument { XmlResolver = null };
        xml.LoadXml(ssml[(ssml.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
        Require(xml.DocumentElement!.InnerText == "<&'\"测试");
    }
}
