using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.SpeechSynthesis;

namespace SpeakFlow.Services;

/// <summary>Generates audio in memory. Playback and file ownership belong to the caller.</summary>
public sealed class SpeechService : IDisposable
{
    private readonly object _lifetimeLock = new();
    private readonly CancellationTokenSource _shutdown = new();
    private bool _disposed;
    private string? _warning;
    private HelloModelSpeechClient? _helloModel;
    public void ConfigureHelloModel(string endpoint, string? key) => _helloModel = new HelloModelSpeechClient(endpoint, key);
    public async Task<IReadOnlyList<VoiceInfo>> GetHelloModelVoicesAsync(string? modelId, CancellationToken token = default)
    {
        using var lifetime = LinkLifetime(token);
        return await (_helloModel ?? throw new InvalidOperationException("HelloModel is not configured."))
            .ListVoicesAsync(modelId, lifetime.Token).ConfigureAwait(false);
    }

    /// <summary>Engine availability warnings from the latest completed enumeration, or null.</summary>
    public string? Warning
    {
        get { lock (_lifetimeLock) return _warning; }
    }

    public async Task<IReadOnlyList<VoiceInfo>> GetVoicesAsync(CancellationToken token = default)
    {
        using var lifetime = LinkLifetime(token);
        var cancellation = lifetime.Token;
        var voices = new List<VoiceInfo>();
        var warnings = new List<string>();
        cancellation.ThrowIfCancellationRequested();
        try
        {
            voices.AddRange(await RunStaAsync(() => EnumerateSapi(cancellation), cancellation).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            warnings.Add($"Windows SAPI 语音枚举失败（0x{exception.HResult:X8}）：{exception.Message}");
        }
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var oneCore = await Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                return SpeechSynthesizer.AllVoices.Select(voice => new VoiceInfo(
                    $"OneCore|{voice.Id}", voice.DisplayName, "OneCore", voice.Language,
                    voice.Gender.ToString(), voice.Id)).ToArray();
            }, cancellation).ConfigureAwait(false);
            voices.AddRange(oneCore);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            warnings.Add($"Windows OneCore 语音枚举失败（0x{exception.HResult:X8}）：{exception.Message}");
        }
        voices.AddRange(EdgeSpeechClient.Voices);
        cancellation.ThrowIfCancellationRequested();
        var result = Array.AsReadOnly(voices.OrderBy(voice => voice.Culture, StringComparer.OrdinalIgnoreCase)
            .ThenBy(voice => voice.Engine, StringComparer.OrdinalIgnoreCase)
            .ThenBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase).ToArray());
        lock (_lifetimeLock)
            _warning = warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
        return result;
    }

    public async Task<byte[]> SynthesizeAsync(string text, VoiceInfo voice, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(voice);
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("请输入需要朗读的文本。", nameof(text));

        using var lifetime = LinkLifetime(token);
        var cancellation = lifetime.Token;
        cancellation.ThrowIfCancellationRequested();
        var audio = voice.Engine switch
        {
            "SAPI" => await RunStaAsync(() => SynthesizeSapi(text, voice, cancellation), cancellation).ConfigureAwait(false),
            "OneCore" => await Task.Run(() => SynthesizeOneCoreAsync(text, voice, cancellation), cancellation).ConfigureAwait(false),
            "Edge" => await EdgeSpeechClient.SynthesizeAsync(text, voice, cancellation).ConfigureAwait(false),
            HelloModelSpeechClient.Engine => await (_helloModel ?? throw new InvalidOperationException("HelloModel is not configured.")).SynthesizeAsync(text, voice, cancellation).ConfigureAwait(false),
            _ => throw new NotSupportedException($"不支持的语音引擎：{voice.Engine}")
        };
        cancellation.ThrowIfCancellationRequested();
        return audio;
    }

    public static string ExtensionFor(VoiceInfo voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        return voice.Engine switch
        {
            "Edge" => ".mp3",
            "SAPI" or "OneCore" or HelloModelSpeechClient.Engine => ".wav",
            _ => throw new NotSupportedException($"不支持的语音引擎：{voice.Engine}")
        };
    }

    private CancellationTokenSource LinkLifetime(CancellationToken token)
    {
        lock (_lifetimeLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return CancellationTokenSource.CreateLinkedTokenSource(token, _shutdown.Token);
        }
    }

    public void Dispose()
    {
        lock (_lifetimeLock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        // Each operation owns its native objects and releases them on its worker.
        // Never block the UI waiting for a speech engine to shut down.
        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    private static Task<T> RunStaAsync<T>(Func<T> work, CancellationToken token)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var result = work();
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(result);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                completion.TrySetCanceled(token);
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }) { IsBackground = true, Name = "SpeakFlow SAPI" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static List<VoiceInfo> EnumerateSapi(CancellationToken token)
    {
        object? speaker = null;
        object? collection = null;
        try
        {
            speaker = CreateCom("SAPI.SpVoice");
            collection = ((dynamic)speaker).GetVoices();
            var voices = new List<VoiceInfo>();
            var count = (int)((dynamic)collection).Count;
            for (var index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                object item = ((dynamic)collection).Item(index);
                try
                {
                    // The Name attribute, unlike GetDescription(), matches legacy System.Speech names.
                    string name = ((dynamic)item).GetAttribute("Name");
                    string language = ((dynamic)item).GetAttribute("Language");
                    string gender = ((dynamic)item).GetAttribute("Gender");
                    var lcid = int.Parse(language.Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    var culture = CultureInfo.GetCultureInfo(lcid).Name;
                    voices.Add(new VoiceInfo($"SAPI|{name}", name, "SAPI", culture, gender, name));
                }
                finally { ReleaseCom(item); }
            }
            return voices;
        }
        finally
        {
            ReleaseCom(collection);
            ReleaseCom(speaker);
        }
    }

    private static byte[] SynthesizeSapi(string text, VoiceInfo voice, CancellationToken token)
    {
        object? speaker = null;
        object? collection = null;
        object? selected = null;
        object? stream = null;
        object? format = null;
        try
        {
            speaker = CreateCom("SAPI.SpVoice");
            collection = ((dynamic)speaker).GetVoices();
            var count = (int)((dynamic)collection).Count;
            for (var index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                object item = ((dynamic)collection).Item(index);
                var keep = false;
                try
                {
                    if (string.Equals((string)((dynamic)item).GetAttribute("Name"), voice.Name, StringComparison.Ordinal))
                    {
                        selected = item;
                        keep = true;
                        break;
                    }
                }
                finally { if (!keep) ReleaseCom(item); }
            }
            if (selected is null)
                throw new InvalidOperationException($"当前 SAPI 语音不存在：{voice.Name}");

            stream = CreateCom("SAPI.SpMemoryStream");
            format = ((dynamic)stream).Format;
            ((dynamic)format).Type = 22; // SAFT22kHz16BitMono: PCM, 22050 Hz, 16-bit, mono.
            ((dynamic)stream).Format = format;
            ((dynamic)speaker).Voice = selected;
            ((dynamic)speaker).AllowAudioOutputFormatChangesOnNextSet = false;
            ((dynamic)speaker).AudioOutputStream = stream;
            token.ThrowIfCancellationRequested();
            ((dynamic)speaker).Speak(text, 1 | 16); // SVSFlagsAsync | SVSFIsNotXML
            try
            {
                while (!(bool)((dynamic)speaker).WaitUntilDone(25))
                    token.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Purge on the creating STA, never from a cancellation callback on another thread.
                ((dynamic)speaker).Speak(string.Empty, 1 | 2 | 16);
                throw;
            }

            object status = ((dynamic)speaker).Status;
            try
            {
                // WaitUntilDone can finish after an asynchronous engine failure.
                Marshal.ThrowExceptionForHR((int)((dynamic)status).LastHResult);
            }
            finally { ReleaseCom(status); }
            var pcm = (byte[])((dynamic)stream).GetData();
            if (pcm.Length == 0 || pcm.Length % 2 != 0)
                throw new InvalidDataException("SAPI 没有返回完整的 PCM 音频。");
            return WrapPcmWave(pcm);
        }
        finally
        {
            // Release the voice first so that it relinquishes the output stream and voice token.
            ReleaseCom(speaker);
            ReleaseCom(format);
            ReleaseCom(stream);
            ReleaseCom(selected);
            ReleaseCom(collection);
        }
    }

    private static byte[] WrapPcmWave(byte[] pcm)
    {
        using var output = new MemoryStream(checked(pcm.Length + 44));
        using var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(checked(pcm.Length + 36));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write(22050);
        writer.Write(44100);
        writer.Write((ushort)2);
        writer.Write((ushort)16);
        writer.Write("data"u8);
        writer.Write(pcm.Length);
        writer.Write(pcm);
        return output.ToArray();
    }

    private static async Task<byte[]> SynthesizeOneCoreAsync(string text, VoiceInfo voice, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var synthesizer = new SpeechSynthesizer();
        synthesizer.Voice = SpeechSynthesizer.AllVoices.FirstOrDefault(item => item.Id == voice.Id)
            ?? throw new InvalidOperationException($"当前 OneCore 语音不存在：{voice.Name}");
        using var stream = await synthesizer.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false);
        using var input = stream.AsStreamForRead();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var audio = output.ToArray();
        if (audio.Length <= 44 || !audio.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            || !audio.AsSpan(8, 4).SequenceEqual("WAVE"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(audio.AsSpan(4, 4)) != audio.Length - 8)
            throw new InvalidDataException("OneCore 没有返回有效的 WAV 音频。");
        return audio;
    }

    private static object CreateCom(string progId) => Activator.CreateInstance(
        Type.GetTypeFromProgID(progId, throwOnError: true)!)
        ?? throw new InvalidOperationException($"无法创建 Windows 语音组件：{progId}");

    private static void ReleaseCom(object? instance)
    {
        if (instance is not null && Marshal.IsComObject(instance))
            Marshal.FinalReleaseComObject(instance);
    }
}
