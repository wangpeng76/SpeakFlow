using System;
using System.Linq;
using System.Windows.Threading;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace SpeakFlow.Services;

/// <summary>UI-thread-owned playback; native callbacks are marshalled to that thread.</summary>
internal sealed class WindowsAudioPlayer : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private MediaPlayer? _native;
    private MediaSource? _source;
    private double _speed = 1.0;
    private bool _disposed;

    internal event EventHandler? Opened;
    internal event EventHandler? Ended;
    internal event Action<Exception>? Failed;
    internal Uri? Source { get; private set; }
    internal TimeSpan Position => _native?.PlaybackSession.Position ?? TimeSpan.Zero;
    internal TimeSpan NaturalDuration => _native?.PlaybackSession.NaturalDuration ?? TimeSpan.Zero;

    internal double Speed
    {
        get => _speed;
        set
        {
            _dispatcher.VerifyAccess();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!AppSettings.PlaybackSpeeds.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_native != null) _native.PlaybackSession.PlaybackRate = value;
            _speed = value;
        }
    }

    internal void Open(Uri file)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!file.IsAbsoluteUri || !file.IsFile) throw new ArgumentException("Playback requires a local audio file.", nameof(file));
        Close();
        try
        {
            // A fresh session also isolates delayed events from stopped/completed playback.
            _native = new MediaPlayer { AutoPlay = false };
            _native.CommandManager.IsEnabled = false;
            _native.MediaOpened += OnOpened;
            _native.MediaEnded += OnEnded;
            _native.MediaFailed += OnFailed;
            _source = MediaSource.CreateFromUri(file);
            Source = file;
            _native.Source = _source;
            _native.PlaybackSession.PlaybackRate = _speed;
        }
        catch { Close(); throw; }
    }

    internal void Play()
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        (_native ?? throw new InvalidOperationException("No audio file is open.")).Play();
    }

    private void OnOpened(MediaPlayer sender, object args) => Post(sender, () =>
    {
        try
        {
            sender.PlaybackSession.PlaybackRate = _speed;
            Opened?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Failed?.Invoke(ex); }
    });
    private void OnEnded(MediaPlayer sender, object args) => Post(sender, () => Ended?.Invoke(this, EventArgs.Empty));
    private void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Exception error = args.ExtendedErrorCode ?? new InvalidOperationException(args.ErrorMessage);
        Post(sender, () => Failed?.Invoke(error));
    }

    private void Post(MediaPlayer sender, Action callback)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed && ReferenceEquals(_native, sender)) callback();
        }));
    }

    internal void Close()
    {
        _dispatcher.VerifyAccess();
        var native = _native;
        var source = _source;
        _native = null;
        _source = null;
        Source = null;
        try
        {
            if (native != null)
            {
                native.MediaOpened -= OnOpened;
                native.MediaEnded -= OnEnded;
                native.MediaFailed -= OnFailed;
                native.Dispose();
            }
        }
        finally { source?.Dispose(); }
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        Close();
    }
}
