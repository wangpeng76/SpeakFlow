using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpeakFlow.Services;

/// <summary>Loopback-only HelloModel client; never falls back to an online voice.</summary>
internal sealed class HelloModelSpeechClient
{
    internal const string Engine = "HelloModel";
    internal const string DefaultEndpoint = "http://127.0.0.1:8080/v1";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient _http;
    private readonly Uri _root;
    private readonly string? _key;

    public HelloModelSpeechClient(string endpoint, string? key = null, HttpClient? http = null)
    {
        _root = ValidateEndpoint(endpoint);
        _key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        _http = http ?? Http;
    }

    internal static Uri ValidateEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || !IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) || !IPAddress.IsLoopback(ip) ||
            uri.AbsolutePath != "/v1/" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Enter a local HelloModel URL, e.g. http://127.0.0.1:8080/v1.");
        return uri;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, string accept)
    {
        var request = new HttpRequestMessage(method, new Uri(_root, path));
        request.Headers.Accept.ParseAdd(accept);
        if (_key != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        return request;
    }

    private static void Check(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("HelloModel: API key required or rejected. Check the local API settings.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"HelloModel: HTTP {(int)response.StatusCode}. Open HelloModel and check that the selected TTS model is loaded.");
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken token)
    {
        using var request = Request(HttpMethod.Get, path, "application/json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        Check(response);
        if (response.Content.Headers.ContentLength > 2_097_152) throw new InvalidDataException("HelloModel voice response too large.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        await CopyBounded(stream, data, 2_097_152, token).ConfigureAwait(false);
        return JsonDocument.Parse(data.ToArray());
    }

    public async Task<IReadOnlyList<VoiceInfo>> ListVoicesAsync(string? modelId, CancellationToken token)
    {
        using var time = CancellationTokenSource.CreateLinkedTokenSource(token);
        time.CancelAfter(TimeSpan.FromSeconds(6));
        var ct = time.Token;
        try
        {
            var ids = new List<string>();
            if (!string.IsNullOrWhiteSpace(modelId)) ids.Add(modelId.Trim());
            else
            {
                using var models = await GetJsonAsync("models", ct).ConfigureAwait(false);
                foreach (var entry in models.RootElement.GetProperty("data").EnumerateArray())
                    if (Text(entry, "type") == "tts" && Text(entry, "id") is string id && id.Length > 0)
                        ids.Add(id);
            }
            var result = new List<VoiceInfo>();
            foreach (var id in ids.Distinct(StringComparer.Ordinal))
            {
                using var doc = await GetJsonAsync("audio/voices?model=" + Uri.EscapeDataString(id), ct).ConfigureAwait(false);
                var root = doc.RootElement;
                string model = Text(root, "model") ?? id;
                foreach (var v in root.GetProperty("voices").EnumerateArray())
                {
                    string? voice = Text(v, "id");
                    if (string.IsNullOrWhiteSpace(voice)) continue;
                    result.Add(new VoiceInfo(Engine + "|" + Uri.EscapeDataString(model) + "|" + Uri.EscapeDataString(voice),
                        Text(v, "displayName") ?? voice, Engine, Text(v, "language") ?? "", Text(v, "gender") ?? "", voice)
                        { ModelId = model, IsDefault = voice == Text(root, "defaultVoiceId") });
                }
            }
            return result;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("HelloModel did not respond. Check the local API and refresh voices.");
        }
    }

    public async Task<byte[]> SynthesizeAsync(string text, VoiceInfo voice, CancellationToken token)
    {
        if (voice.Engine != Engine || string.IsNullOrWhiteSpace(voice.ModelId))
            throw new ArgumentException("A HelloModel model and voice are required.");
        using var time = CancellationTokenSource.CreateLinkedTokenSource(token);
        time.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = time.Token;
        using var request = Request(HttpMethod.Post, "audio/speech", "audio/wav");
        request.Content = new StringContent(JsonSerializer.Serialize(new { model = voice.ModelId, input = text, voice = voice.Id, lang = DetectLanguage(text, voice.Culture), response_format = "wav" }), Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            Check(response);
            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var data = new MemoryStream();
            await CopyBounded(stream, data, 128 * 1024 * 1024, ct).ConfigureAwait(false);
            var audio = data.ToArray();
            if (audio.Length < 44 || !audio.AsSpan(0,4).SequenceEqual("RIFF"u8) || !audio.AsSpan(8,4).SequenceEqual("WAVE"u8))
                throw new InvalidDataException("HelloModel did not return a WAV audio file.");
            return audio;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("HelloModel speech generation timed out.");
        }
    }

    // For mixed Chinese/English text, keep Chinese; English-only articles should not be
    // forced into a Chinese pronunciation mode simply because the reference voice is Chinese.
    internal static string DetectLanguage(string text, string referenceCulture)
    {
        if (text.Any(c => c is >= '\u3040' and <= '\u30ff')) return "ja";
        if (text.Any(c => c is >= '\uac00' and <= '\ud7af')) return "ko";
        if (text.Any(c => c is >= '\u4e00' and <= '\u9fff')) return "zh";
        if (text.Any(c => c is >= '\u0400' and <= '\u04ff')) return "ru";
        string language = referenceCulture.Split('-')[0].ToLowerInvariant();
        if (text.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z') && language is "zh" or "ja" or "ko" or "ru" or "") return "en";
        return string.IsNullOrWhiteSpace(language) ? "en" : language;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is var prop && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null
            : null;

    private static async Task CopyBounded(Stream source, Stream target, int max, CancellationToken token)
    {
        var buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (target.Length + count > max) throw new InvalidDataException("HelloModel response exceeds the size limit.");
            await target.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
    }
}
