using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;
using SpeakFlow.Services;
using Forms = System.Windows.Forms;

namespace SpeakFlow;

public partial class MainWindow : Window
{
    private readonly SettingsStore _store;
    private readonly SpeechService _speech = new();
    private AppSettings _settings = new();
    private WindowsIntegration? _windows;
    private Forms.NotifyIcon? _tray;
    private LoadingOverlayWindow? _loadingOverlay;
    private readonly WindowsAudioPlayer _player = new();
    private TaskCompletionSource? _playback;
    private CancellationTokenSource? _operation;
    private readonly List<string> _ownedAudio = new();
    private List<VoiceChoice> _voices = new();
    private VoiceChoice? _selected;
    private bool _initialized, _initializing, _exiting, _disposed, _exitRequested, _syncing, _busy;
    private WindowState _restoreState = WindowState.Normal;
    private TaskCompletionSource? _speechFinished, _selectionFinished;
    private string _page = "Read";
    private string _statusKey = "Ready";
    private bool _refreshingHelloModel;

    public MainWindow() : this(new SettingsStore(AppContext.BaseDirectory)) { }

    internal MainWindow(SettingsStore store)
    {
        _store = store;
        InitializeComponent();
        LanguageChoice.IsEnabled = false;
        PlaybackSpeedChoice.IsEnabled = false;
        PlaybackSpeedChoice.ItemsSource = AppSettings.PlaybackSpeeds.Select(rate => new SpeedChoice(rate)).ToList();
        PlaybackSpeedChoice.SelectedValue = _settings.PlaybackSpeed;
        UiText.Apply("zh-CN");
        ReadNav.IsChecked = true;
        VoiceFilter.SelectedIndex = LibraryFilter.SelectedIndex = 0;
        _player.Ended += (_, _) => _playback?.TrySetResult();
        _player.Failed += error => _playback?.TrySetException(error);
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e) => await InitializeAsync();
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int dark = 1;
        int caption = 0x00191817;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
    }
    internal async Task InitializeAsync()
    {
        if (_initialized || _initializing || _exiting) return;
        _initializing = true;
        try
        {
            _settings = _store.Load();
            UiText.Apply(_settings.Language);
            if (Editor.Text.Length == 0) Editor.Text = UiText.Get("Sample");
            _syncing = true;
            PlaybackSpeedChoice.SelectedValue = _settings.PlaybackSpeed;
            foreach (ComboBoxItem item in LanguageChoice.Items)
                if ((string)item.Tag == _settings.Language) LanguageChoice.SelectedItem = item;
            _syncing = false;
            _windows = new WindowsIntegration(new WindowInteropHelper(this).EnsureHandle());
            _windows.HotkeyPressed += OnHotkey;
            string warning = _windows.RegisterHotkeys(_settings.Hotkeys);
            InitializeTray();
            RefreshSettings();
            RefreshCopy();
            if (!string.IsNullOrWhiteSpace(_store.Warning)) Notice(_store.Warning);
            if (!string.IsNullOrWhiteSpace(warning)) Notice(warning);
            PlayButton.IsEnabled = ExportButton.IsEnabled = false;
            HelloModelUrlBox.Text = _settings.HelloModelEndpoint;
            HelloModelModelBox.Text = _settings.HelloModelModelId ?? "";
            SetStatus("LoadingVoices");
            _voices = (await _speech.GetVoicesAsync())
                .OrderBy(v => v.Culture.StartsWith(_settings.Language.Split('-')[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(v => v.Engine == "Edge" ? 1 : 0).Select(v => new VoiceChoice(v)).ToList();
            if (_exiting) return;
            if (!string.IsNullOrWhiteSpace(_speech.Warning)) Notice(_speech.Warning);
            if (_settings.VoiceEngine == HelloModelSpeechClient.Engine)
                _selected = null; // fail closed: never switch an unavailable local voice to Edge.
            else
                _selected = _voices.FirstOrDefault(v => v.Voice.Key == _settings.VoiceKey)
                ?? _voices.FirstOrDefault(v => v.Voice.Name == _settings.VoiceName)
                ?? _voices.FirstOrDefault(v => v.Voice.Engine != "Edge" && v.Voice.Culture.StartsWith("zh"))
                ?? _voices.FirstOrDefault(v => v.Voice.Engine != "Edge") ?? _voices.FirstOrDefault();
            RefreshVoices();
            if (_selected != null) VoiceList.ScrollIntoView(_selected);
            UpdateTransport();
            _initialized = true;
            await UpdateHelloModelVoicesAsync(false);
            SetStatus("Ready");
        }
        catch (Exception ex) { if (!_exiting) Notice(UiText.Get("Failed") + ": " + ex.Message); }
        finally { _initializing = false; PlaybackSpeedChoice.IsEnabled = LanguageChoice.IsEnabled = _initialized && !_exiting; }
    }

    private void InitializeTray()
    {
        _tray = new Forms.NotifyIcon { Text = "SpeakFlow", Visible = true };
        var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo.png"));
        using (resource.Stream)
        using (var bitmap = new System.Drawing.Bitmap(resource.Stream))
        using (var scaled = new System.Drawing.Bitmap(bitmap, new System.Drawing.Size(32, 32)))
        {
            IntPtr iconHandle = scaled.GetHicon();
            try { using var icon = System.Drawing.Icon.FromHandle(iconHandle); _tray.Icon = (System.Drawing.Icon)icon.Clone(); }
            finally { DestroyIcon(iconHandle); }
        }
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        RefreshTrayMenu();
    }

    private void RefreshTrayMenu()
    {
        if (_tray == null) return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(UiText.Get("OpenWindow"), null, (_, _) => RestoreFromTray());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(UiText.Get("ReadSelected"), null, (_, _) => ReadSelected(this, new RoutedEventArgs()));
        menu.Items.Add(UiText.Get("ReadClipboard"), null, (_, _) => ReadClipboard(this, new RoutedEventArgs()));
        var speedMenu = new Forms.ToolStripMenuItem(UiText.Get("PlaybackSpeed"))
        {
            ToolTipText = UiText.Get("PlaybackSpeedHint")
        };
        foreach (double rate in AppSettings.PlaybackSpeeds)
        {
            var speedItem = new Forms.ToolStripMenuItem(FormatPlaybackSpeed(rate))
            {
                Tag = rate,
                Checked = _settings.PlaybackSpeed == rate
            };
            speedItem.Click += (_, _) => ApplyPlaybackSpeed(rate);
            speedMenu.DropDownItems.Add(speedItem);
        }
        menu.Items.Add(speedMenu);
        menu.Items.Add(UiText.Get("Stop"), null, (_, _) => StopOperation());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(UiText.Get("Exit"), null, (_, _) => ExitApp());
        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    internal void RestoreFromTray()
    {
        if (_exiting) return;
        _loadingOverlay?.HideQuietly();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _restoreState;
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }
    private void WindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) { Hide(); UpdateBackgroundStatus(_statusKey); }
        else _restoreState = WindowState;
    }
    private void WindowClosing(object? sender, CancelEventArgs e) { if (!_exiting) { e.Cancel = true; Hide(); UpdateBackgroundStatus(_statusKey); } }
    private async void ExitApp()
    {
        if (_exitRequested) return;
        _exitRequested = true;
        await CancelAndDrainAsync(TimeSpan.FromSeconds(5));
        PrepareExit();
        System.Windows.Application.Current.Shutdown();
    }
    internal async Task CancelAndDrainAsync(TimeSpan timeout)
    {
        _exiting = true;
        StopOperation();
        _speech.Dispose();
        Hide();
        try
        {
            // Keep the dispatcher alive while cancelled writes and clipboard restoration finish.
            await Task.WhenAll(_speechFinished?.Task ?? Task.CompletedTask,
                _selectionFinished?.Task ?? Task.CompletedTask).WaitAsync(timeout);
        }
        catch (TimeoutException) { /* OS shutdown or an unresponsive external component is bounded. */ }
    }
    internal void PrepareExit()
    {
        if (_disposed) return;
        _disposed = true;
        _exiting = true;
        StopOperation();
        _windows?.Dispose();
        _player.Dispose();
        _speech.Dispose();
        if (_loadingOverlay != null) { _loadingOverlay.Close(); _loadingOverlay = null; }
        if (_tray != null) { _tray.Visible = false; _tray.ContextMenuStrip?.Dispose(); _tray.Icon?.Dispose(); _tray.Dispose(); }
        foreach (string file in _ownedAudio) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private void OnHotkey(string action)
    {
        switch (action)
        {
            case "ReadSelected": ReadSelected(this, new RoutedEventArgs()); break;
            case "ReadClipboard": ReadClipboard(this, new RoutedEventArgs()); break;
            case "Stop": StopOperation(); break;
            case "Quit": ExitApp(); break;
        }
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (ReadingPage == null) return;
        _page = (string)((RadioButton)sender).Tag;
        ReadingPage.Visibility = _page == "Read" ? Visibility.Visible : Visibility.Collapsed;
        VoicesPage.Visibility = _page == "Voices" ? Visibility.Visible : Visibility.Collapsed;
        HotkeysPage.Visibility = _page == "Hotkeys" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = _page == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        RefreshCopy();
    }
    private void RefreshCopy()
    {
        PageTitle.Text = UiText.Get(_page == "Read" ? "ReadPage" : _page + "Page");
        PageSubtitle.Text = UiText.Get(_page + "Subtitle");
        EditorPlaceholder.Text = UiText.Get("EditorPlaceholder").Replace("\\n", "\n");
        StatusText.Text = UiText.Get(_statusKey);
        var startup = _windows?.GetStartupRegistration() ?? StartupRegistration.Missing;
        StartupButton.Content = UiText.Get(startup switch
        {
            StartupRegistration.Current => "Disable",
            StartupRegistration.Other => "UpdateStartup",
            StartupRegistration.Unreadable => "ReplaceStartup",
            _ => "Enable"
        });
        StartupStateText.Text = UiText.Get(startup switch
        {
            StartupRegistration.Current => "StartupCurrent",
            StartupRegistration.Other => "StartupOther",
            StartupRegistration.Unreadable => "StartupUnreadable",
            _ => "StartupHint"
        });
        RefreshTrayMenu();
    }
    private void EditorChanged(object sender, TextChangedEventArgs e)
    {
        if (CountText == null) return;
        CountText.Text = $"{Editor.Text.Length:N0} / 2,000";
        EditorPlaceholder.Visibility = Editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTransport();
    }
    private void ClearEditor(object sender, RoutedEventArgs e) { Editor.Clear(); Editor.Focus(); }
    private void PasteEditor(object sender, RoutedEventArgs e)
    {
        try
        {
            string text = _windows?.ReadClipboardText() ?? "";
            if (text.Length > 2000) Notice(UiText.Get("TruncatedPaste"));
            Editor.Text = text.Length > 2000 ? text[..2000] : text;
            Editor.CaretIndex = Editor.Text.Length;
            Editor.Focus();
        }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private async void PlayOrStop(object sender, RoutedEventArgs e)
    {
        if (_busy) { StopOperation(); return; }
        await RunSpeechAsync(Editor.Text);
    }
    private async void TestVoice(object sender, RoutedEventArgs e) => await RunSpeechAsync(UiText.Get("Sample"));
    private async void ReadClipboard(object sender, RoutedEventArgs e)
    {
        try { await RunSpeechAsync(_windows?.ReadClipboardText() ?? ""); }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private async void ReadSelected(object sender, RoutedEventArgs e)
    {
        if (_windows != null) await CaptureSelectionAsync(_windows.ReadSelectedTextAsync);
    }
    internal async Task CaptureSelectionAsync(Func<CancellationToken, Task<string>> capture)
    {
        if (_exiting) return;
        if (_busy || _refreshingHelloModel) { Notice(UiText.Get("Busy")); return; }
        using var cancellation = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _selectionFinished = finished;
        _operation = cancellation;
        _busy = true;
        SetStatus("ReadingSelection");
        UpdateTransport();
        try
        {
            string text = await capture(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            _operation = null;
            _busy = false;
            await RunSpeechAsync(text);
        }
        catch (OperationCanceledException) { SetStatus("Stopped"); }
        catch (Exception ex) { SetStatus("Failed"); Notice(UiText.Get("Failed") + ": " + ex.Message); }
        finally
        {
            if (ReferenceEquals(_operation, cancellation)) _operation = null;
            if (_operation == null) _busy = false;
            UpdateTransport();
            if (ReferenceEquals(_selectionFinished, finished)) _selectionFinished = null;
            finished.TrySetResult();
        }
    }

    private async void ExportAudio(object sender, RoutedEventArgs e)
    {
        if (_selected == null || string.IsNullOrWhiteSpace(Editor.Text) || _busy) return;
        try
        {
            string ext = SpeechService.ExtensionFor(_selected.Voice);
            Directory.CreateDirectory(_store.AudioExportRoot);
            var dialog = new SaveFileDialog { Title = UiText.Get("Export"), InitialDirectory = _store.AudioExportRoot, FileName = "SpeakFlow-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ext, DefaultExt = ext, Filter = ext == ".mp3" ? "MP3 audio|*.mp3" : "WAV audio|*.wav", AddExtension = true, OverwritePrompt = true };
            if (dialog.ShowDialog(this) == true) await RunSpeechAsync(Editor.Text, dialog.FileName);
        }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }

    internal async Task RunSpeechAsync(string text, string? exportPath = null)
    {
        if (_exiting) return;
        if (_busy || _refreshingHelloModel) { Notice(UiText.Get("Busy")); return; }
        if (string.IsNullOrWhiteSpace(text)) { SetStatus("Ready"); Notice(UiText.Get("EmptyText")); return; }
        if (text.Length > 2000) { SetStatus("Failed"); Notice(UiText.Get("TooLong")); return; }
        if (_selected == null) { SetStatus("Failed"); Notice(UiText.Get("NoVoice")); return; }
        VoiceInfo voice = _selected.Voice;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _speechFinished = finished;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        _busy = true;
        NoticeBar.Visibility = Visibility.Collapsed;
        SetStatus(exportPath == null ? "Generating" : "Exporting");
        UpdateTransport();
        try
        {
            byte[] audio = await _speech.SynthesizeAsync(text, voice, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            if (exportPath != null)
            {
                string staged = exportPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(staged, audio, operation.Token);
                    operation.Token.ThrowIfCancellationRequested();
                    File.Move(staged, exportPath, true);
                }
                finally { if (File.Exists(staged)) File.Delete(staged); }
                SetStatus("Saved");
                Notice(UiText.Get("Saved") + ": " + exportPath);
            }
            else
            {
                Directory.CreateDirectory(_store.CacheRoot);
                string file = Path.Combine(_store.CacheRoot, "native-" + Guid.NewGuid().ToString("N") + SpeechService.ExtensionFor(voice));
                _ownedAudio.Add(file);
                await File.WriteAllBytesAsync(file, audio, operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                _playback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var cancellation = operation.Token.Register(() => _playback?.TrySetCanceled(operation.Token));
                _player.Speed = _settings.PlaybackSpeed;
                _player.Open(new Uri(file));
                _player.Play();
                BusyBar.Visibility = Visibility.Collapsed;
                SetStatus("Playing");
                await _playback.Task;
                SetStatus("Completed");
                _player.Close();
                File.Delete(file);
                _ownedAudio.Remove(file);
            }
        }
        catch (OperationCanceledException) { SetStatus("Stopped"); }
        catch (Exception ex)
        {
            SetStatus("Failed");
            Notice(voice.Engine == "Edge" ? UiText.Get("OnlineFailed") : UiText.Get("Failed") + ": " + ex.Message);
        }
        finally
        {
            _player.Close();
            _playback = null;
            _operation = null;
            _busy = false;
            UpdateTransport();
            _speechFinished = null;
            finished.TrySetResult();
        }
    }
    internal void StopOperation()
    {
        _operation?.Cancel();
        _player.Close();
        _playback?.TrySetCanceled();
        if (_busy) SetStatus("Stopped");
    }
    private void SetStatus(string key)
    {
        _statusKey = key;
        StatusText.Text = UiText.Get(key);
        UpdateBackgroundStatus(key);
    }
    private void UpdateBackgroundStatus(string key)
    {
        bool working = key is "ReadingSelection" or "Generating" or "Exporting" or "Playing";
        string status = UiText.Get(key);
        string trayText = working ? "SpeakFlow · " + status : "SpeakFlow";
        if (_tray != null) _tray.Text = trayText.Length <= 63 ? trayText : trayText[..63];
        if (_exiting || IsVisible || key is not ("ReadingSelection" or "Generating"))
        {
            _loadingOverlay?.HideQuietly();
            return;
        }
        _loadingOverlay ??= new LoadingOverlayWindow();
        _loadingOverlay.ShowProgress(status);
    }
    private void UpdateTransport()
    {
        if (PlayButton == null) return;
        bool hasVoice = _selected != null && !_refreshingHelloModel;
        bool hasText = !string.IsNullOrWhiteSpace(Editor.Text);
        PlayButton.IsEnabled = _busy || (hasVoice && hasText);
        ExportButton.IsEnabled = hasVoice && hasText && !_busy;
        SelectedButton.IsEnabled = ClipboardButton.IsEnabled = hasVoice && !_busy;
        PlayButton.Style = (Style)FindResource(_busy ? "Danger" : "Primary");
        PlayButtonContent.Visibility = _busy ? Visibility.Collapsed : Visibility.Visible;
        StopButtonContent.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        HelloModelRefreshButton.IsEnabled = !_busy && !_refreshingHelloModel; VoiceList.IsEnabled = LibraryList.IsEnabled = VoiceFilter.IsEnabled = LibraryFilter.IsEnabled = true;
        VoiceList.IsHitTestVisible = LibraryList.IsHitTestVisible = VoiceFilter.IsHitTestVisible = LibraryFilter.IsHitTestVisible = VoiceSearch.IsHitTestVisible = !_busy;
        BusyBar.Visibility = _busy && _statusKey != "Playing" ? Visibility.Visible : Visibility.Collapsed;
        if (hasVoice) CurrentVoiceText.Text = _selected!.Display + "  ·  " + UiText.Get(_selected.Voice.Engine == HelloModelSpeechClient.Engine ? "HelloModelVoices" : _selected.Voice.Engine == "Edge" ? "Online" : "Local");
    }

    private async void RefreshHelloModel(object sender, RoutedEventArgs e) => await UpdateHelloModelVoicesAsync(true);

    internal async Task UpdateHelloModelVoicesAsync(bool save)
    {
        if (_refreshingHelloModel || _busy || _exiting) return;
        _refreshingHelloModel = true;
        HelloModelRefreshButton.IsEnabled = false;
        try
        {
            var endpoint = HelloModelUrlBox.Text.Trim();
            var model = HelloModelModelBox.Text.Trim();
            _speech.ConfigureHelloModel(endpoint, HelloModelKeyBox.Password);
            if (save)
            {
                _settings.HelloModelEndpoint = endpoint;
                _settings.HelloModelModelId = string.IsNullOrWhiteSpace(model) ? null : model;
                _store.Save(_settings);
            }
            HelloModelStatus.Text = UiText.Get("LoadingVoices"); UpdateTransport();
            var local = await _speech.GetHelloModelVoicesAsync(model);
            if (_exiting) return;
            _voices.RemoveAll(v => v.Voice.Engine == HelloModelSpeechClient.Engine);
            _voices.AddRange(local.OrderByDescending(v => v.IsDefault).Select(v => new VoiceChoice(v)));
            if (_selected?.Voice.Engine == HelloModelSpeechClient.Engine || (_selected == null && _settings.VoiceEngine == HelloModelSpeechClient.Engine))
                _selected = _voices.FirstOrDefault(v => v.Voice.Key == _settings.VoiceKey);
            HelloModelStatus.Text = local.Count == 0 ? UiText.Get("HelloModelNoVoices") : UiText.Get("HelloModelLoaded") + " · " + local.Count;
            RefreshVoices();
            UpdateTransport();
        }
        catch (Exception ex)
        {
            if (_exiting) return;
            _voices.RemoveAll(v => v.Voice.Engine == HelloModelSpeechClient.Engine);
            if (_selected?.Voice.Engine == HelloModelSpeechClient.Engine) _selected = null;
            HelloModelStatus.Text = UiText.Get("HelloModelUnavailable") + " " + ex.Message;
            RefreshVoices();
            UpdateTransport();
        }
        finally { _refreshingHelloModel = false; if (!_exiting) UpdateTransport(); }
    }

    private static bool MatchesVoiceFilter(VoiceChoice voice, int filter) => filter switch
    {
        1 => voice.Voice.Engine is "SAPI" or "OneCore",
        2 => voice.Voice.Engine == "Edge",
        3 => voice.Voice.Engine == HelloModelSpeechClient.Engine,
        _ => true
    };

    private void RefreshVoices()
    {
        _syncing = true;
        int filter = VoiceFilter.SelectedIndex;
        VoiceList.ItemsSource = _voices.Where(v => MatchesVoiceFilter(v, filter)).ToList();
        string query = VoiceSearch.Text.Trim();
        LibraryList.ItemsSource = _voices.Where(v => MatchesVoiceFilter(v, LibraryFilter.SelectedIndex)).Where(v => (v.Display + " " + v.Subtitle + " " + v.Voice.Name).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        VoiceList.SelectedItem = _selected;
        LibraryList.SelectedItem = _selected;
        _syncing = false;
    }
    private void FilterChanged(object sender, SelectionChangedEventArgs e) { if (VoiceList != null && VoiceSearch != null && LibraryFilter != null && LibraryList != null) RefreshVoices(); }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder != null) SearchPlaceholder.Visibility = VoiceSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (LibraryList != null && LibraryFilter != null) RefreshVoices();
    }
    private void VoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (_busy || _refreshingHelloModel) { RefreshVoices(); return; }
        if (VoiceList.SelectedItem is VoiceChoice voice) SelectVoice(voice);
    }
    private void LibraryVoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (_busy || _refreshingHelloModel) { RefreshVoices(); return; }
        if (LibraryList.SelectedItem is VoiceChoice voice) SelectVoice(voice);
    }
    private void SelectVoice(VoiceChoice voice)
    {
        _selected = voice;
        _settings.VoiceKey = voice.Voice.Key;
        _settings.VoiceName = voice.Voice.Name;
        _settings.VoiceEngine = voice.Voice.Engine;
        try { _store.Save(_settings); } catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
        RefreshVoices();
        UpdateTransport();
    }

    private void PlaybackSpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || !_initialized || _exiting || PlaybackSpeedChoice.SelectedValue is not double speed) return;
        ApplyPlaybackSpeed(speed);
    }

    private void ApplyPlaybackSpeed(double speed)
    {
        if (_exiting || !AppSettings.PlaybackSpeeds.Contains(speed)) return;
        if (_settings.PlaybackSpeed == speed)
        {
            SyncPlaybackSpeedControls();
            return;
        }
        try { _player.Speed = speed; }
        catch (Exception ex)
        {
            SyncPlaybackSpeedControls();
            Notice(UiText.Get("Failed") + ": " + ex.Message);
            return;
        }
        _settings.PlaybackSpeed = speed;
        SyncPlaybackSpeedControls();
        try { _store.Save(_settings); }
        catch (Exception ex) { Notice(UiText.Get("PlaybackSpeedSaveFailed") + ": " + ex.Message); }
    }

    private void SyncPlaybackSpeedControls()
    {
        _syncing = true;
        PlaybackSpeedChoice.SelectedValue = _settings.PlaybackSpeed;
        _syncing = false;
        if (_tray?.ContextMenuStrip == null) return;
        foreach (Forms.ToolStripMenuItem menu in _tray.ContextMenuStrip.Items.OfType<Forms.ToolStripMenuItem>())
            foreach (Forms.ToolStripMenuItem item in menu.DropDownItems.OfType<Forms.ToolStripMenuItem>())
                if (item.Tag is double rate) item.Checked = rate == _settings.PlaybackSpeed;
    }

    private static string FormatPlaybackSpeed(double rate) =>
        rate.ToString("0.0#", CultureInfo.InvariantCulture) + "×";

    private sealed record SpeedChoice(double Rate)
    {
        public string Label => FormatPlaybackSpeed(Rate);
        public override string ToString() => Label;
    }

    private void RefreshSettings()
    {
        ConfigPathBox.Text = _store.ConfigPath;
        AudioPathBox.Text = _store.AudioExportRoot;
        SelectedHotkey.Text = _settings.Hotkeys.GetValueOrDefault("ReadSelected", "Ctrl+Alt+R");
        ClipboardHotkey.Text = _settings.Hotkeys.GetValueOrDefault("ReadClipboard", "Ctrl+Alt+C");
        StopHotkey.Text = _settings.Hotkeys.GetValueOrDefault("Stop", "Ctrl+Alt+S");
        QuitHotkey.Text = _settings.Hotkeys.GetValueOrDefault("Quit", "Ctrl+Alt+Q");
        if (_windows != null)
        {
            string Active(string action) => _windows.ActiveHotkeys.TryGetValue(action, out string? value) ? value : UiText.Get("Unregistered");
            SelectedActive.Text = Active("ReadSelected"); ClipboardActive.Text = Active("ReadClipboard"); StopActive.Text = Active("Stop"); QuitActive.Text = Active("Quit");
        }
    }
    private void SaveHotkeys(object sender, RoutedEventArgs e)
    {
        if (_windows == null) return;
        try
        {
            var hotkeys = new Dictionary<string, string> { ["ReadSelected"] = WindowsIntegration.NormalizeHotkey(SelectedHotkey.Text), ["ReadClipboard"] = WindowsIntegration.NormalizeHotkey(ClipboardHotkey.Text), ["Stop"] = WindowsIntegration.NormalizeHotkey(StopHotkey.Text), ["Quit"] = WindowsIntegration.NormalizeHotkey(QuitHotkey.Text) };
            if (hotkeys.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4) throw new InvalidOperationException(UiText.Get("DuplicateHotkeys"));
            var previous = _settings.Hotkeys;
            _settings.Hotkeys = hotkeys;
            try { _store.Save(_settings); }
            catch { _settings.Hotkeys = previous; RefreshSettings(); throw; }
            string warning = _windows.RegisterHotkeys(hotkeys);
            RefreshSettings();
            Notice(string.IsNullOrEmpty(warning) ? UiText.Get("Saved") : warning);
        }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || !_initialized || LanguageChoice.SelectedItem is not ComboBoxItem item) return;
        _settings.Language = (string)item.Tag;
        UiText.Apply(_settings.Language);
        RefreshCopy();
        RefreshVoices();
        UpdateTransport();
        try { _store.Save(_settings); } catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private void ToggleStartup(object sender, RoutedEventArgs e)
    {
        try { if (_windows != null) { _windows.SetStartupEnabled(_windows.GetStartupRegistration() != StartupRegistration.Current); RefreshCopy(); } }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private void BrowseConfig(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = "config.json", DefaultExt = ".json", Filter = "JSON|*.json", Title = UiText.Get("ConfigFile") };
        if (dialog.ShowDialog(this) == true) ConfigPathBox.Text = dialog.FileName;
    }
    private void BrowseAudio(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = UiText.Get("AudioFolder") };
        if (dialog.ShowDialog(this) == true) AudioPathBox.Text = dialog.FolderName;
    }
    private void SavePaths(object sender, RoutedEventArgs e)
    {
        try { _store.UpdatePaths(_settings, ConfigPathBox.Text, AudioPathBox.Text); RefreshSettings(); Notice(UiText.Get("Saved")); }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private void OpenAudioFolder(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(_store.AudioExportRoot); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_store.AudioExportRoot) { UseShellExecute = true }); }
        catch (Exception ex) { Notice(UiText.Get("Failed") + ": " + ex.Message); }
    }
    private void Notice(string message)
    {
        NoticeText.Text = message;
        NoticeBar.Visibility = Visibility.Visible;
        if (!IsVisible && !_exiting)
        {
            _loadingOverlay ??= new LoadingOverlayWindow();
            _loadingOverlay.ShowMessage(message, TimeSpan.FromSeconds(4));
        }
    }
    private void DismissNotice(object sender, RoutedEventArgs e) => NoticeBar.Visibility = Visibility.Collapsed;

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    private sealed record VoiceChoice(VoiceInfo Voice)
    {
        public override string ToString() => Display + " · " + Subtitle;
        public string Display => Voice.Name.Replace("Microsoft ", "").Replace(" Desktop", "").Replace(" Neural", "").Replace("Neural", "").Replace(Voice.Culture + "-", "");
        public string Subtitle => Voice.Culture + "  ·  " + (Voice.Engine == HelloModelSpeechClient.Engine ? UiText.Get("HelloModelVoices") + " / " + Voice.ModelId : Voice.Engine == "Edge" ? "Edge " + UiText.Get("Online") : UiText.Get("Local") + " / " + Voice.Engine);
    }
}
