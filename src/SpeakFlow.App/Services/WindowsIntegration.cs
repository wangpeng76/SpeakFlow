using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;

namespace SpeakFlow.Services;

public enum StartupRegistration { Missing, Current, Other, Unreadable }

public sealed class WindowsIntegration : IDisposable
{
    private static readonly HashSet<string> ShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "Progman", "WorkerW", "DV2ControlHost", "#32768"
    };
    private static readonly string[] Actions = { "ReadSelected", "ReadClipboard", "Stop", "Quit" };
    private static readonly string[][] Candidates =
    {
        new[] { "Ctrl+Alt+R", "Ctrl+Shift+R", "Ctrl+Shift+F9", "Ctrl+Alt+F9" },
        new[] { "Ctrl+Alt+C", "Ctrl+Shift+F10", "Ctrl+Alt+F10", "Ctrl+Alt+Shift+C" },
        new[] { "Ctrl+Alt+S", "Ctrl+Shift+F11", "Ctrl+Alt+F11", "Ctrl+Alt+Shift+S" },
        new[] { "Ctrl+Alt+Q", "Ctrl+Shift+F12", "Ctrl+Alt+F12", "Ctrl+Alt+Shift+Q" }
    };
    private readonly IntPtr hwnd;
    private readonly HwndSource source;
    private readonly DispatcherTimer foregroundTimer;
    private readonly Dictionary<string, string> active = new();
    private readonly HashSet<int> registered = new();
    private readonly CancellationTokenSource lifetime = new();
    private IntPtr lastExternal;
    private uint lastExternalProcess;
    private int lastHotkeyKey;
    private bool readingSelection;
    private bool disposed;

    public event Action<string>? HotkeyPressed;
    public IReadOnlyDictionary<string, string> ActiveHotkeys { get; }

    public WindowsIntegration(IntPtr hwnd)
    {
        this.hwnd = hwnd;
        source = HwndSource.FromHwnd(hwnd) ?? throw new ArgumentException("需要已创建的 WPF 窗口句柄。", nameof(hwnd));
        VerifyThread();
        ActiveHotkeys = new ReadOnlyDictionary<string, string>(active);
        source.AddHook(WindowProc);
        foregroundTimer = new DispatcherTimer(DispatcherPriority.Background, source.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        foregroundTimer.Tick += TrackForeground;
        TrackForeground(null, EventArgs.Empty);
        foregroundTimer.Start();
    }

    private void VerifyThread()
    {
        source.Dispatcher.VerifyAccess();
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Windows 集成必须在 STA UI 线程调用。");
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    public string RegisterHotkeys(Dictionary<string, string> requested)
    {
        VerifyThread();
        ArgumentNullException.ThrowIfNull(requested);
        UnregisterAll();
        var resolved = ResolveHotkeys(requested, (id, modifiers, key) =>
        {
            if (!RegisterHotKey(hwnd, id, modifiers, key)) return false;
            registered.Add(id);
            return true;
        }, out var warning);
        foreach (var pair in resolved) active.Add(pair.Key, pair.Value);
        return warning;
    }

    // Shared with pure tests: registration is an injected result, with no native calls here.
    internal static IReadOnlyDictionary<string, string> ResolveHotkeys(Dictionary<string, string> requested,
        Func<int, uint, uint, bool> register, out string warning)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(register);
        var resolved = new Dictionary<string, string>();
        var warnings = new List<string>();
        var parsed = new List<(string Text, uint Modifiers, uint Key)>[Actions.Length];
        // Parse each requested binding and retain the legacy fallback order.
        for (var i = 0; i < Actions.Length; i++)
        {
            parsed[i] = new();
            var custom = requested.FirstOrDefault(p => string.Equals(p.Key, Actions[i], StringComparison.OrdinalIgnoreCase)).Value;
            foreach (var text in new[] { custom }.Concat(Candidates[i]))
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                try
                {
                    var hotkey = ParseHotkey(text);
                    if (!parsed[i].Any(p => p.Text == hotkey.Text)) parsed[i].Add(hotkey);
                }
                catch (ArgumentException) { warnings.Add(Actions[i] + "：热键格式无效，尝试默认候选。"); }
            }
        }
        for (var i = 0; i < Actions.Length; i++)
        {
            foreach (var candidate in parsed[i])
            {
                if (resolved.ContainsValue(candidate.Text)) continue;
                if (!register(101 + i, candidate.Modifiers | 0x4000, candidate.Key)) continue;
                resolved.Add(Actions[i], candidate.Text);
                if (candidate.Text != parsed[i][0].Text)
                    warnings.Add(Actions[i] + "：首选热键不可用，实际使用 " + candidate.Text + "。");
                break;
            }
            if (!resolved.ContainsKey(Actions[i])) warnings.Add(Actions[i] + "：所有候选热键均无法注册。");
        }
        warning = string.Join(Environment.NewLine, warnings);
        return resolved;
    }

    public static string NormalizeHotkey(string text) => ParseHotkey(text).Text;

    private static (string Text, uint Modifiers, uint Key) ParseHotkey(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        uint modifiers = 0;
        string? key = null;
        // Matches legacy aliases, casing, modifier order and empty separator handling.
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL": case "CONTROL": modifiers |= 2; break;
                case "ALT": modifiers |= 1; break;
                case "SHIFT": modifiers |= 4; break;
                default:
                    if (key is not null) throw new ArgumentException("热键只能有一个主按键。");
                    key = part.ToUpperInvariant();
                    break;
            }
        }
        if (modifiers == 0 || key is null) throw new ArgumentException("热键需要 Ctrl、Alt 或 Shift 和一个主按键。");
        uint code;
        if (key.Length == 1 && (key[0] is >= 'A' and <= 'Z' or >= '0' and <= '9')) code = key[0];
        else if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out var f) &&
                 f is >= 1 and <= 12 && key == "F" + f) code = (uint)(0x70 + f - 1);
        else throw new ArgumentException("主按键仅支持 A-Z、0-9 或 F1-F12。");
        return (((modifiers & 2) != 0 ? "Ctrl+" : "") + ((modifiers & 1) != 0 ? "Alt+" : "") +
                ((modifiers & 4) != 0 ? "Shift+" : "") + key, modifiers, code);
    }

    private IntPtr WindowProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && !disposed && registered.Contains(wParam.ToInt32()))
        {
            handled = true;
            lastHotkeyKey = (int)((lParam.ToInt64() >> 16) & 0xffff);
            TrackForeground(null, EventArgs.Empty);
            HotkeyPressed?.Invoke(Actions[wParam.ToInt32() - 101]);
        }
        return IntPtr.Zero;
    }

    private void TrackForeground(object? sender, EventArgs args)
    {
        var foreground = GetForegroundWindow();
        if (IsSelectionTarget(foreground, out var process))
        {
            lastExternal = foreground;
            lastExternalProcess = process;
        }
    }

    private static bool IsSelectionTarget(IntPtr window, out uint process)
    {
        process = 0;
        if (window == IntPtr.Zero || !IsWindow(window) || !IsWindowVisible(window)) return false;
        GetWindowThreadProcessId(window, out process);
        var root = GetAncestor(window, 2); // GA_ROOT: inspect the actual top-level parent too.
        if (root == IntPtr.Zero) return false;
        var shell = GetShellWindow();
        var desktop = GetDesktopWindow();
        return IsSelectionTargetMetadata(process, (uint)Environment.ProcessId,
            window == shell || root == shell || window == desktop || root == desktop,
            WindowClass(window), WindowClass(root));
    }

    // Pure seam: do not reject explorer.exe as a process; its real document/address windows are valid.
    internal static bool IsSelectionTargetMetadata(uint process, uint ownProcess, bool isDesktop,
        string? windowClass, string? rootClass) =>
        process != 0 && process != ownProcess && !isDesktop &&
        !string.IsNullOrWhiteSpace(windowClass) && !string.IsNullOrWhiteSpace(rootClass) &&
        !ShellWindowClasses.Contains(windowClass) && !ShellWindowClasses.Contains(rootClass);

    private static string WindowClass(IntPtr window)
    {
        var name = new StringBuilder(256);
        return GetClassName(window, name, name.Capacity) == 0 ? "" : name.ToString();
    }

    public string ReadClipboardText()
    {
        VerifyThread();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (OpenClipboard(hwnd))
            {
                try { return ReadUnicodeTextLocked(); }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(25);
        }
        throw new InvalidOperationException("剪贴板正被其他程序占用，请稍后重试。");
    }

    public async Task<string> ReadSelectedTextAsync(CancellationToken token = default)
    {
        VerifyThread();
        if (readingSelection) throw new InvalidOperationException("正在读取选区，请稍后重试。");
        readingSelection = true;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var ct = cancellation.Token;
        List<(uint Format, byte[] Data)>? snapshot = null;
        uint beforeCopy = 0;
        uint? copiedSequence = null;
        uint targetProcess = 0;
        var sentCopy = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            TrackForeground(null, EventArgs.Empty);
            var target = lastExternal;
            targetProcess = lastExternalProcess;
            if (!IsSelectionTarget(target, out var currentProcess) || currentProcess != targetProcess)
                throw new InvalidOperationException("没有可用的外部窗口，请先在目标程序中选择文本。");
            if (GetForegroundWindow() != target && !SetForegroundWindow(target))
                throw new InvalidOperationException("无法激活目标窗口，请在目标程序中使用朗读选区热键。");
            await Task.Delay(180, ct);
            var releaseTimer = Stopwatch.StartNew();
            while (CopyKeysHeld())
            {
                if (releaseTimer.ElapsedMilliseconds > 1800)
                    throw new InvalidOperationException("请松开快捷键后再读取选区。");
                await Task.Delay(25, ct);
            }
            await Task.Delay(50, ct);
            if (GetForegroundWindow() != target)
                throw new InvalidOperationException("前台窗口已改变，请重新读取选区。");

            await OpenClipboardAsync(ct);
            try
            {
                snapshot = SnapshotClipboardLocked();
                beforeCopy = GetClipboardSequenceNumber();
            }
            finally { CloseClipboard(); }
            ct.ThrowIfCancellationRequested();
            if (GetForegroundWindow() != target || GetClipboardSequenceNumber() != beforeCopy ||
                !IsSelectionTarget(target, out currentProcess) || currentProcess != targetProcess)
                throw new InvalidOperationException("窗口或剪贴板已改变，请重新读取选区。");

            SendCopy();
            sentCopy = true;
            var timeout = Stopwatch.StartNew();
            while (timeout.ElapsedMilliseconds < 2000)
            {
                // Once copy has been sent, finish this bounded capture/restore even if cancelled.
                // Cancellation before sending input remains immediate.
                await Task.Delay(40);
                if (GetForegroundWindow() != target) return "";
                if (GetClipboardSequenceNumber() == beforeCopy) continue;
                if (!OpenClipboard(hwnd)) continue;
                try
                {
                    // A sequence change alone could be an unrelated app: also require target ownership.
                    if (!ClipboardOwnedBy(targetProcess)) return "";
                    var text = ReadUnicodeTextLocked();
                    copiedSequence = GetClipboardSequenceNumber();
                    ct.ThrowIfCancellationRequested();
                    return text;
                }
                finally { CloseClipboard(); }
            }
            ct.ThrowIfCancellationRequested();
            return ""; // Copy did not publish anything; never read stale clipboard text as a selection.
        }
        finally
        {
            try
            {
                if (snapshot is not null && sentCopy && copiedSequence.HasValue)
                {
                    // Restore only the specific response we observed, never an unobserved later copy.
                    // Do not use the cancelled token for bounded, conditional restoration.
                    for (var attempt = 0; attempt < 8; attempt++)
                    {
                        if (OpenClipboard(hwnd))
                        {
                            try
                            {
                                var now = GetClipboardSequenceNumber();
                                if (now != beforeCopy && ClipboardOwnedBy(targetProcess) && copiedSequence.Value == now)
                                    RestoreClipboardLocked(snapshot);
                            }
                            finally { CloseClipboard(); }
                            break;
                        }
                        if (attempt == 7)
                            throw new InvalidOperationException("选区复制完成，但剪贴板仍被占用，原内容未能恢复。");
                        await Task.Delay(25);
                    }
                }
            }
            finally { readingSelection = false; }
        }
    }

    private bool CopyKeysHeld() => new[] { 0x10, 0x11, 0x12, 0x5b, 0x5c, 0x43, lastHotkeyKey }
        .Any(key => key != 0 && (GetAsyncKeyState(key) & 0x8000) != 0);

    private async Task OpenClipboardAsync(CancellationToken token)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (OpenClipboard(hwnd)) return;
            await Task.Delay(40, token);
        }
        throw new InvalidOperationException("剪贴板正被其他程序占用，请稍后重试。");
    }

    private static bool ClipboardOwnedBy(uint process)
    {
        GetWindowThreadProcessId(GetClipboardOwner(), out var owner);
        return process != 0 && owner == process;
    }

    private static string ReadUnicodeTextLocked()
    {
        if (!IsClipboardFormatAvailable(13)) return "";
        var handle = GetClipboardData(13);
        if (handle == IntPtr.Zero) throw new InvalidOperationException("无法读取剪贴板文本。");
        var length = GlobalSize(handle).ToUInt64();
        if (length > 64 * 1024 * 1024) throw new InvalidOperationException("剪贴板文本过大。");
        var memory = GlobalLock(handle);
        if (memory == IntPtr.Zero) throw new InvalidOperationException("无法访问剪贴板文本。");
        try
        {
            var text = Marshal.PtrToStringUni(memory, (int)(length / 2)) ?? "";
            var end = text.IndexOf('\0');
            return end < 0 ? text : text[..end];
        }
        finally { GlobalUnlock(handle); }
    }

    private static List<(uint Format, byte[] Data)> SnapshotClipboardLocked()
    {
        var formats = new List<uint>();
        uint format = 0;
        while (true)
        {
            Marshal.SetLastPInvokeError(0);
            format = EnumClipboardFormats(format);
            if (format == 0)
            {
                if (Marshal.GetLastPInvokeError() != 0)
                    throw new InvalidOperationException("无法枚举完整剪贴板格式，未发送复制命令。");
                break;
            }
            formats.Add(format);
        }
        var snapshot = new List<(uint, byte[])>();
        long total = 0;
        foreach (var item in formats)
        {
            // Bitmap/palette/metafile handles aren't HGLOBAL. Abort before Ctrl+C instead of losing them.
            // Windows can regenerate the synthetic CF_BITMAP from its DIB representation.
            if (item == 2 && (formats.Contains(8u) || formats.Contains(17u))) continue;
            if (item is 2 or 3 or 9 or 14 or 0x80 or 0x82 or 0x83 or 0x8e || item is >= 0x300 and <= 0x3ff)
                throw new InvalidOperationException("当前剪贴板含无法安全备份的格式。请先复制普通文本，或使用朗读剪贴板功能。");
            var handle = GetClipboardData(item);
            var size = GlobalSize(handle).ToUInt64();
            if (handle == IntPtr.Zero || size == 0 || size > 64 * 1024 * 1024 || (total += (long)size) > 64 * 1024 * 1024)
                throw new InvalidOperationException("无法完整备份剪贴板或内容过大，未发送复制命令。");
            var memory = GlobalLock(handle);
            if (memory == IntPtr.Zero) throw new InvalidOperationException("无法备份剪贴板，未发送复制命令。");
            try
            {
                var data = new byte[(int)size];
                Marshal.Copy(memory, data, 0, data.Length);
                snapshot.Add((item, data));
            }
            finally { GlobalUnlock(handle); }
        }
        return snapshot;
    }

    private static void RestoreClipboardLocked(List<(uint Format, byte[] Data)> snapshot)
    {
        var handles = new List<(uint Format, IntPtr Handle)>();
        try
        {
            // Allocate everything before clearing; the sequence check and restoration share one lock.
            foreach (var entry in snapshot)
            {
                var handle = GlobalAlloc(0x0042, (UIntPtr)entry.Data.Length);
                if (handle == IntPtr.Zero) throw new OutOfMemoryException("剪贴板备份恢复内存不足。");
                handles.Add((entry.Format, handle));
                var memory = GlobalLock(handle);
                if (memory == IntPtr.Zero) throw new InvalidOperationException("无法恢复剪贴板备份。");
                try { Marshal.Copy(entry.Data, 0, memory, entry.Data.Length); }
                finally { GlobalUnlock(handle); }
            }
            if (!EmptyClipboard()) throw new InvalidOperationException("无法恢复原剪贴板。");
            for (var i = 0; i < handles.Count; i++)
            {
                var entry = handles[i];
                if (SetClipboardData(entry.Format, entry.Handle) == IntPtr.Zero)
                    throw new InvalidOperationException("原剪贴板部分格式恢复失败。");
                handles[i] = (entry.Format, IntPtr.Zero); // Ownership transferred to Windows.
            }
        }
        finally
        {
            foreach (var entry in handles)
                if (entry.Handle != IntPtr.Zero) GlobalFree(entry.Handle);
        }
    }

    private static void SendCopy()
    {
        var inputs = new[] { KeyboardInput(0x11, false), KeyboardInput(0x43, false),
            KeyboardInput(0x43, true), KeyboardInput(0x11, true) };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length) return;
        // Release synthetic keys even if Windows/UIPI only accepted part of the batch.
        var releases = new[] { KeyboardInput(0x43, true), KeyboardInput(0x11, true) };
        SendInput((uint)releases.Length, releases, Marshal.SizeOf<Input>());
        throw new InvalidOperationException("无法向目标窗口发送复制命令；请检查目标程序是否以管理员身份运行。");
    }

    private static Input KeyboardInput(ushort key, bool up) => new()
    {
        Type = 1, Data = new InputUnion { Keyboard = new Keyboard { VirtualKey = key, Flags = up ? 2u : 0u } }
    };

    private static string StartupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SpeakFlow.lnk");

    public bool IsStartupEnabled()
    {
        VerifyThread();
        return File.Exists(StartupPath);
    }

    /// <summary>Inspects the saved link only; never resolves, repairs, saves or launches it.</summary>
    public StartupRegistration GetStartupRegistration()
    {
        VerifyThread();
        IShellLinkW? shortcut = null;
        try
        {
            var path = StartupPath;
            if (!Path.IsPathFullyQualified(path)) return StartupRegistration.Unreadable;
            // File.Exists hides access failures; attributes let us distinguish them from missing files.
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0) return StartupRegistration.Unreadable;
            shortcut = (IShellLinkW)new ShellLink();
            ((IPersistFile)shortcut).Load(path, 0); // STGM_READ; intentionally no Resolve or Save.
            var target = new StringBuilder(32768);
            var arguments = new StringBuilder(32768);
            shortcut.GetPath(target, target.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
            shortcut.GetArguments(arguments, arguments.Capacity);
            if (target.Length >= target.Capacity - 1 || arguments.Length >= arguments.Capacity - 1)
                return StartupRegistration.Unreadable;
            return ClassifyStartupRegistration(true, true,
                Environment.ExpandEnvironmentVariables(target.ToString()), arguments.ToString(), Environment.ProcessPath);
        }
        catch (FileNotFoundException) { return StartupRegistration.Missing; }
        catch (DirectoryNotFoundException) { return StartupRegistration.Missing; }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException or InvalidCastException or System.Security.SecurityException)
        {
            return StartupRegistration.Unreadable;
        }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
        }
    }

    // No filesystem, environment lookup or COM activation: tests supply all observed values.
    internal static StartupRegistration ClassifyStartupRegistration(bool exists, bool readable,
        string? target, string? arguments, string? executable)
    {
        if (!exists) return StartupRegistration.Missing;
        if (!readable) return StartupRegistration.Unreadable;
        var normalizedTarget = NormalizeStartupTarget(target);
        var normalizedExecutable = NormalizeStartupTarget(executable);
        if (normalizedTarget is null || normalizedExecutable is null) return StartupRegistration.Unreadable;
        return string.Equals(normalizedTarget, normalizedExecutable, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(arguments?.Trim(), "--minimized", StringComparison.Ordinal)
            ? StartupRegistration.Current : StartupRegistration.Other;
    }

    private static string? NormalizeStartupTarget(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var path = text.Trim();
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return null;
            var tail = path[Path.GetPathRoot(path)!.Length..];
            foreach (var part in tail.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part is "." or "..") continue;
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith('.') || part.EndsWith(' ')) return null;
                var stem = part.Split('.')[0].ToUpperInvariant();
                if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
                    (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9'))
                    return null;
            }
            var normalized = Path.GetFullPath(path);
            return string.IsNullOrEmpty(Path.GetFileName(normalized)) ? null : normalized;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    // Invoke only from the explicit startup toggle UI. Constructor/Load/Dispose never call this.
    public void SetStartupEnabled(bool enabled)
    {
        VerifyThread();
        var path = StartupPath;
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径。");
        if (!File.Exists(executable)) throw new FileNotFoundException("程序文件不存在。");
        var shortcut = (IShellLinkW)new ShellLink();
        try
        {
            shortcut.SetPath(executable);
            shortcut.SetArguments("--minimized");
            shortcut.SetWorkingDirectory(Path.GetDirectoryName(executable)!);
            shortcut.SetDescription("SpeakFlow text-to-speech tray tool");
            shortcut.SetIconLocation(executable, 0);
            shortcut.SetShowCmd(1);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ((IPersistFile)shortcut).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(shortcut); }
    }

    private void UnregisterAll()
    {
        foreach (var id in registered) UnregisterHotKey(hwnd, id);
        registered.Clear();
        active.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        VerifyThread();
        disposed = true;
        lifetime.Cancel();
        foregroundTimer.Stop();
        foregroundTimer.Tick -= TrackForeground;
        UnregisterAll();
        source.RemoveHook(WindowProc);
        HotkeyPressed = null;
        lifetime.Dispose();
    }

    // No HWND, clipboard access, COM activation, or OS registration in these checks.
    public static void SelfTest()
    {
        if (NormalizeHotkey(" shift + control + r ") != "Ctrl+Shift+R" ||
            NormalizeHotkey("alt+ctrl+0") != "Ctrl+Alt+0" || ParseHotkey("Ctrl+F12").Key != 0x7b)
            throw new InvalidOperationException("Hotkey normalization self-test failed.");
        foreach (var invalid in new[] { "R", "Ctrl", "Ctrl+R+S", "Win+R", "Alt+F13", "Ctrl+F01", "Ctrl+Enter", "" })
        {
            try { NormalizeHotkey(invalid); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("Invalid hotkey was accepted.");
        }
        foreach (var candidates in Candidates)
            if (candidates.Select(NormalizeHotkey).Distinct().Count() != 4)
                throw new InvalidOperationException("Legacy hotkey candidates changed.");
        if (Marshal.SizeOf<Input>() != (IntPtr.Size == 8 ? 40 : 28))
            throw new InvalidOperationException("Native INPUT layout is incorrect.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public Keyboard Keyboard;
        [FieldOffset(0)] public Mouse Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Keyboard { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse { public int X, Y; public uint MouseData, Flags, Time; public UIntPtr ExtraInfo; }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr memory);
}
