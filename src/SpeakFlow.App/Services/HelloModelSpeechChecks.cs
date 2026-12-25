using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpeakFlow.Services;

internal static class HelloModelSpeechChecks
{
    internal static async Task RunAsync()
    {
        foreach (string bad in new[] { "https://example.com/v1", "http://127.0.0.1:8080/v1?x=1", "http://user@127.0.0.1:8080/v1", "http://127.0.0.1:8080/v1/other" })
        {
            try { HelloModelSpeechClient.ValidateEndpoint(bad); }
            catch (ArgumentException) { continue; }
            throw new Exception("Unsafe endpoint accepted.");
        }
        if (HelloModelSpeechClient.DetectLanguage("Hello, how are you?", "zh-CN") != "en" ||
            HelloModelSpeechClient.DetectLanguage("HelloModel 本地语音测试", "zh-CN") != "zh")
            throw new Exception("Mixed/English language routing failed.");
        foreach (string valid in new[] { "http://192.168.1.2:8080/v1", "http://100.85.106.32:8080/v1", "http://desktop-vd6nut8.tailb4780d.ts.net:8080/v1", "https://example.tail.ts.net/v1", "http://localhost:8080/v1" })
            HelloModelSpeechClient.ValidateEndpoint(valid);
        if (HelloModelSpeechClient.IsPrivate(IPAddress.Parse("8.8.8.8")) ||
            !HelloModelSpeechClient.IsPrivate(IPAddress.Parse("100.85.106.32")))
            throw new Exception("Private network enforcement failed.");
        try { _ = new HelloModelSpeechClient("http://192.168.1.2:8080/v1"); throw new Exception("Unauthenticated remote connection accepted."); }
        catch (ArgumentException) { }
        using var handler = new FixtureHandler();
        using var http = new HttpClient(handler);
        var client = new HelloModelSpeechClient("http://127.0.0.1:8080/v1", "fixture-only", http);
        var voices = await client.ListVoicesAsync(null, CancellationToken.None);
        if (voices.Count != 2 || voices[0].ModelId != "tts-demo" || !voices[0].IsDefault || voices[1].Culture != "en-US")
            throw new Exception("Voice discovery or metadata failed.");
        if (voices.Any(v => v.Engine != HelloModelSpeechClient.Engine || SpeechService.ExtensionFor(v) != ".wav"))
            throw new Exception("Voice routing or export format failed.");
        if ((await client.ListVoicesAsync("tts-demo", CancellationToken.None)).Count != 2 || handler.ModelQueries != 1)
            throw new Exception("Explicit model discovery failed.");
        byte[] audio = await client.SynthesizeAsync("Synthetic verification only.", voices[1], CancellationToken.None);
        if (audio.Length != 44 || handler.SpeechCalls != 1) throw new Exception("WAV response failed.");
        handler.InvalidAudio = true;
        try { await client.SynthesizeAsync("Invalid fixture", voices[1], CancellationToken.None); throw new Exception("Invalid WAV accepted."); }
        catch (InvalidDataException) { }
        handler.InvalidAudio = false;
        handler.Unauthorized = true;
        try { await client.ListVoicesAsync(null, CancellationToken.None); throw new Exception("Unauthorized response accepted."); }
        catch (InvalidOperationException e) when (e.Message.Contains("key", StringComparison.OrdinalIgnoreCase)) { }
        handler.Unauthorized = false;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try { await client.SynthesizeAsync("Canceled fixture", voices[1], canceled.Token); throw new Exception("Cancellation ignored."); }
        catch (OperationCanceledException) { }
    }

    internal static async Task<object> RunLiveAsync(string root, string key)
    {
        var client = new HelloModelSpeechClient(Environment.GetEnvironmentVariable("SPEAKFLOW_TEST_ENDPOINT") ?? HelloModelSpeechClient.DefaultEndpoint, key);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var voices = await client.ListVoicesAsync(null, timeout.Token);
        var voice = voices.FirstOrDefault(v => v.IsDefault && v.ModelId == "Qwen3-TTS-12Hz-1.7B-Base")
            ?? throw new Exception("Qwen3-TTS default voice not found.");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var zh = await client.SynthesizeAsync("欢迎使用 SpeakFlow。", voice, timeout.Token);
        long zhMs = elapsed.ElapsedMilliseconds;
        elapsed.Restart();
        var en = await client.SynthesizeAsync("Hello. Welcome to SpeakFlow.", voice, timeout.Token);
        long enMs = elapsed.ElapsedMilliseconds;
        if (zh.Length <= 44 || en.Length <= 44) throw new Exception("Empty WAV.");
        await File.WriteAllBytesAsync(Path.Combine(root, "hellomodel-zh.wav"), zh, timeout.Token);
        await File.WriteAllBytesAsync(Path.Combine(root, "hellomodel-en.wav"), en, timeout.Token);
        return new { voiceCount = voices.Count, model = voice.ModelId, voice = voice.Id, zhBytes = zh.Length, enBytes = en.Length, zhMs, enMs };
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        public int ModelQueries, SpeechCalls;
        public bool InvalidAudio, Unauthorized;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.RequestUri!.Host != "127.0.0.1" || request.Headers.Authorization?.Parameter != "fixture-only")
                throw new Exception("Unexpected endpoint or missing auth.");
            if (Unauthorized) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (request.RequestUri.AbsolutePath == "/v1/models")
            {
                ModelQueries++;
                return Json("""{"data":[{"id":"chat-demo","type":"chat"},{"id":"tts-demo","type":"tts"}]}""");
            }
            if (request.RequestUri.AbsolutePath == "/v1/audio/voices" && request.RequestUri.Query == "?model=tts-demo")
                return Json("""{"model":"tts-demo","defaultVoiceId":"zh-voice","voices":[{"Id":"zh-voice","DisplayName":"中文","Language":"zh-CN","Gender":"female"},{"id":"en-voice","displayName":"English","language":"en-US","gender":"male"}]}""");
            if (request.RequestUri.AbsolutePath == "/v1/audio/speech" && request.Method == HttpMethod.Post)
            {
                SpeechCalls++;
                using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                var body = doc.RootElement;
                if (body.GetProperty("model").GetString() != "tts-demo" || body.GetProperty("voice").GetString() != "en-voice" ||
                    body.GetProperty("response_format").GetString() != "wav" || request.Headers.Accept.First().MediaType != "audio/wav")
                    throw new Exception("Speech API request contract failed.");
                byte[] wave = new byte[44];
                Encoding.ASCII.GetBytes("RIFF").CopyTo(wave, 0);
                Encoding.ASCII.GetBytes("WAVE").CopyTo(wave, 8);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(InvalidAudio ? new byte[4] : wave) };
            }
            throw new Exception("Unexpected API request.");
        }
        private static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
    }
}
