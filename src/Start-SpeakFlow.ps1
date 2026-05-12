#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$StartMinimized
)

$ErrorActionPreference = 'Stop'
$script:AppName = 'SpeakFlow'
$script:ScriptDir = Split-Path -Parent $PSCommandPath
$script:AppRoot = if ((Split-Path -Leaf $script:ScriptDir) -eq 'src') {
    Split-Path -Parent $script:ScriptDir
}
else {
    $script:ScriptDir
}
$script:DefaultConfigPath = Join-Path $script:AppRoot 'config.json'
$script:ConfigPointerPath = Join-Path $script:AppRoot 'config-location.json'
$script:DefaultCacheRoot = Join-Path $script:AppRoot 'cache'
$script:DefaultAudioExportRoot = Join-Path $script:AppRoot 'audio'
$script:LegacyAppDataConfigPath = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'CodexReadAloud\config.json'
$script:CacheRoot = $script:DefaultCacheRoot
$script:AudioExportRoot = $script:DefaultAudioExportRoot
$script:ConfigPath = $script:DefaultConfigPath
$script:ShouldSaveConfigAfterStartup = $false
$script:ConfigPathCameFromPointer = $false
$script:IsExiting = $false
$script:RegisteredHotkeys = @()
$script:CurrentState = '就绪'
$script:LastExternalWindowHandle = [IntPtr]::Zero
$script:ThisProcessId = [System.Diagnostics.Process]::GetCurrentProcess().Id
$script:ControlPanelClientSize = $null
$script:ControlPanelLastGoodBounds = $null
$script:IsRepairingControlPanelBounds = $false
$script:ActiveHotkeys = @{}
$script:ConfiguredHotkeys = @{}
$script:CurrentLanguage = 'zh-CN'
$script:CurrentVoiceKey = $null
$script:CurrentVoiceEngine = 'SAPI'
$script:CurrentSoundPlayer = $null
$script:CurrentSoundFile = $null
$script:CurrentMciAlias = $null
$script:LoadingForm = $null
$script:LoadingLabel = $null
$script:LoadingSync = [hashtable]::Synchronized(@{
    Visible = $false
    Message = ''
    Close = $false
    Version = 0
})
$script:LoadingRunspace = $null
$script:LoadingPowerShell = $null
$script:LoadingAsyncResult = $null
$script:EdgeTtsTrustedClientToken = '6A5AA1D4EAFF4E9FB37E23D68491D6F4'
$script:EdgeTtsSecMsGecVersion = '1-143.0.3650.75'
$script:EdgeTtsOutputFormat = 'audio-24khz-48kbitrate-mono-mp3'

if ([System.Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $restartArguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-STA',
        '-File', "`"$PSCommandPath`""
    )
    if ($StartMinimized) {
        $restartArguments += '-StartMinimized'
    }
    Start-Process -FilePath $powershell -ArgumentList $restartArguments -WindowStyle Hidden
    exit
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Speech

$script:ControlPanelClientSize = [System.Drawing.Size]::new(960, 640)

Add-Type -ReferencedAssemblies 'System.Windows.Forms.dll' -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public class SpeakFlowHotkeyWindow : Form
{
    public event Action<int> HotkeyPressed;

    public SpeakFlowHotkeyWindow()
    {
        this.ShowInTaskbar = false;
        this.WindowState = FormWindowState.Minimized;
        this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
        this.Opacity = 0;
    }

    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(false);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            var handler = HotkeyPressed;
            if (handler != null)
            {
                handler(m.WParam.ToInt32());
            }
        }
        base.WndProc(ref m);
    }
}

public class SpeakFlowLoadingForm : Form
{
    protected override bool ShowWithoutActivation
    {
        get { return true; }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080;
            return cp;
        }
    }
}

public static class SpeakFlowNativeHotkey
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    public static extern int mciSendString(string command, StringBuilder returnValue, int returnLength, IntPtr winHandle);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    public static extern bool mciGetErrorString(int errorCode, StringBuilder errorText, int errorTextLength);
}
"@

$createdNew = $false
$script:Mutex = [System.Threading.Mutex]::new($true, 'SpeakFlowTrayTool', [ref]$createdNew)
if (-not $createdNew) {
    [System.Windows.Forms.MessageBox]::Show('SpeakFlow is already running.', $script:AppName) | Out-Null
    exit
}

function Show-Notice {
    param(
        [Parameter(Mandatory)]
        [string]$Message,

        [System.Windows.Forms.ToolTipIcon]$Icon = [System.Windows.Forms.ToolTipIcon]::Info
    )

    if ($script:Tray -and $script:Tray.Visible) {
        $script:Tray.ShowBalloonTip(2500, $script:AppName, $Message, $Icon)
        return
    }

    [System.Windows.Forms.MessageBox]::Show($Message, $script:AppName) | Out-Null
}

function New-LoadingForm {
    $form = [SpeakFlowLoadingForm]::new()
    $form.Text = $script:AppName
    $form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
    $form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
    $form.ShowInTaskbar = $false
    $form.TopMost = $true
    $form.Size = [System.Drawing.Size]::new(360, 88)
    $form.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#202124')
    $form.Opacity = 0.97

    $accentBar = [System.Windows.Forms.Panel]::new()
    $accentBar.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#F0A63A')
    $accentBar.Location = [System.Drawing.Point]::new(0, 0)
    $accentBar.Size = [System.Drawing.Size]::new($form.Width, 3)
    $form.Controls.Add($accentBar)

    $titleLabel = [System.Windows.Forms.Label]::new()
    $titleLabel.Text = $script:AppName
    $titleLabel.AutoSize = $false
    $titleLabel.Location = [System.Drawing.Point]::new(18, 14)
    $titleLabel.Size = [System.Drawing.Size]::new(324, 20)
    $titleLabel.Font = [System.Drawing.Font]::new('Segoe UI', 9.5, [System.Drawing.FontStyle]::Bold)
    $titleLabel.ForeColor = [System.Drawing.ColorTranslator]::FromHtml('#FFFFFF')
    $titleLabel.BackColor = $form.BackColor
    $form.Controls.Add($titleLabel)

    $messageLabel = [System.Windows.Forms.Label]::new()
    $messageLabel.AutoSize = $false
    $messageLabel.Location = [System.Drawing.Point]::new(18, 37)
    $messageLabel.Size = [System.Drawing.Size]::new(324, 20)
    $messageLabel.Font = [System.Drawing.Font]::new('Segoe UI', 9)
    $messageLabel.ForeColor = [System.Drawing.ColorTranslator]::FromHtml('#C9D1D9')
    $messageLabel.BackColor = $form.BackColor
    $messageLabel.TextAlign = [System.Drawing.ContentAlignment]::MiddleLeft
    $form.Controls.Add($messageLabel)

    $progress = [System.Windows.Forms.ProgressBar]::new()
    $progress.Location = [System.Drawing.Point]::new(18, 66)
    $progress.Size = [System.Drawing.Size]::new(324, 6)
    $progress.Style = [System.Windows.Forms.ProgressBarStyle]::Marquee
    $progress.MarqueeAnimationSpeed = 35
    $form.Controls.Add($progress)

    $script:LoadingLabel = $messageLabel
    return $form
}

function Start-LoadingThread {
    if ($script:LoadingPowerShell -and $script:LoadingAsyncResult -and -not $script:LoadingAsyncResult.IsCompleted) {
        return
    }

    if ($script:LoadingPowerShell) {
        try { $script:LoadingPowerShell.Dispose() } catch {}
        $script:LoadingPowerShell = $null
    }
    if ($script:LoadingRunspace) {
        try { $script:LoadingRunspace.Close() } catch {}
        try { $script:LoadingRunspace.Dispose() } catch {}
        $script:LoadingRunspace = $null
    }

    $script:LoadingSync.Close = $false
    $script:LoadingRunspace = [runspacefactory]::CreateRunspace()
    $script:LoadingRunspace.ApartmentState = 'STA'
    $script:LoadingRunspace.ThreadOptions = 'ReuseThread'
    $script:LoadingRunspace.Open()

    $script:LoadingPowerShell = [powershell]::Create()
    $script:LoadingPowerShell.Runspace = $script:LoadingRunspace

    $loadingScript = {
        param($State, [string]$AppName)

        Add-Type -AssemblyName System.Windows.Forms
        Add-Type -AssemblyName System.Drawing
        if (-not ('SpeakFlowThreadLoadingForm' -as [type])) {
            Add-Type -ReferencedAssemblies 'System.Windows.Forms.dll' -TypeDefinition @"
using System;
using System.Windows.Forms;

public class SpeakFlowThreadLoadingForm : Form
{
    protected override bool ShowWithoutActivation
    {
        get { return true; }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080;
            return cp;
        }
    }
}
"@
        }
        [System.Windows.Forms.Application]::EnableVisualStyles()
        [System.Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false)

        $form = [SpeakFlowThreadLoadingForm]::new()
        $form.Text = $AppName
        $form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
        $form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
        $form.ShowInTaskbar = $false
        $form.TopMost = $true
        $form.Size = [System.Drawing.Size]::new(360, 88)
        $form.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#202124')
        $form.Opacity = 0.97

        $accentBar = [System.Windows.Forms.Panel]::new()
        $accentBar.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#F0A63A')
        $accentBar.Location = [System.Drawing.Point]::new(0, 0)
        $accentBar.Size = [System.Drawing.Size]::new($form.Width, 3)
        $form.Controls.Add($accentBar)

        $titleLabel = [System.Windows.Forms.Label]::new()
        $titleLabel.Text = $AppName
        $titleLabel.AutoSize = $false
        $titleLabel.Location = [System.Drawing.Point]::new(18, 14)
        $titleLabel.Size = [System.Drawing.Size]::new(324, 20)
        $titleLabel.Font = [System.Drawing.Font]::new('Segoe UI', 9.5, [System.Drawing.FontStyle]::Bold)
        $titleLabel.ForeColor = [System.Drawing.ColorTranslator]::FromHtml('#FFFFFF')
        $titleLabel.BackColor = $form.BackColor
        $form.Controls.Add($titleLabel)

        $messageLabel = [System.Windows.Forms.Label]::new()
        $messageLabel.AutoSize = $false
        $messageLabel.Location = [System.Drawing.Point]::new(18, 37)
        $messageLabel.Size = [System.Drawing.Size]::new(324, 20)
        $messageLabel.Font = [System.Drawing.Font]::new('Segoe UI', 9)
        $messageLabel.ForeColor = [System.Drawing.ColorTranslator]::FromHtml('#C9D1D9')
        $messageLabel.BackColor = $form.BackColor
        $messageLabel.TextAlign = [System.Drawing.ContentAlignment]::MiddleLeft
        $form.Controls.Add($messageLabel)

        $progressTrack = [System.Windows.Forms.Panel]::new()
        $progressTrack.Location = [System.Drawing.Point]::new(18, 66)
        $progressTrack.Size = [System.Drawing.Size]::new(324, 6)
        $progressTrack.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#34363A')
        $form.Controls.Add($progressTrack)

        $progressBar = [System.Windows.Forms.Panel]::new()
        $progressBar.Size = [System.Drawing.Size]::new(92, 6)
        $progressBar.BackColor = [System.Drawing.ColorTranslator]::FromHtml('#F0A63A')
        $progressBar.Left = -$progressBar.Width
        $progressBar.Top = 0
        $progressTrack.Controls.Add($progressBar)

        $script:LoadingAnimationX = -$progressBar.Width
        $script:LastLoadingVersion = -1

        function Set-LoadingWindowLocation {
            $screen = [System.Windows.Forms.Screen]::FromPoint([System.Windows.Forms.Cursor]::Position).WorkingArea
            $x = $screen.Left + [Math]::Max(0, [Math]::Floor(($screen.Width - $form.Width) / 2))
            $y = $screen.Top + [Math]::Max(0, [Math]::Floor(($screen.Height - $form.Height) * 0.78))
            $form.Location = [System.Drawing.Point]::new([int]$x, [int]$y)
        }

        $timer = [System.Windows.Forms.Timer]::new()
        $timer.Interval = 24
        $timer.Add_Tick({
            if ([bool]$State.Close) {
                $timer.Stop()
                $form.Close()
                return
            }

            $isVisible = [bool]$State.Visible
            if ($isVisible) {
                if ($script:LastLoadingVersion -ne [int]$State.Version) {
                    $messageLabel.Text = [string]$State.Message
                    $script:LastLoadingVersion = [int]$State.Version
                }
                if (-not $form.Visible) {
                    Set-LoadingWindowLocation
                    $form.Show()
                }

                $script:LoadingAnimationX += 7
                if ($script:LoadingAnimationX -gt $progressTrack.Width) {
                    $script:LoadingAnimationX = -$progressBar.Width
                }
                $progressBar.Left = [int]$script:LoadingAnimationX
            }
            elseif ($form.Visible) {
                $form.Hide()
                $script:LoadingAnimationX = -$progressBar.Width
                $progressBar.Left = [int]$script:LoadingAnimationX
            }
        })
        $timer.Start()

        $context = [System.Windows.Forms.ApplicationContext]::new()
        $form.Add_FormClosed({
            $timer.Stop()
            $timer.Dispose()
            $context.ExitThread()
        })
        [System.Windows.Forms.Application]::Run($context)
        $form.Dispose()
    }

    [void]$script:LoadingPowerShell.AddScript($loadingScript).AddArgument($script:LoadingSync).AddArgument($script:AppName)
    $script:LoadingAsyncResult = $script:LoadingPowerShell.BeginInvoke()
}

function Set-LoadingFormLocation {
    if (-not $script:LoadingForm -or $script:LoadingForm.IsDisposed) {
        return
    }

    $screen = [System.Windows.Forms.Screen]::FromPoint([System.Windows.Forms.Cursor]::Position).WorkingArea
    $x = $screen.Left + [Math]::Max(0, [Math]::Floor(($screen.Width - $script:LoadingForm.Width) / 2))
    $y = $screen.Top + [Math]::Max(0, [Math]::Floor(($screen.Height - $script:LoadingForm.Height) * 0.78))
    $script:LoadingForm.Location = [System.Drawing.Point]::new([int]$x, [int]$y)
}

function Show-Loading {
    param([string]$Message)

    if ($script:IsExiting) {
        return
    }

    if ([string]::IsNullOrWhiteSpace($Message)) {
        $Message = Get-UiText -Key 'LoadingPreparing' -Args @((Get-UiText -Key 'PageRead'))
    }

    if (-not $script:LoadingForm -or $script:LoadingForm.IsDisposed) {
        try {
            Start-LoadingThread
            $script:LoadingSync.Message = $Message
            $script:LoadingSync.Visible = $true
            $script:LoadingSync.Version = [int]$script:LoadingSync.Version + 1
            return
        }
        catch {
            $script:LoadingForm = New-LoadingForm
        }
    }

    $script:LoadingLabel.Text = $Message
    Set-LoadingFormLocation
    if (-not $script:LoadingForm.Visible) {
        $script:LoadingForm.Show()
    }
    else {
        $script:LoadingForm.Refresh()
    }

    [System.Windows.Forms.Application]::DoEvents()
}

function Hide-Loading {
    if ($script:LoadingSync) {
        $script:LoadingSync.Visible = $false
        $script:LoadingSync.Version = [int]$script:LoadingSync.Version + 1
    }

    if ($script:LoadingForm -and -not $script:LoadingForm.IsDisposed -and $script:LoadingForm.Visible) {
        $script:LoadingForm.Hide()
        [System.Windows.Forms.Application]::DoEvents()
    }
}

function Dispose-LoadingForm {
    if ($script:LoadingSync) {
        $script:LoadingSync.Visible = $false
        $script:LoadingSync.Close = $true
        $script:LoadingSync.Version = [int]$script:LoadingSync.Version + 1
    }

    if ($script:LoadingAsyncResult -and $script:LoadingPowerShell) {
        try {
            if (-not $script:LoadingAsyncResult.AsyncWaitHandle.WaitOne(1200)) {
                $script:LoadingPowerShell.Stop()
            }
            else {
                $script:LoadingPowerShell.EndInvoke($script:LoadingAsyncResult)
            }
        }
        catch {}
    }
    if ($script:LoadingPowerShell) {
        try { $script:LoadingPowerShell.Dispose() } catch {}
    }
    if ($script:LoadingRunspace) {
        try { $script:LoadingRunspace.Close() } catch {}
        try { $script:LoadingRunspace.Dispose() } catch {}
    }

    if ($script:LoadingForm -and -not $script:LoadingForm.IsDisposed) {
        try { $script:LoadingForm.Hide() } catch {}
        try { $script:LoadingForm.Dispose() } catch {}
    }
    $script:LoadingForm = $null
    $script:LoadingLabel = $null
    $script:LoadingRunspace = $null
    $script:LoadingPowerShell = $null
    $script:LoadingAsyncResult = $null
}

function Ensure-Directory {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }

    return $Path
}

function Get-LanguageDefinitions {
    @(
        [pscustomobject]@{ Code = 'zh-CN'; DisplayName = '简体中文' },
        [pscustomobject]@{ Code = 'zh-TW'; DisplayName = '繁體中文' },
        [pscustomobject]@{ Code = 'en-US'; DisplayName = 'English' }
    )
}

function Resolve-LanguageCode {
    param([string]$LanguageCode)

    $code = if ([string]::IsNullOrWhiteSpace($LanguageCode)) { 'zh-CN' } else { $LanguageCode.Trim() }
    $supported = @(Get-LanguageDefinitions | ForEach-Object { $_.Code })
    if ($supported -contains $code) {
        return $code
    }

    return 'zh-CN'
}

function Get-UiTextMap {
    @{
        'zh-CN' = @{
            AppAlreadyRunning = 'SpeakFlow 已经在运行。'
            Ready = '就绪'
            NoText = '没有可朗读的文本。'
            PreparingReading = '正在准备朗读：{0}'
            ReadingState = '正在朗读：{0}'
            ReadingNotice = '开始朗读：{0}'
            LoadingSelected = '正在读取选中文本...'
            LoadingPreparing = '正在准备朗读：{0}...'
            LoadingEdge = '正在生成在线语音，文本越长等待越久...'
            LoadingLocal = '正在调用本机语音...'
            GeneratingEdge = '正在生成 Edge 在线语音'
            ReadFailed = '朗读失败：{0}'
            Stopped = '已停止朗读。'
            StopFailed = '停止朗读失败：{0}'
            NoTargetWindow = '没有找到可复制选中文本的目标窗口。请在目标应用中选中文字后按 {0}。'
            NoSelectedText = '没有读到选中文本。请先选中要朗读的文本。'
            ReadSelected = '朗读选中文本'
            ReadClipboard = '朗读剪贴板'
            ReadTextBox = '朗读文本框'
            Stop = '停止朗读'
            Quit = '退出工具'
            OpenPanel = '打开控制面板'
            VoiceMenu = '选择语音'
            MenuUnregistered = '未注册'
            PageRead = '朗读'
            PageReadSubtitle = '选中文本、剪贴板、文本框朗读和文本转音频都在这里完成。'
            PageVoices = '语音库'
            PageVoicesSubtitle = '切换 Edge 在线自然语音或 Windows 本机语音。'
            PageHotkeys = '热键设置'
            PageHotkeysSubtitle = '查看当前生效热键，冲突时可自定义并重新注册。'
            PageSettings = '设置与关于'
            PageSettingsSubtitle = '管理开机自启、语言、配置路径和音频导出位置。'
            Hide = '隐藏'
            Exit = '退出'
            Cancel = '取消'
            ClearText = '清空'
            ExportAudio = "导出音频`r`n文本框内容"
            TextBoxTitle = '文本框朗读 / 文本转音频'
            VoiceSelect = '语音选择'
            FilterAll = '全部语音'
            FilterEdge = 'Edge 在线 TTS'
            FilterLocal = 'Windows 本机语音'
            ExportFormat = '导出格式：{0}'
            AudioExportInfo = '默认目录：{0}'
            OpenAudioFolder = '打开音频目录'
            CurrentVoice = '当前语音'
            VoiceNote = 'Edge 在线语音声音更自然，生成朗读和 MP3 导出时需要联网；Windows 本机语音可离线使用，导出为 WAV。'
            TestVoice = '测试当前语音'
            TestVoiceSample = '这是一段 SpeakFlow 的测试语音。'
            LocalVoiceCount = 'Windows 本机语音：{0} 个'
            EdgeVoiceCount = 'Edge 在线 TTS：{0} 个'
            VoiceSavedNote = '当前选择会写入用户配置，下次启动自动恢复。'
            CustomHotkey = '自定义热键'
            HotkeyHint = '如果 Windows 提示热键冲突，保存后工具会重新注册；首选热键不可用时会显示实际生效的备用热键。'
            HotkeySaved = '热键设置已保存。'
            HotkeyInvalid = '热键设置无效：{0}'
            StartupTitle = '启动与常驻'
            StartupOn = '开机自启：已开启'
            StartupOff = '开机自启：未开启'
            EnableStartup = '开启开机自启'
            DisableStartup = '关闭开机自启'
            StartupEnabledNotice = '已开启开机自启。'
            StartupDisabledNotice = '已关闭开机自启。'
            StartupChangeFailed = '修改开机自启失败：{0}'
            StartupNote = '常驻工具会进入系统托盘，关闭主窗口不会退出程序。'
            LanguageTitle = '语言'
            LanguageNote = '切换后会自动保存并刷新控制面板。'
            PathTitle = '便携路径设置'
            PathNote = '默认都保存在程序所在目录，拷到其他电脑时可以连同配置和音频一起带走。'
            ConfigFile = '配置文件'
            AudioFolder = '音频目录'
            Choose = '选择'
            Open = '打开'
            SavePathSettings = '保存路径设置'
            DefaultConfig = '默认配置：{0}'
            VersionInfo = '版本信息'
            AboutLine = 'SpeakFlow v2.0    PowerShell + WinForms    绿色便携版'
            SaveSettings = '保存设置'
            SettingsSaved = '设置已保存。'
            PathSettingsSaved = '路径设置已保存。'
            PathSettingsFailed = '保存路径设置失败：{0}'
            StatusLine = '托盘常驻中    状态：{0}    语音：{1}    引擎：{2}    {3}'
            StartedNotice = '工具已启动。选中文字后按 {0} 朗读。'
            TextCount = '{0} / 2000 字'
            NoTextToExport = '请先在文本框输入要导出的文字。'
            Exporting = '正在导出音频'
            ExportDone = '音频已导出'
            ExportSaved = '音频已保存：{0}'
            ExportFailed = '导出音频失败：{0}'
        }
        'zh-TW' = @{
            AppAlreadyRunning = 'SpeakFlow 已經在執行。'
            Ready = '就緒'
            NoText = '沒有可朗讀的文字。'
            PreparingReading = '正在準備朗讀：{0}'
            ReadingState = '正在朗讀：{0}'
            ReadingNotice = '開始朗讀：{0}'
            LoadingSelected = '正在讀取選取文字...'
            LoadingPreparing = '正在準備朗讀：{0}...'
            LoadingEdge = '正在生成線上語音，文字越長等待越久...'
            LoadingLocal = '正在呼叫本機語音...'
            GeneratingEdge = '正在生成 Edge 線上語音'
            ReadFailed = '朗讀失敗：{0}'
            Stopped = '已停止朗讀。'
            StopFailed = '停止朗讀失敗：{0}'
            NoTargetWindow = '沒有找到可複製選取文字的目標視窗。請在目標應用中選取文字後按 {0}。'
            NoSelectedText = '沒有讀到選取文字。請先選取要朗讀的文字。'
            ReadSelected = '朗讀選取文字'
            ReadClipboard = '朗讀剪貼簿'
            ReadTextBox = '朗讀文字框'
            Stop = '停止朗讀'
            Quit = '結束工具'
            OpenPanel = '開啟控制面板'
            VoiceMenu = '選擇語音'
            MenuUnregistered = '未註冊'
            PageRead = '朗讀'
            PageReadSubtitle = '選取文字、剪貼簿、文字框朗讀和文字轉音訊都在這裡完成。'
            PageVoices = '語音庫'
            PageVoicesSubtitle = '切換 Edge 線上自然語音或 Windows 本機語音。'
            PageHotkeys = '快捷鍵設定'
            PageHotkeysSubtitle = '查看目前生效快捷鍵，衝突時可自訂並重新註冊。'
            PageSettings = '設定與關於'
            PageSettingsSubtitle = '管理開機自動啟動、語言、設定路徑和音訊匯出位置。'
            Hide = '隱藏'
            Exit = '結束'
            Cancel = '取消'
            ClearText = '清空'
            ExportAudio = "匯出音訊`r`n文字框內容"
            TextBoxTitle = '文字框朗讀 / 文字轉音訊'
            VoiceSelect = '語音選擇'
            FilterAll = '全部語音'
            FilterEdge = 'Edge 線上 TTS'
            FilterLocal = 'Windows 本機語音'
            ExportFormat = '匯出格式：{0}'
            AudioExportInfo = '預設目錄：{0}'
            OpenAudioFolder = '開啟音訊目錄'
            CurrentVoice = '目前語音'
            VoiceNote = 'Edge 線上語音更自然，產生朗讀和 MP3 匯出時需要連線；Windows 本機語音可離線使用，匯出為 WAV。'
            TestVoice = '測試目前語音'
            TestVoiceSample = '這是一段 SpeakFlow 的測試語音。'
            LocalVoiceCount = 'Windows 本機語音：{0} 個'
            EdgeVoiceCount = 'Edge 線上 TTS：{0} 個'
            VoiceSavedNote = '目前選擇會寫入使用者設定，下次啟動自動恢復。'
            CustomHotkey = '自訂快捷鍵'
            HotkeyHint = '如果 Windows 提示快捷鍵衝突，儲存後工具會重新註冊；首選快捷鍵不可用時會顯示實際生效的備用快捷鍵。'
            HotkeySaved = '快捷鍵設定已儲存。'
            HotkeyInvalid = '快捷鍵設定無效：{0}'
            StartupTitle = '啟動與常駐'
            StartupOn = '開機自動啟動：已開啟'
            StartupOff = '開機自動啟動：未開啟'
            EnableStartup = '開啟開機自動啟動'
            DisableStartup = '關閉開機自動啟動'
            StartupEnabledNotice = '已開啟開機自動啟動。'
            StartupDisabledNotice = '已關閉開機自動啟動。'
            StartupChangeFailed = '修改開機自動啟動失敗：{0}'
            StartupNote = '常駐工具會進入系統匣，關閉主視窗不會結束程式。'
            LanguageTitle = '語言'
            LanguageNote = '切換後會自動儲存並重新整理控制面板。'
            PathTitle = '便攜路徑設定'
            PathNote = '預設都保存在程式所在目錄，複製到其他電腦時可以連同設定和音訊一起帶走。'
            ConfigFile = '設定檔'
            AudioFolder = '音訊目錄'
            Choose = '選擇'
            Open = '開啟'
            SavePathSettings = '儲存路徑設定'
            DefaultConfig = '預設設定：{0}'
            VersionInfo = '版本資訊'
            AboutLine = 'SpeakFlow v2.0    PowerShell + WinForms    綠色便攜版'
            SaveSettings = '儲存設定'
            SettingsSaved = '設定已儲存。'
            PathSettingsSaved = '路徑設定已儲存。'
            PathSettingsFailed = '儲存路徑設定失敗：{0}'
            StatusLine = '系統匣常駐中    狀態：{0}    語音：{1}    引擎：{2}    {3}'
            StartedNotice = '工具已啟動。選取文字後按 {0} 朗讀。'
            TextCount = '{0} / 2000 字'
            NoTextToExport = '請先在文字框輸入要匯出的文字。'
            Exporting = '正在匯出音訊'
            ExportDone = '音訊已匯出'
            ExportSaved = '音訊已儲存：{0}'
            ExportFailed = '匯出音訊失敗：{0}'
        }
        'en-US' = @{
            AppAlreadyRunning = 'SpeakFlow is already running.'
            Ready = 'Ready'
            NoText = 'There is no text to read.'
            PreparingReading = 'Preparing to read: {0}'
            ReadingState = 'Reading: {0}'
            ReadingNotice = 'Started reading: {0}'
            LoadingSelected = 'Capturing selected text...'
            LoadingPreparing = 'Preparing to read: {0}...'
            LoadingEdge = 'Generating online voice. Longer text may take longer...'
            LoadingLocal = 'Starting local voice...'
            GeneratingEdge = 'Generating Edge online voice'
            ReadFailed = 'Read failed: {0}'
            Stopped = 'Reading stopped.'
            StopFailed = 'Failed to stop reading: {0}'
            NoTargetWindow = 'No target window was found. Select text in the target app, then press {0}.'
            NoSelectedText = 'No selected text was captured. Select the text you want to read first.'
            ReadSelected = 'Read Selection'
            ReadClipboard = 'Read Clipboard'
            ReadTextBox = 'Read Text Box'
            Stop = 'Stop Reading'
            Quit = 'Quit'
            OpenPanel = 'Open Control Panel'
            VoiceMenu = 'Select Voice'
            MenuUnregistered = 'Unregistered'
            PageRead = 'Read'
            PageReadSubtitle = 'Read selected text, clipboard text, typed text, or export typed text to audio.'
            PageVoices = 'Voices'
            PageVoicesSubtitle = 'Switch between Edge online neural voices and local Windows voices.'
            PageHotkeys = 'Hotkeys'
            PageHotkeysSubtitle = 'View active hotkeys and customize them when conflicts occur.'
            PageSettings = 'Settings'
            PageSettingsSubtitle = 'Manage startup, language, portable paths, and audio export location.'
            Hide = 'Hide'
            Exit = 'Exit'
            Cancel = 'Cancel'
            ClearText = 'Clear'
            ExportAudio = "Export Audio`r`nText Box"
            TextBoxTitle = 'Text Box Reading / Text to Audio'
            VoiceSelect = 'Voice'
            FilterAll = 'All voices'
            FilterEdge = 'Edge online TTS'
            FilterLocal = 'Windows local voices'
            ExportFormat = 'Export format: {0}'
            AudioExportInfo = 'Default folder: {0}'
            OpenAudioFolder = 'Open Folder'
            CurrentVoice = 'Current voice'
            VoiceNote = 'Edge online voices sound more natural and require internet for reading and MP3 export. Windows voices work offline and export WAV.'
            TestVoice = 'Test Voice'
            TestVoiceSample = 'This is a SpeakFlow test voice.'
            LocalVoiceCount = 'Windows local voices: {0}'
            EdgeVoiceCount = 'Edge online TTS: {0}'
            VoiceSavedNote = 'The selected voice is saved and restored on next startup.'
            CustomHotkey = 'Customize Hotkeys'
            HotkeyHint = 'If Windows reports a hotkey conflict, save again to re-register. The actual fallback hotkey will be shown when needed.'
            HotkeySaved = 'Hotkey settings saved.'
            HotkeyInvalid = 'Invalid hotkey setting: {0}'
            StartupTitle = 'Startup'
            StartupOn = 'Startup: enabled'
            StartupOff = 'Startup: disabled'
            EnableStartup = 'Enable Startup'
            DisableStartup = 'Disable Startup'
            StartupEnabledNotice = 'Startup enabled.'
            StartupDisabledNotice = 'Startup disabled.'
            StartupChangeFailed = 'Failed to change startup setting: {0}'
            StartupNote = 'Runs in the tray; closing the window keeps it running.'
            LanguageTitle = 'Language'
            LanguageNote = 'Saved automatically; the panel refreshes after switching.'
            PathTitle = 'Portable Paths'
            PathNote = 'By default, settings and audio stay in the program folder so you can move them to another computer.'
            ConfigFile = 'Config file'
            AudioFolder = 'Audio folder'
            Choose = 'Choose'
            Open = 'Open'
            SavePathSettings = 'Save Paths'
            DefaultConfig = 'Default config: {0}'
            VersionInfo = 'Version'
            AboutLine = 'SpeakFlow v2.0    PowerShell + WinForms    Portable edition'
            SaveSettings = 'Save'
            SettingsSaved = 'Settings saved.'
            PathSettingsSaved = 'Path settings saved.'
            PathSettingsFailed = 'Failed to save path settings: {0}'
            StatusLine = 'Tray resident    Status: {0}    Voice: {1}    Engine: {2}    {3}'
            StartedNotice = 'SpeakFlow started. Select text and press {0} to read.'
            TextCount = '{0} / 2000 chars'
            NoTextToExport = 'Enter text in the text box before exporting audio.'
            Exporting = 'Exporting audio'
            ExportDone = 'Audio exported'
            ExportSaved = 'Audio saved: {0}'
            ExportFailed = 'Audio export failed: {0}'
        }
        'ja-JP' = @{
            AppAlreadyRunning = 'SpeakFlow はすでに実行中です。'
            Ready = '準備完了'
            NoText = '読み上げるテキストがありません。'
            PreparingReading = '読み上げを準備中：{0}'
            ReadingState = '読み上げ中：{0}'
            ReadingNotice = '読み上げを開始：{0}'
            LoadingSelected = '選択テキストを取得中...'
            LoadingPreparing = '読み上げを準備中：{0}...'
            LoadingEdge = 'オンライン音声を生成中です。長いテキストは時間がかかります...'
            LoadingLocal = 'ローカル音声を起動中...'
            GeneratingEdge = 'Edge オンライン音声を生成中'
            ReadFailed = '読み上げに失敗しました：{0}'
            Stopped = '読み上げを停止しました。'
            StopFailed = '読み上げの停止に失敗しました：{0}'
            NoTargetWindow = '選択テキストをコピーする対象ウィンドウが見つかりません。対象アプリでテキストを選択してから {0} を押してください。'
            NoSelectedText = '選択テキストを取得できませんでした。先に読み上げるテキストを選択してください。'
            ReadSelected = '選択範囲を読み上げ'
            ReadClipboard = 'クリップボードを読み上げ'
            ReadTextBox = 'テキスト欄を読み上げ'
            Stop = '停止'
            Quit = '終了'
            OpenPanel = 'コントロールパネルを開く'
            VoiceMenu = '音声を選択'
            MenuUnregistered = '未登録'
            PageRead = '読み上げ'
            PageReadSubtitle = '選択テキスト、クリップボード、入力テキストの読み上げと音声出力を行います。'
            PageVoices = '音声'
            PageVoicesSubtitle = 'Edge オンライン音声と Windows ローカル音声を切り替えます。'
            PageHotkeys = 'ホットキー'
            PageHotkeysSubtitle = '有効なホットキーを確認し、競合時にカスタマイズできます。'
            PageSettings = '設定'
            PageSettingsSubtitle = 'スタートアップ、言語、保存先、音声出力先を管理します。'
            Hide = '隠す'
            Exit = '終了'
            Cancel = 'キャンセル'
            ClearText = '消去'
            ExportAudio = "音声を書き出し`r`nテキスト欄"
            TextBoxTitle = 'テキスト読み上げ / テキストを音声へ'
            VoiceSelect = '音声選択'
            FilterAll = 'すべての音声'
            FilterEdge = 'Edge オンライン TTS'
            FilterLocal = 'Windows ローカル音声'
            ExportFormat = '出力形式：{0}'
            AudioExportInfo = '既定フォルダー：{0}'
            OpenAudioFolder = '音声フォルダーを開く'
            CurrentVoice = '現在の音声'
            VoiceNote = 'Edge オンライン音声は自然ですが、読み上げと MP3 出力にインターネット接続が必要です。Windows 音声はオフラインで使え、WAV 出力です。'
            TestVoice = '音声テスト'
            TestVoiceSample = 'これは SpeakFlow のテスト音声です。'
            LocalVoiceCount = 'Windows ローカル音声：{0}'
            EdgeVoiceCount = 'Edge オンライン TTS：{0}'
            VoiceSavedNote = '選択した音声は保存され、次回起動時に復元されます。'
            CustomHotkey = 'ホットキーを変更'
            HotkeyHint = 'Windows がホットキー競合を通知した場合、保存後に再登録します。代替ホットキーが使われる場合は実際のキーが表示されます。'
            HotkeySaved = 'ホットキー設定を保存しました。'
            HotkeyInvalid = 'ホットキー設定が無効です：{0}'
            StartupTitle = '起動と常駐'
            StartupOn = 'スタートアップ：有効'
            StartupOff = 'スタートアップ：無効'
            EnableStartup = '自動起動を有効化'
            DisableStartup = '自動起動を無効化'
            StartupEnabledNotice = '自動起動を有効にしました。'
            StartupDisabledNotice = '自動起動を無効にしました。'
            StartupChangeFailed = '自動起動設定の変更に失敗しました：{0}'
            StartupNote = 'SpeakFlow はシステムトレイに常駐します。ウィンドウを閉じても終了しません。'
            LanguageTitle = '言語'
            LanguageNote = '言語を変更すると設定が保存され、コントロールパネルが更新されます。'
            PathTitle = 'ポータブル保存先'
            PathNote = '既定では設定と音声はプログラムフォルダーに保存され、別の PC へそのまま移動できます。'
            ConfigFile = '設定ファイル'
            AudioFolder = '音声フォルダー'
            Choose = '選択'
            Open = '開く'
            SavePathSettings = '保存先を保存'
            DefaultConfig = '既定の設定：{0}'
            VersionInfo = 'バージョン'
            AboutLine = 'SpeakFlow v2.0    PowerShell + WinForms    ポータブル版'
            SaveSettings = '保存'
            SettingsSaved = '設定を保存しました。'
            PathSettingsSaved = '保存先設定を保存しました。'
            PathSettingsFailed = '保存先設定の保存に失敗しました：{0}'
            StatusLine = 'トレイ常駐中    状態：{0}    音声：{1}    エンジン：{2}    {3}'
            StartedNotice = 'SpeakFlow を起動しました。テキストを選択して {0} を押すと読み上げます。'
            TextCount = '{0} / 2000 文字'
            NoTextToExport = '音声を書き出す前にテキスト欄へ入力してください。'
            Exporting = '音声を書き出し中'
            ExportDone = '音声を書き出しました'
            ExportSaved = '音声を保存しました：{0}'
            ExportFailed = '音声の書き出しに失敗しました：{0}'
        }
    }
}

function Get-UiText {
    param(
        [Parameter(Mandatory)][string]$Key,
        [object[]]$Args = @()
    )

    $maps = Get-UiTextMap
    $language = Resolve-LanguageCode -LanguageCode $script:CurrentLanguage
    $text = $null
    if ($maps.ContainsKey($language) -and $maps[$language].ContainsKey($Key)) {
        $text = $maps[$language][$Key]
    }
    elseif ($maps['zh-CN'].ContainsKey($Key)) {
        $text = $maps['zh-CN'][$Key]
    }
    else {
        $text = $Key
    }

    if ($Args -and $Args.Count -gt 0) {
        return ($text -f $Args)
    }

    return $text
}

function Get-LanguageDisplayName {
    param([string]$LanguageCode)

    $language = Get-LanguageDefinitions | Where-Object { $_.Code -eq (Resolve-LanguageCode -LanguageCode $LanguageCode) } | Select-Object -First 1
    if ($language) {
        return $language.DisplayName
    }

    return '简体中文'
}

function Get-LanguageCodeFromDisplayName {
    param([string]$DisplayName)

    if ([string]::IsNullOrWhiteSpace($DisplayName)) {
        return $null
    }

    $language = Get-LanguageDefinitions | Where-Object { $_.DisplayName -eq $DisplayName } | Select-Object -First 1
    if ($language) {
        return $language.Code
    }

    return $null
}

function Set-CurrentLanguage {
    param(
        [string]$LanguageCode,
        [switch]$Persist,
        [switch]$RefreshControlPanel
    )

    $previousTextInput = $null
    $shouldRestoreTextInput = $false
    if ($RefreshControlPanel -and $script:TextInputBox) {
        $previousTextInput = $script:TextInputBox.Text
        $shouldRestoreTextInput = -not (Test-IsDefaultTextInputText -Text $previousTextInput)
    }

    $script:CurrentLanguage = Resolve-LanguageCode -LanguageCode $LanguageCode
    if ($Persist) {
        Save-Config
    }

    if ($RefreshControlPanel -and $script:ControlPanel -and -not $script:ControlPanel.IsDisposed) {
        $oldPanel = $script:ControlPanel
        $script:ControlPanel = $null
        try { $oldPanel.Dispose() } catch {}
        Show-ControlPanel
        if ($shouldRestoreTextInput -and $script:TextInputBox) {
            $script:TextInputBox.Text = $previousTextInput
            Update-TextInputCount
        }
    }
    else {
        Update-HotkeyUi
        Update-ControlPanelState
    }
}

function Resolve-AppPath {
    param(
        [string]$Path,
        [Parameter(Mandatory)][string]$DefaultPath
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        $Path = $DefaultPath
    }

    $expanded = [Environment]::ExpandEnvironmentVariables($Path.Trim())
    if (-not [System.IO.Path]::IsPathRooted($expanded)) {
        $expanded = Join-Path $script:AppRoot $expanded
    }

    return [System.IO.Path]::GetFullPath($expanded)
}

function Add-ConfigReadWarning {
    param([string]$Message)

    if ([string]::IsNullOrWhiteSpace($Message)) {
        return
    }

    if ([string]::IsNullOrWhiteSpace($script:ConfigReadWarning)) {
        $script:ConfigReadWarning = $Message
        return
    }

    if ($script:ConfigReadWarning.IndexOf($Message, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        $script:ConfigReadWarning = "$($script:ConfigReadWarning)`n$Message"
    }
}

function Get-FullPathSafe {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $null
    }

    try {
        return [System.IO.Path]::GetFullPath($Path)
    }
    catch {
        return $null
    }
}

function Test-IsPathInAppRoot {
    param([string]$Path)

    $fullPath = Get-FullPathSafe -Path $Path
    $appRoot = Get-FullPathSafe -Path $script:AppRoot
    if (-not $fullPath -or -not $appRoot) {
        return $false
    }

    $fullPath = $fullPath.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $appRoot = $appRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if ($fullPath.Equals($appRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $true
    }

    $appRootWithSlash = $appRoot + [System.IO.Path]::DirectorySeparatorChar
    return $fullPath.StartsWith($appRootWithSlash, [System.StringComparison]::OrdinalIgnoreCase)
}

function Test-ConfiguredPathCanStay {
    param([string]$ResolvedPath)

    if ([string]::IsNullOrWhiteSpace($ResolvedPath)) {
        return $false
    }

    if (Test-IsPathInAppRoot -Path $ResolvedPath) {
        return $true
    }

    if (Test-Path -LiteralPath $ResolvedPath) {
        return $true
    }

    $parent = Split-Path -Parent $ResolvedPath
    return (-not [string]::IsNullOrWhiteSpace($parent) -and (Test-Path -LiteralPath $parent))
}

function Resolve-PortablePathSetting {
    param(
        [string]$ConfiguredPath,
        [Parameter(Mandatory)][string]$DefaultPath,
        [Parameter(Mandatory)][string]$Label
    )

    $resolvedPath = Resolve-AppPath -Path $ConfiguredPath -DefaultPath $DefaultPath
    if (Test-ConfiguredPathCanStay -ResolvedPath $resolvedPath) {
        return $resolvedPath
    }

    $script:ShouldSaveConfigAfterStartup = $true
    Add-ConfigReadWarning -Message "检测到 $Label 指向其他电脑或当前不可访问的位置，已自动改用当前程序目录下的默认路径。"
    return [System.IO.Path]::GetFullPath($DefaultPath)
}

function Resolve-ConfigPath {
    $configPath = $script:DefaultConfigPath
    $script:ConfigPathCameFromPointer = $false
    if (Test-Path -LiteralPath $script:ConfigPointerPath) {
        try {
            $pointer = Get-Content -Raw -LiteralPath $script:ConfigPointerPath | ConvertFrom-Json
            if ($pointer -and -not [string]::IsNullOrWhiteSpace($pointer.ConfigPath)) {
                $configPath = Resolve-PortablePathSetting -ConfiguredPath ([string]$pointer.ConfigPath) -DefaultPath $script:DefaultConfigPath -Label '配置文件位置'
                $defaultConfig = [System.IO.Path]::GetFullPath($script:DefaultConfigPath)
                $script:ConfigPathCameFromPointer = -not $configPath.Equals($defaultConfig, [System.StringComparison]::OrdinalIgnoreCase)
            }
        }
        catch {
            Add-ConfigReadWarning -Message "$($script:ConfigPointerPath) 无法读取，已改用程序目录 config.json。"
        }
    }

    return $configPath
}

function Save-ConfigPointer {
    try {
        $defaultConfig = [System.IO.Path]::GetFullPath($script:DefaultConfigPath)
        $currentConfig = [System.IO.Path]::GetFullPath($script:ConfigPath)
        if ($currentConfig.Equals($defaultConfig, [System.StringComparison]::OrdinalIgnoreCase)) {
            if (Test-Path -LiteralPath $script:ConfigPointerPath) {
                Remove-Item -LiteralPath $script:ConfigPointerPath -Force
            }
            return
        }

        $pointer = [ordered]@{
            ConfigPath = $script:ConfigPath
            UpdatedAt = (Get-Date).ToString('s')
        }
        $pointer | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $script:ConfigPointerPath -Encoding UTF8
    }
    catch {
        Show-Notice -Message "保存配置文件位置失败：$($_.Exception.Message)" -Icon Error
    }
}

function Apply-PathSettingsFromConfig {
    param(
        $Config,
        [switch]$SkipConfigPath
    )

    if ($Config -and $Config.Paths) {
        if (-not $SkipConfigPath -and -not [string]::IsNullOrWhiteSpace($Config.Paths.ConfigPath)) {
            $script:ConfigPath = Resolve-PortablePathSetting -ConfiguredPath ([string]$Config.Paths.ConfigPath) -DefaultPath $script:DefaultConfigPath -Label '配置文件路径'
        }
        if (-not [string]::IsNullOrWhiteSpace($Config.Paths.AudioExportRoot)) {
            $script:AudioExportRoot = Resolve-PortablePathSetting -ConfiguredPath ([string]$Config.Paths.AudioExportRoot) -DefaultPath $script:DefaultAudioExportRoot -Label '音频保存路径'
        }
        $script:CacheRoot = $script:DefaultCacheRoot
    }
}

function Read-Config {
    $script:ConfigPath = Resolve-ConfigPath
    $configPath = $script:ConfigPath
    $readFromLegacyAppData = $false
    if (-not (Test-Path -LiteralPath $configPath) -and (Test-Path -LiteralPath $script:LegacyAppDataConfigPath)) {
        $configPath = $script:LegacyAppDataConfigPath
        $readFromLegacyAppData = $true
        Add-ConfigReadWarning -Message "已从旧 AppData 配置读取设置。后续保存会写入程序目录或你设置的配置路径：$($script:ConfigPath)"
    }

    if (-not (Test-Path -LiteralPath $configPath)) {
        return [pscustomobject]@{
            VoiceName = $null
            VoiceKey = $null
            VoiceEngine = $null
            Language = 'zh-CN'
            Hotkeys = $null
            Paths = $null
        }
    }

    try {
        $config = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json
        $defaultConfig = [System.IO.Path]::GetFullPath($script:DefaultConfigPath)
        $resolvedConfigPath = [System.IO.Path]::GetFullPath($script:ConfigPath)
        $skipConfigPathFromFile = $readFromLegacyAppData -or (-not $script:ConfigPathCameFromPointer -and $resolvedConfigPath.Equals($defaultConfig, [System.StringComparison]::OrdinalIgnoreCase))
        if ($skipConfigPathFromFile -and $config.Paths -and -not [string]::IsNullOrWhiteSpace($config.Paths.ConfigPath)) {
            $configuredConfigPath = Resolve-AppPath -Path ([string]$config.Paths.ConfigPath) -DefaultPath $script:DefaultConfigPath
            if (-not $configuredConfigPath.Equals($resolvedConfigPath, [System.StringComparison]::OrdinalIgnoreCase)) {
                $script:ShouldSaveConfigAfterStartup = $true
            }
        }
        Apply-PathSettingsFromConfig -Config $config -SkipConfigPath:$skipConfigPathFromFile
        return $config
    }
    catch {
        Add-ConfigReadWarning -Message "$configPath 无法读取，已使用默认语音。"
        return [pscustomobject]@{
            VoiceName = $null
            VoiceKey = $null
            VoiceEngine = $null
            Language = 'zh-CN'
            Hotkeys = $null
            Paths = $null
        }
    }
}

function Save-Config {
    $config = [ordered]@{
        VoiceName = $script:CurrentVoiceName
        VoiceKey = $script:CurrentVoiceKey
        VoiceEngine = $script:CurrentVoiceEngine
        Language = $script:CurrentLanguage
        Hotkeys = $script:ConfiguredHotkeys
        Paths = [ordered]@{
            ConfigPath = $script:ConfigPath
            AudioExportRoot = $script:AudioExportRoot
            CacheRoot = $script:CacheRoot
        }
        UpdatedAt = (Get-Date).ToString('s')
    }

    try {
        Ensure-Directory -Path (Split-Path -Parent $script:ConfigPath) | Out-Null
        $config | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $script:ConfigPath -Encoding UTF8
        Save-ConfigPointer
    }
    catch {
        Show-Notice -Message "保存语音设置失败：$($_.Exception.Message)" -Icon Error
    }
}

function Get-EdgeVoiceRecords {
    $edgeVoices = @(
        [pscustomobject]@{ ShortName = 'zh-CN-XiaoxiaoNeural'; FriendlyName = 'Microsoft Xiaoxiao Neural'; Culture = 'zh-CN'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-CN-XiaoyiNeural'; FriendlyName = 'Microsoft Xiaoyi Neural'; Culture = 'zh-CN'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-CN-YunjianNeural'; FriendlyName = 'Microsoft Yunjian Neural'; Culture = 'zh-CN'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'zh-CN-YunxiNeural'; FriendlyName = 'Microsoft Yunxi Neural'; Culture = 'zh-CN'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'zh-CN-YunxiaNeural'; FriendlyName = 'Microsoft Yunxia Neural'; Culture = 'zh-CN'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'zh-CN-YunyangNeural'; FriendlyName = 'Microsoft Yunyang Neural'; Culture = 'zh-CN'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'zh-CN-liaoning-XiaobeiNeural'; FriendlyName = 'Microsoft Xiaobei Neural'; Culture = 'zh-CN-liaoning'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-CN-shaanxi-XiaoniNeural'; FriendlyName = 'Microsoft Xiaoni Neural'; Culture = 'zh-CN-shaanxi'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-HK-HiuGaaiNeural'; FriendlyName = 'Microsoft HiuGaai Neural'; Culture = 'zh-HK'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-HK-HiuMaanNeural'; FriendlyName = 'Microsoft HiuMaan Neural'; Culture = 'zh-HK'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-HK-WanLungNeural'; FriendlyName = 'Microsoft WanLung Neural'; Culture = 'zh-HK'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'zh-TW-HsiaoChenNeural'; FriendlyName = 'Microsoft HsiaoChen Neural'; Culture = 'zh-TW'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-TW-HsiaoYuNeural'; FriendlyName = 'Microsoft HsiaoYu Neural'; Culture = 'zh-TW'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'zh-TW-YunJheNeural'; FriendlyName = 'Microsoft YunJhe Neural'; Culture = 'zh-TW'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'en-US-AriaNeural'; FriendlyName = 'Microsoft Aria Neural'; Culture = 'en-US'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'en-US-JennyNeural'; FriendlyName = 'Microsoft Jenny Neural'; Culture = 'en-US'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'en-US-GuyNeural'; FriendlyName = 'Microsoft Guy Neural'; Culture = 'en-US'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'en-US-DavisNeural'; FriendlyName = 'Microsoft Davis Neural'; Culture = 'en-US'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'en-US-JaneNeural'; FriendlyName = 'Microsoft Jane Neural'; Culture = 'en-US'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'en-US-JasonNeural'; FriendlyName = 'Microsoft Jason Neural'; Culture = 'en-US'; Gender = 'Male' },
        [pscustomobject]@{ ShortName = 'en-US-NancyNeural'; FriendlyName = 'Microsoft Nancy Neural'; Culture = 'en-US'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'en-GB-SoniaNeural'; FriendlyName = 'Microsoft Sonia Neural'; Culture = 'en-GB'; Gender = 'Female' },
        [pscustomobject]@{ ShortName = 'en-GB-RyanNeural'; FriendlyName = 'Microsoft Ryan Neural'; Culture = 'en-GB'; Gender = 'Male' }
    )

    @(
        $edgeVoices | ForEach-Object {
            [pscustomobject]@{
                Engine = 'Edge'
                Key = "Edge|$($_.ShortName)"
                Name = $_.ShortName
                DisplayName = "$($_.FriendlyName) ($($_.Culture), Edge在线)"
                Culture = $_.Culture
                Gender = $_.Gender
                Id = $_.ShortName
            }
        }
    )
}

function Get-InstalledVoiceRecords {
    $voices = @(
        $script:Synth.GetInstalledVoices() |
            Where-Object { $_.Enabled } |
            ForEach-Object {
                $name = $_.VoiceInfo.Name
                [pscustomobject]@{
                    Engine = 'SAPI'
                    Key = "SAPI|$name"
                    Name = $name
                    DisplayName = "$name (SAPI)"
                    Culture = $_.VoiceInfo.Culture.Name
                    Gender = $_.VoiceInfo.Gender.ToString()
                    Id = $name
                }
            }
    )

    try {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime -ErrorAction Stop
        [Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime] | Out-Null
        $oneCoreVoices = @(
            [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices |
                ForEach-Object {
                    $id = $_.Id
                    $name = $_.DisplayName
                    [pscustomobject]@{
                        Engine = 'OneCore'
                        Key = "OneCore|$id"
                        Name = $name
                        DisplayName = "$name ($($_.Language), OneCore)"
                        Culture = $_.Language
                        Gender = $_.Gender.ToString()
                        Id = $id
                        NativeVoice = $_
                    }
                }
        )
        $voices += $oneCoreVoices
    }
    catch {
        $script:OneCoreVoiceWarning = "Windows OneCore 语音枚举失败：$($_.Exception.Message)"
    }

    $voices += Get-EdgeVoiceRecords

    @($voices | Sort-Object Culture, Engine, Name)
}

function Resolve-VoiceRecord {
    param(
        [string]$ConfiguredVoiceKey,
        [string]$ConfiguredVoiceName
    )

    if (-not [string]::IsNullOrWhiteSpace($ConfiguredVoiceKey)) {
        $configuredVoice = $script:Voices | Where-Object { $_.Key -eq $ConfiguredVoiceKey } | Select-Object -First 1
        if ($configuredVoice) {
            return $configuredVoice
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($ConfiguredVoiceName)) {
        $configuredVoice = $script:Voices | Where-Object { $_.Name -eq $ConfiguredVoiceName } | Select-Object -First 1
        if ($configuredVoice) {
            return $configuredVoice
        }
    }

    $huihuiVoice = $script:Voices | Where-Object { $_.Name -eq 'Microsoft Huihui Desktop' } | Select-Object -First 1
    if ($huihuiVoice) {
        return $huihuiVoice
    }

    $oneCoreZhVoice = $script:Voices | Where-Object { $_.Engine -eq 'OneCore' -and $_.Culture -eq 'zh-CN' } | Select-Object -First 1
    if ($oneCoreZhVoice) {
        return $oneCoreZhVoice
    }

    $zhVoice = $script:Voices | Where-Object { $_.Engine -ne 'Edge' -and $_.Culture -eq 'zh-CN' } | Select-Object -First 1
    if ($zhVoice) {
        return $zhVoice
    }

    $localVoice = $script:Voices | Where-Object { $_.Engine -ne 'Edge' } | Select-Object -First 1
    if ($localVoice) {
        return $localVoice
    }

    if ($script:Voices.Count -gt 0) {
        return $script:Voices[0]
    }

    return $null
}

function Update-VoiceMenuChecks {
    if (-not $script:VoiceMenu) {
        return
    }

    foreach ($item in $script:VoiceMenu.DropDownItems) {
        if ($item.Tag) {
            $item.Checked = ([string]$item.Tag -eq $script:CurrentVoiceKey)
        }
    }
}

function Set-CurrentVoice {
    param(
        [string]$VoiceKey,
        [string]$VoiceName,
        [switch]$Persist,
        [switch]$Quiet
    )

    $voice = $null
    if (-not [string]::IsNullOrWhiteSpace($VoiceKey)) {
        $voice = $script:Voices | Where-Object { $_.Key -eq $VoiceKey } | Select-Object -First 1
    }
    elseif (-not [string]::IsNullOrWhiteSpace($VoiceName)) {
        $voice = $script:Voices | Where-Object { $_.Name -eq $VoiceName } | Select-Object -First 1
    }

    if (-not $voice) {
        return
    }

    try {
        if ($voice.Engine -eq 'SAPI') {
            $script:Synth.SelectVoice($voice.Name)
        }

        $script:CurrentVoiceName = $voice.Name
        $script:CurrentVoiceKey = $voice.Key
        $script:CurrentVoiceEngine = $voice.Engine
        Update-VoiceMenuChecks
        Update-ControlPanelState

        if ($Persist) {
            Save-Config
        }

        if (-not $Quiet) {
            Show-Notice -Message "已切换语音：$($voice.DisplayName)"
        }
    }
    catch {
        Show-Notice -Message "切换语音失败：$($_.Exception.Message)" -Icon Error
    }
}

function Invoke-ClipboardOperation {
    param(
        [Parameter(Mandatory)]
        [scriptblock]$Operation,

        [int]$Attempts = 12
    )

    $lastError = $null
    for ($i = 0; $i -lt $Attempts; $i++) {
        try {
            return & $Operation
        }
        catch {
            $lastError = $_
            Start-Sleep -Milliseconds 60
        }
    }

    throw $lastError
}

function Get-ClipboardTextSafe {
    Invoke-ClipboardOperation -Operation {
        if ([System.Windows.Forms.Clipboard]::ContainsText([System.Windows.Forms.TextDataFormat]::UnicodeText)) {
            return [System.Windows.Forms.Clipboard]::GetText([System.Windows.Forms.TextDataFormat]::UnicodeText)
        }

        return ''
    }
}

function Update-LastExternalWindow {
    $foregroundWindow = [SpeakFlowNativeHotkey]::GetForegroundWindow()
    if ($foregroundWindow -eq [IntPtr]::Zero) {
        return
    }

    $foregroundProcessId = [uint32]0
    [SpeakFlowNativeHotkey]::GetWindowThreadProcessId($foregroundWindow, [ref]$foregroundProcessId) | Out-Null
    if ([int]$foregroundProcessId -ne $script:ThisProcessId) {
        $script:LastExternalWindowHandle = $foregroundWindow
    }
}

function Focus-LastExternalWindow {
    if ($script:LastExternalWindowHandle -eq [IntPtr]::Zero) {
        return $false
    }

    [SpeakFlowNativeHotkey]::SetForegroundWindow($script:LastExternalWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 250
    return $true
}

function Send-CopyKeystroke {
    $vkControl = [byte]0x11
    $vkC = [byte]0x43
    $keyUp = [uint32]0x0002

    [SpeakFlowNativeHotkey]::keybd_event($vkControl, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 30
    [SpeakFlowNativeHotkey]::keybd_event($vkC, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 30
    [SpeakFlowNativeHotkey]::keybd_event($vkC, 0, $keyUp, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 30
    [SpeakFlowNativeHotkey]::keybd_event($vkControl, 0, $keyUp, [UIntPtr]::Zero)
}

function Wait-WinRtOperation {
    param(
        [Parameter(Mandatory)]
        $Operation,

        [Parameter(Mandatory)]
        [type]$ResultType
    )

    $method = [System.WindowsRuntimeSystemExtensions].GetMethods() |
        Where-Object {
            $_.Name -eq 'AsTask' -and
            $_.IsGenericMethodDefinition -and
            $_.GetGenericArguments().Count -eq 1 -and
            $_.GetParameters().Count -eq 1
        } |
        Select-Object -First 1

    $task = $method.MakeGenericMethod($ResultType).Invoke($null, @($Operation))
    $task.Wait()
    return $task.Result
}

function Get-SpeechTempDirectory {
    $soundDir = Ensure-Directory -Path $script:CacheRoot

    Get-ChildItem -LiteralPath $soundDir -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in @('.wav', '.mp3') -and $_.LastWriteTime -lt (Get-Date).AddHours(-2) } |
        Remove-Item -Force -ErrorAction SilentlyContinue

    return $soundDir
}

function Get-AudioExportDirectory {
    Ensure-Directory -Path $script:AudioExportRoot
}

function Get-MciErrorMessage {
    param([Parameter(Mandatory)][int]$ErrorCode)

    $builder = [System.Text.StringBuilder]::new(256)
    if ([SpeakFlowNativeHotkey]::mciGetErrorString($ErrorCode, $builder, $builder.Capacity)) {
        return $builder.ToString()
    }

    return "MCI 错误码 $ErrorCode"
}

function Invoke-MciCommand {
    param([Parameter(Mandatory)][string]$Command)

    $errorCode = [SpeakFlowNativeHotkey]::mciSendString($Command, $null, 0, [IntPtr]::Zero)
    if ($errorCode -ne 0) {
        throw (Get-MciErrorMessage -ErrorCode $errorCode)
    }
}

function Close-MciAudio {
    if ($script:CurrentMciAlias) {
        $alias = $script:CurrentMciAlias
        $script:CurrentMciAlias = $null
        try { Invoke-MciCommand -Command "stop $alias" } catch {}
        try { Invoke-MciCommand -Command "close $alias" } catch {}
    }
}

function Start-MciAudioFile {
    param([Parameter(Mandatory)][string]$FilePath)

    Close-MciAudio
    $alias = 'speakFlow' + ([guid]::NewGuid().ToString('N'))
    $escapedPath = $FilePath -replace '"', '""'
    Invoke-MciCommand -Command "open `"$escapedPath`" type mpegvideo alias $alias"
    $script:CurrentMciAlias = $alias
    Invoke-MciCommand -Command "play $alias"
}

function Clear-OneCoreSound {
    Close-MciAudio

    if ($script:CurrentSoundPlayer) {
        try { $script:CurrentSoundPlayer.Stop() } catch {}
        try { $script:CurrentSoundPlayer.Dispose() } catch {}
        $script:CurrentSoundPlayer = $null
    }

    if ($script:CurrentSoundFile -and (Test-Path -LiteralPath $script:CurrentSoundFile)) {
        try { Remove-Item -LiteralPath $script:CurrentSoundFile -Force } catch {}
        $script:CurrentSoundFile = $null
    }
}

function Speak-TextWithOneCore {
    param([Parameter(Mandatory)][string]$Text)

    Add-Type -AssemblyName System.Runtime.WindowsRuntime -ErrorAction Stop
    [Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime] | Out-Null
    [Windows.Media.SpeechSynthesis.SpeechSynthesisStream, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime] | Out-Null
    [Windows.Storage.Streams.DataReader, Windows.Storage.Streams, ContentType=WindowsRuntime] | Out-Null

    $voice = $script:Voices | Where-Object { $_.Key -eq $script:CurrentVoiceKey } | Select-Object -First 1
    if (-not $voice) {
        throw '当前 OneCore 语音不存在。'
    }

    Clear-OneCoreSound

    $synthesizer = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::new()
    $synthesizer.Voice = $voice.NativeVoice
    $streamOperation = $synthesizer.SynthesizeTextToStreamAsync($Text)
    $stream = Wait-WinRtOperation -Operation $streamOperation -ResultType ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])

    $reader = [Windows.Storage.Streams.DataReader]::new($stream)
    $loadOperation = $reader.LoadAsync([uint32]$stream.Size)
    [void](Wait-WinRtOperation -Operation $loadOperation -ResultType ([uint32]))

    $bytes = New-Object byte[] ([int]$stream.Size)
    $reader.ReadBytes($bytes)

    $soundDir = Get-SpeechTempDirectory
    $soundFile = Join-Path $soundDir ("speech-{0}.wav" -f ([guid]::NewGuid().ToString('N')))
    [System.IO.File]::WriteAllBytes($soundFile, $bytes)

    $player = [System.Media.SoundPlayer]::new($soundFile)
    $player.Load()
    $script:CurrentSoundPlayer = $player
    $script:CurrentSoundFile = $soundFile
    $player.Play()
}

function Export-TextWithOneCoreToFile {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$FilePath
    )

    Add-Type -AssemblyName System.Runtime.WindowsRuntime -ErrorAction Stop
    [Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime] | Out-Null
    [Windows.Media.SpeechSynthesis.SpeechSynthesisStream, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime] | Out-Null
    [Windows.Storage.Streams.DataReader, Windows.Storage.Streams, ContentType=WindowsRuntime] | Out-Null

    $voice = $script:Voices | Where-Object { $_.Key -eq $script:CurrentVoiceKey } | Select-Object -First 1
    if (-not $voice) {
        throw '当前 OneCore 语音不存在。'
    }

    $synthesizer = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::new()
    $synthesizer.Voice = $voice.NativeVoice
    $streamOperation = $synthesizer.SynthesizeTextToStreamAsync($Text)
    $stream = Wait-WinRtOperation -Operation $streamOperation -ResultType ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])

    $reader = [Windows.Storage.Streams.DataReader]::new($stream)
    $loadOperation = $reader.LoadAsync([uint32]$stream.Size)
    [void](Wait-WinRtOperation -Operation $loadOperation -ResultType ([uint32]))

    $bytes = New-Object byte[] ([int]$stream.Size)
    $reader.ReadBytes($bytes)
    [System.IO.File]::WriteAllBytes($FilePath, $bytes)
}

function Export-TextWithSapiToFile {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$FilePath
    )

    $exportSynth = [System.Speech.Synthesis.SpeechSynthesizer]::new()
    try {
        if (-not [string]::IsNullOrWhiteSpace($script:CurrentVoiceName)) {
            $exportSynth.SelectVoice($script:CurrentVoiceName)
        }

        $exportSynth.SetOutputToWaveFile($FilePath)
        $exportSynth.Speak($Text)
    }
    finally {
        try { $exportSynth.SetOutputToNull() } catch {}
        $exportSynth.Dispose()
    }
}

function Get-AudioExportExtension {
    if ($script:CurrentVoiceEngine -eq 'Edge') {
        return '.mp3'
    }

    return '.wav'
}

function Export-TextToAudioFile {
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$FilePath
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        throw '没有可导出的文本。'
    }

    $targetDir = Split-Path -Parent $FilePath
    if (-not [string]::IsNullOrWhiteSpace($targetDir)) {
        Ensure-Directory -Path $targetDir | Out-Null
    }

    if ($script:CurrentVoiceEngine -eq 'Edge') {
        $voice = $script:Voices | Where-Object { $_.Key -eq $script:CurrentVoiceKey } | Select-Object -First 1
        if (-not $voice) {
            throw '当前 Edge 在线语音不存在。'
        }

        $tempFile = Invoke-EdgeTtsToFile -Text $Text -Voice $voice
        Copy-Item -LiteralPath $tempFile -Destination $FilePath -Force
    }
    elseif ($script:CurrentVoiceEngine -eq 'OneCore') {
        Export-TextWithOneCoreToFile -Text $Text -FilePath $FilePath
    }
    else {
        Export-TextWithSapiToFile -Text $Text -FilePath $FilePath
    }
}

function Get-EdgeTtsTimestamp {
    return (Get-Date).ToUniversalTime().ToString('ddd MMM dd yyyy HH:mm:ss', [System.Globalization.CultureInfo]::InvariantCulture) + ' GMT+0000 (Coordinated Universal Time)'
}

function New-EdgeTtsMuid {
    return [guid]::NewGuid().ToString('N').ToUpperInvariant()
}

function New-EdgeTtsSecMsGec {
    $windowsEpochSeconds = 11644473600
    $secondsPerWindow = 300
    $ticksPerSecond = 10000000

    [Int64]$seconds = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + $windowsEpochSeconds
    $seconds -= $seconds % $secondsPerWindow
    [Int64]$windowsFileTimeTicks = $seconds * $ticksPerSecond
    $payload = "$windowsFileTimeTicks$($script:EdgeTtsTrustedClientToken)"

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash([System.Text.Encoding]::ASCII.GetBytes($payload))
        return -join ($hash | ForEach-Object { $_.ToString('X2') })
    }
    finally {
        $sha.Dispose()
    }
}

function ConvertTo-SsmlText {
    param([string]$Text)

    if ($null -eq $Text) {
        return ''
    }

    return [System.Security.SecurityElement]::Escape($Text)
}

function Wait-EdgeTtsTask {
    param(
        [Parameter(Mandatory)]
        $Task,

        [int]$TimeoutMs = 30000,

        [string]$OperationName = 'Edge 在线语音请求'
    )

    try {
        $completed = $Task.Wait($TimeoutMs)
    }
    catch {
        throw "$OperationName 失败：$($_.Exception.GetBaseException().Message)"
    }

    if (-not $completed) {
        throw "$OperationName 超时。"
    }

    if ($Task.IsFaulted) {
        throw $Task.Exception.GetBaseException().Message
    }

    if ($Task.IsCanceled) {
        throw "$OperationName 已取消。"
    }

    return $Task
}

function New-EdgeRandomBytes {
    param([Parameter(Mandatory)][int]$Count)

    $bytes = New-Object byte[] $Count
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }
    return $bytes
}

function Read-ExactBytes {
    param(
        [Parameter(Mandatory)]
        [System.IO.Stream]$Stream,

        [Parameter(Mandatory)]
        [int]$Count
    )

    $buffer = New-Object byte[] $Count
    $offset = 0
    while ($offset -lt $Count) {
        $read = $Stream.Read($buffer, $offset, $Count - $offset)
        if ($read -le 0) {
            throw 'Edge 在线语音连接已断开。'
        }
        $offset += $read
    }

    return $buffer
}

function Read-EdgeHttpHeader {
    param([Parameter(Mandatory)][System.IO.Stream]$Stream)

    $memory = [System.IO.MemoryStream]::new()
    $recent = New-Object 'System.Collections.Generic.Queue[byte]'

    while ($true) {
        $value = $Stream.ReadByte()
        if ($value -lt 0) {
            throw 'Edge 在线语音握手没有返回完整响应。'
        }

        $byte = [byte]$value
        $memory.WriteByte($byte)
        $recent.Enqueue($byte)
        while ($recent.Count -gt 4) {
            [void]$recent.Dequeue()
        }

        if ($recent.Count -eq 4) {
            $tail = $recent.ToArray()
            if ($tail[0] -eq 13 -and $tail[1] -eq 10 -and $tail[2] -eq 13 -and $tail[3] -eq 10) {
                break
            }
        }
    }

    return [System.Text.Encoding]::ASCII.GetString($memory.ToArray())
}

function ConvertTo-BigEndianBytes {
    param(
        [Parameter(Mandatory)]
        [UInt64]$Value,

        [Parameter(Mandatory)]
        [int]$ByteCount
    )

    $bytes = [BitConverter]::GetBytes($Value)
    if ([BitConverter]::IsLittleEndian) {
        [Array]::Reverse($bytes)
    }

    return $bytes[($bytes.Length - $ByteCount)..($bytes.Length - 1)]
}

function ConvertFrom-BigEndianBytes {
    param([Parameter(Mandatory)][byte[]]$Bytes)

    $buffer = New-Object byte[] 8
    [Array]::Copy($Bytes, 0, $buffer, 8 - $Bytes.Length, $Bytes.Length)
    if ([BitConverter]::IsLittleEndian) {
        [Array]::Reverse($buffer)
    }

    return [BitConverter]::ToUInt64($buffer, 0)
}

function Connect-EdgeTtsWebSocket {
    param([Parameter(Mandatory)][Uri]$Uri)

    $hostName = $Uri.Host
    $tcpClient = [System.Net.Sockets.TcpClient]::new()
    $sslStream = $null

    try {
        $connectTask = $tcpClient.ConnectAsync($hostName, 443)
        [void](Wait-EdgeTtsTask -Task $connectTask -TimeoutMs 20000 -OperationName '连接 Edge 在线语音服务')

        $sslStream = [System.Net.Security.SslStream]::new($tcpClient.GetStream(), $false)
        $sslStream.AuthenticateAsClient($hostName)

        $webSocketKey = [Convert]::ToBase64String((New-EdgeRandomBytes -Count 16))
        $requestLines = @(
            "GET $($Uri.PathAndQuery) HTTP/1.1",
            "Host: $hostName",
            'Connection: Upgrade',
            'Upgrade: websocket',
            'Pragma: no-cache',
            'Cache-Control: no-cache',
            'Sec-WebSocket-Version: 13',
            "Sec-WebSocket-Key: $webSocketKey",
            'Origin: chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold',
            'User-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0',
            'Accept-Language: en-US,en;q=0.9',
            "Cookie: muid=$(New-EdgeTtsMuid);",
            '',
            ''
        )
        $request = $requestLines -join "`r`n"
        $requestBytes = [System.Text.Encoding]::ASCII.GetBytes($request)
        $sslStream.Write($requestBytes, 0, $requestBytes.Length)
        $sslStream.Flush()

        $responseHeader = Read-EdgeHttpHeader -Stream $sslStream
        $statusLine = ($responseHeader -split "`r`n")[0]
        if ($statusLine -notmatch '^HTTP/\d+\.\d+\s+101\s') {
            throw "Edge 在线语音 WebSocket 握手失败：$statusLine"
        }

        return [pscustomobject]@{
            Client = $tcpClient
            Stream = $sslStream
        }
    }
    catch {
        if ($sslStream) {
            try { $sslStream.Dispose() } catch {}
        }
        if ($tcpClient) {
            try { $tcpClient.Dispose() } catch {}
        }
        throw
    }
}

function Send-EdgeWebSocketFrame {
    param(
        [Parameter(Mandatory)]
        [System.IO.Stream]$Stream,

        [Parameter(Mandatory)]
        [int]$Opcode,

        [byte[]]$Payload = @()
    )

    $header = [System.Collections.Generic.List[byte]]::new()
    $header.Add([byte](0x80 -bor ($Opcode -band 0x0F)))
    $length = [UInt64]$Payload.Length

    if ($length -le 125) {
        $header.Add([byte](0x80 -bor [byte]$length))
    }
    elseif ($length -le 65535) {
        $header.Add([byte](0x80 -bor 126))
        $header.AddRange([byte[]](ConvertTo-BigEndianBytes -Value $length -ByteCount 2))
    }
    else {
        $header.Add([byte](0x80 -bor 127))
        $header.AddRange([byte[]](ConvertTo-BigEndianBytes -Value $length -ByteCount 8))
    }

    $mask = New-EdgeRandomBytes -Count 4
    $maskedPayload = New-Object byte[] $Payload.Length
    for ($i = 0; $i -lt $Payload.Length; $i++) {
        $maskedPayload[$i] = [byte]($Payload[$i] -bxor $mask[$i % 4])
    }

    $headerBytes = $header.ToArray()
    $Stream.Write($headerBytes, 0, $headerBytes.Length)
    $Stream.Write($mask, 0, $mask.Length)
    if ($maskedPayload.Length -gt 0) {
        $Stream.Write($maskedPayload, 0, $maskedPayload.Length)
    }
    $Stream.Flush()
}

function Send-EdgeTtsTextMessage {
    param(
        [Parameter(Mandatory)]
        [System.IO.Stream]$Stream,

        [Parameter(Mandatory)]
        [string]$Message
    )

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Message)
    Send-EdgeWebSocketFrame -Stream $Stream -Opcode 1 -Payload $bytes
}

function Receive-EdgeWebSocketMessage {
    param([Parameter(Mandatory)][System.IO.Stream]$Stream)

    $messageStream = [System.IO.MemoryStream]::new()
    $messageOpcode = $null

    while ($true) {
        $header = Read-ExactBytes -Stream $Stream -Count 2
        $fin = (($header[0] -band 0x80) -ne 0)
        $opcode = $header[0] -band 0x0F
        $masked = (($header[1] -band 0x80) -ne 0)
        [UInt64]$length = $header[1] -band 0x7F

        if ($length -eq 126) {
            $length = ConvertFrom-BigEndianBytes -Bytes (Read-ExactBytes -Stream $Stream -Count 2)
        }
        elseif ($length -eq 127) {
            $length = ConvertFrom-BigEndianBytes -Bytes (Read-ExactBytes -Stream $Stream -Count 8)
        }

        $mask = $null
        if ($masked) {
            $mask = Read-ExactBytes -Stream $Stream -Count 4
        }

        $payload = if ($length -gt 0) { Read-ExactBytes -Stream $Stream -Count ([int]$length) } else { New-Object byte[] 0 }
        if ($masked -and $payload.Length -gt 0) {
            for ($i = 0; $i -lt $payload.Length; $i++) {
                $payload[$i] = [byte]($payload[$i] -bxor $mask[$i % 4])
            }
        }

        if ($opcode -eq 8) {
            return [pscustomobject]@{ Type = 'Close'; Payload = $payload }
        }

        if ($opcode -eq 9) {
            Send-EdgeWebSocketFrame -Stream $Stream -Opcode 10 -Payload $payload
            continue
        }

        if ($opcode -eq 10) {
            continue
        }

        if ($opcode -eq 1 -or $opcode -eq 2) {
            $messageOpcode = $opcode
        }

        if ($payload.Length -gt 0) {
            $messageStream.Write($payload, 0, $payload.Length)
        }

        if ($fin) {
            $messageType = if ($messageOpcode -eq 1) { 'Text' } elseif ($messageOpcode -eq 2) { 'Binary' } else { 'Unknown' }
            return [pscustomobject]@{
                Type = $messageType
                Payload = $messageStream.ToArray()
            }
        }
    }
}

function Get-EdgeAudioPayloadRange {
    param([Parameter(Mandatory)][byte[]]$Frame)

    if ($Frame.Length -eq 0) {
        return [pscustomobject]@{ Offset = 0; Count = 0 }
    }

    if ($Frame.Length -gt 2) {
        $headerLength = ([int]$Frame[0] * 256) + [int]$Frame[1]
        if ($headerLength -gt 0 -and ($headerLength + 2) -le $Frame.Length) {
            $headerText = [System.Text.Encoding]::UTF8.GetString($Frame, 2, $headerLength)
            if ($headerText -match 'Path:audio') {
                return [pscustomobject]@{
                    Offset = $headerLength + 2
                    Count = $Frame.Length - $headerLength - 2
                }
            }

            if ($headerText -match 'Path:') {
                return [pscustomobject]@{ Offset = 0; Count = 0 }
            }
        }
    }

    for ($i = 0; $i -le ($Frame.Length - 4); $i++) {
        if ($Frame[$i] -eq 13 -and $Frame[$i + 1] -eq 10 -and $Frame[$i + 2] -eq 13 -and $Frame[$i + 3] -eq 10) {
            return [pscustomobject]@{
                Offset = $i + 4
                Count = $Frame.Length - $i - 4
            }
        }
    }

    return [pscustomobject]@{ Offset = 0; Count = $Frame.Length }
}

function Invoke-EdgeTtsToFile {
    param(
        [Parameter(Mandatory)]
        [string]$Text,

        [Parameter(Mandatory)]
        $Voice
    )

    $connectionId = [guid]::NewGuid().ToString('N')
    $secMsGec = New-EdgeTtsSecMsGec
    $uri = [Uri]::new("wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken=$($script:EdgeTtsTrustedClientToken)&ConnectionId=$connectionId&Sec-MS-GEC=$secMsGec&Sec-MS-GEC-Version=$($script:EdgeTtsSecMsGecVersion)")
    $webSocket = $null

    try {
        $webSocket = Connect-EdgeTtsWebSocket -Uri $uri

        $speechConfigJson = '{"context":{"synthesis":{"audio":{"metadataoptions":{"sentenceBoundaryEnabled":"false","wordBoundaryEnabled":"false"},"outputFormat":"' + $script:EdgeTtsOutputFormat + '"}}}}'
        $speechConfigMessage = "X-Timestamp:$(Get-EdgeTtsTimestamp)`r`nContent-Type:application/json; charset=utf-8`r`nPath:speech.config`r`n`r`n$speechConfigJson"
        Send-EdgeTtsTextMessage -Stream $webSocket.Stream -Message $speechConfigMessage

        $escapedText = ConvertTo-SsmlText -Text $Text
        $ssml = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='$($Voice.Culture)'><voice name='$($Voice.Id)'>$escapedText</voice></speak>"
        $ssmlMessage = "X-RequestId:$connectionId`r`nContent-Type:application/ssml+xml`r`nX-Timestamp:$(Get-EdgeTtsTimestamp)Z`r`nPath:ssml`r`n`r`n$ssml"
        Send-EdgeTtsTextMessage -Stream $webSocket.Stream -Message $ssmlMessage

        $audioStream = [System.IO.MemoryStream]::new()
        $turnEnded = $false

        while (-not $turnEnded) {
            $message = Receive-EdgeWebSocketMessage -Stream $webSocket.Stream
            if ($message.Type -eq 'Close') {
                $turnEnded = $true
                continue
            }

            if ($message.Payload.Length -eq 0) {
                continue
            }

            if ($message.Type -eq 'Text') {
                $messageText = [System.Text.Encoding]::UTF8.GetString($message.Payload)
                if ($messageText -match 'Path:turn\.end') {
                    $turnEnded = $true
                }
            }
            elseif ($message.Type -eq 'Binary') {
                $range = Get-EdgeAudioPayloadRange -Frame $message.Payload
                if ($range.Count -gt 0) {
                    $audioStream.Write($message.Payload, [int]$range.Offset, [int]$range.Count)
                }
            }
        }

        if ($audioStream.Length -eq 0) {
            throw 'Edge 在线语音没有返回音频。'
        }

        $soundDir = Get-SpeechTempDirectory
        $soundFile = Join-Path $soundDir ("edge-speech-{0}.mp3" -f ([guid]::NewGuid().ToString('N')))
        [System.IO.File]::WriteAllBytes($soundFile, $audioStream.ToArray())
        return $soundFile
    }
    finally {
        if ($webSocket) {
            try { Send-EdgeWebSocketFrame -Stream $webSocket.Stream -Opcode 8 -Payload ([byte[]]@()) } catch {}
            try { $webSocket.Stream.Dispose() } catch {}
            try { $webSocket.Client.Dispose() } catch {}
        }
    }
}

function Speak-TextWithEdge {
    param([Parameter(Mandatory)][string]$Text)

    $voice = $script:Voices | Where-Object { $_.Key -eq $script:CurrentVoiceKey } | Select-Object -First 1
    if (-not $voice) {
        throw '当前 Edge 在线语音不存在。'
    }

    $script:CurrentState = Get-UiText -Key 'GeneratingEdge'
    Update-ControlPanelState
    Show-Loading -Message (Get-UiText -Key 'LoadingEdge')
    [System.Windows.Forms.Application]::DoEvents()

    $soundFile = Invoke-EdgeTtsToFile -Text $Text -Voice $voice
    Clear-OneCoreSound

    $script:CurrentSoundFile = $soundFile
    Start-MciAudioFile -FilePath $soundFile
}

function Get-ControlPanelBoundsSnapshot {
    if ($script:ControlPanel -and -not $script:ControlPanel.IsDisposed -and $script:ControlPanel.Visible) {
        return [pscustomobject]@{
            Bounds = $script:ControlPanel.Bounds
            WindowState = $script:ControlPanel.WindowState
        }
    }

    return $null
}

function Restore-ControlPanelBounds {
    param($Snapshot)

    if (-not $Snapshot) {
        return
    }

    if (-not $script:ControlPanel -or $script:ControlPanel.IsDisposed -or -not $script:ControlPanel.Visible) {
        return
    }

    if ($Snapshot.WindowState -ne [System.Windows.Forms.FormWindowState]::Normal) {
        return
    }

    $script:ControlPanel.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
    $script:ControlPanel.WindowState = [System.Windows.Forms.FormWindowState]::Normal
    $script:ControlPanel.Bounds = $Snapshot.Bounds
}

function Test-ControlPanelClientSizeIsExpected {
    if (-not $script:ControlPanel -or $script:ControlPanel.IsDisposed) {
        return $false
    }

    return (
        $script:ControlPanel.ClientSize.Width -eq $script:ControlPanelClientSize.Width -and
        $script:ControlPanel.ClientSize.Height -eq $script:ControlPanelClientSize.Height
    )
}

function Remember-ControlPanelBounds {
    if ($script:IsRepairingControlPanelBounds) {
        return
    }

    if (-not $script:ControlPanel -or $script:ControlPanel.IsDisposed -or -not $script:ControlPanel.Visible) {
        return
    }

    if ($script:ControlPanel.WindowState -ne [System.Windows.Forms.FormWindowState]::Normal) {
        return
    }

    if (-not (Test-ControlPanelClientSizeIsExpected)) {
        return
    }

    $script:ControlPanelLastGoodBounds = $script:ControlPanel.Bounds
}

function Repair-ControlPanelBounds {
    if (-not $script:ControlPanel -or $script:ControlPanel.IsDisposed -or -not $script:ControlPanel.Visible) {
        return
    }

    if ($script:ControlPanel.WindowState -ne [System.Windows.Forms.FormWindowState]::Normal) {
        return
    }

    $script:IsRepairingControlPanelBounds = $true
    try {
        $targetLocation = $script:ControlPanel.Location
        if ($script:ControlPanelLastGoodBounds) {
            $targetLocation = $script:ControlPanelLastGoodBounds.Location
        }

        $script:ControlPanel.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
        $script:ControlPanel.ClientSize = $script:ControlPanelClientSize
        $script:ControlPanel.MinimumSize = $script:ControlPanel.Size
        $script:ControlPanel.MaximumSize = $script:ControlPanel.Size
        $script:ControlPanel.Location = $targetLocation
        $script:ControlPanelLastGoodBounds = $script:ControlPanel.Bounds
    }
    finally {
        $script:IsRepairingControlPanelBounds = $false
    }
}

function Speak-Text {
    param(
        [string]$Text,
        [string]$Source = '文本'
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        Show-Notice -Message (Get-UiText -Key 'NoText')
        return
    }

    $textToSpeak = $Text.Trim()
    $controlPanelBounds = Get-ControlPanelBoundsSnapshot
    try {
        $script:CurrentState = Get-UiText -Key 'PreparingReading' -Args @($Source)
        Update-ControlPanelState
        Show-Loading -Message (Get-UiText -Key 'LoadingPreparing' -Args @($Source))
        $script:Synth.SpeakAsyncCancelAll()
        Clear-OneCoreSound
        if ($script:CurrentVoiceEngine -eq 'Edge') {
            Speak-TextWithEdge -Text $textToSpeak
        }
        elseif ($script:CurrentVoiceEngine -eq 'OneCore') {
            Show-Loading -Message (Get-UiText -Key 'LoadingLocal')
            Speak-TextWithOneCore -Text $textToSpeak
        }
        else {
            Show-Loading -Message (Get-UiText -Key 'LoadingLocal')
            [void]$script:Synth.SpeakAsync($textToSpeak)
        }
        Hide-Loading
        $script:CurrentState = Get-UiText -Key 'ReadingState' -Args @($Source)
        Update-ControlPanelState
        Show-Notice -Message (Get-UiText -Key 'ReadingNotice' -Args @($Source))
    }
    catch {
        Hide-Loading
        Show-Notice -Message (Get-UiText -Key 'ReadFailed' -Args @($_.Exception.Message)) -Icon Error
    }
    finally {
        Hide-Loading
        Restore-ControlPanelBounds -Snapshot $controlPanelBounds
        Repair-ControlPanelBounds
    }
}

function Stop-Speaking {
    param([switch]$Quiet)

    try {
        Hide-Loading
        $script:Synth.SpeakAsyncCancelAll()
        Clear-OneCoreSound
        $script:CurrentState = Get-UiText -Key 'Stopped'
        Update-ControlPanelState
        if (-not $Quiet) {
            Show-Notice -Message (Get-UiText -Key 'Stopped')
        }
    }
    catch {
        if (-not $Quiet) {
            Show-Notice -Message (Get-UiText -Key 'StopFailed' -Args @($_.Exception.Message)) -Icon Error
        }
    }
}

function Update-TextInputCount {
    if ($script:TextInputBox -and $script:TextCountLabel) {
        $script:TextCountLabel.Text = Get-UiText -Key 'TextCount' -Args @($script:TextInputBox.TextLength)
    }
}

function Get-DefaultTextInputText {
    param([string]$LanguageCode = $script:CurrentLanguage)

    $language = Resolve-LanguageCode -LanguageCode $LanguageCode
    if ($language -eq 'zh-TW') {
        $text = @'
歡迎使用 SpeakFlow 流暢朗讀。

SpeakFlow 最初是為了解決 Codex 訊息卡片沒有朗讀功能而誕生。它可以朗讀選取文字、剪貼簿和文字框內容，也能匯出音訊。瀏覽網頁、閱讀資料、查看 AI 對話或整理文稿時，選中文字就能一鍵朗讀，讓閱讀變成邊聽邊思考。

作者王鵬，是一名正在轉向 AI 產品經理的傳統產品經理，曾建立 helloaxure.com 分享 Axure 原型方法。隨著 AI 重塑傳統產品設計和原型工作，他開始用 AI 輔助需求分析、文件方案編寫、產品設計、原型開發和工具創造，並希望把想法真正開發落地。

SpeakFlow 正是他利用 AI 解決日常痛點的一次實踐。他相信，AI 會讓那些被資源束縛、但有想法也有思想的人，獲得過去只有團隊才擁有的創造力、執行力和自動化能力，讓更多人有機會成為一個人也能創造產品、內容和工具的超級個體。

歡迎志同道合、想一起學習 AI 技術應用的朋友聯絡：helloaxure@hotmail.com
'@
        return $text.Trim()
    }

    if ($language -eq 'en-US') {
        $text = @'
Welcome to SpeakFlow.

SpeakFlow began as an AI fix for Codex message cards without read-aloud. It reads selections, clipboard text, and typed text, and can export text to audio. Use it for webpages, documents, AI chats, and drafts.

Wang Peng is a traditional product manager moving into AI product management. He uses AI for requirements, solution docs, product design, prototypes, and practical tools, aiming to ship real products.

He believes AI helps resource-constrained people with ideas gain creativity, execution, and automation once reserved for teams.

Contact: helloaxure@hotmail.com
'@
        return $text.Trim()
    }

    if ($language -eq 'ja-JP') {
        $text = @'
SpeakFlow へようこそ。

SpeakFlow は、Codex のメッセージカードに読み上げ機能がないという日常の不便を解決するために生まれました。選択テキスト、クリップボード、入力欄の文章を読み上げ、テキストを音声ファイルとして保存できます。Web ページ、資料、AI との会話、原稿を読むとき、文字を選んで聞きながら考えられます。

作者の Wang Peng は、AI プロダクトマネージャーへ移行している従来型のプロダクトマネージャーです。かつて helloaxure.com で Axure の方法を共有し、今は AI を使って要件分析、企画書作成、製品設計、プロトタイプ開発、ツール制作を進め、アイデアを実際に動く製品へつなげようとしています。

彼は、AI が資源に縛られているが考えを持つ人に、かつてチームだけが持っていた創造力、実行力、自動化能力を与えると信じています。

連絡先：helloaxure@hotmail.com
'@
        return $text.Trim()
    }

    $text = @'
欢迎使用 SpeakFlow 流畅朗读。

SpeakFlow 最初为解决 Codex 消息卡片没有朗读功能而诞生。它可以朗读选中文本、剪贴板和文本框内容，也能导出音频。浏览网页、阅读资料、查看 AI 对话或整理文稿时，选中文字就能一键朗读，让阅读变成边听边思考。

作者王鹏，是一名正在转向 AI 产品经理的传统产品经理，曾创建 helloaxure.com 分享 Axure 原型方法。随着 AI 重塑传统产品设计和原型工作，他开始用 AI 辅助需求分析、文档方案编写、产品设计、原型开发和工具创造，并希望把想法真正开发落地。

SpeakFlow 正是他利用 AI 解决日常痛点的一次实践。他相信，AI 会让那些被资源束缚、但有想法也有思想的人，获得过去只有团队才拥有的创造力、执行力和自动化能力，让更多人有机会成为一个人也能创造产品、内容和工具的超级个体。

欢迎志同道合、想一起学习 AI 技术应用的朋友联系：helloaxure@hotmail.com
'@
    return $text.Trim()
}

function Normalize-DefaultTextInputText {
    param([string]$Text)

    if ($null -eq $Text) {
        return ''
    }

    return (($Text -replace "`r`n", "`n") -replace "`r", "`n").Trim()
}

function Test-IsDefaultTextInputText {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $true
    }

    $normalizedText = Normalize-DefaultTextInputText -Text $Text
    foreach ($language in Get-LanguageDefinitions) {
        $defaultText = Normalize-DefaultTextInputText -Text (Get-DefaultTextInputText -LanguageCode $language.Code)
        if ($normalizedText -eq $defaultText) {
            return $true
        }
    }

    return $false
}

function Get-TextInputContent {
    if (-not $script:TextInputBox) {
        return ''
    }

    return $script:TextInputBox.Text.Trim()
}

function Clear-TextInput {
    if ($script:TextInputBox) {
        $script:TextInputBox.Clear()
        $script:TextInputBox.Focus()
    }
}

function Read-TextInput {
    $text = Get-TextInputContent
    Speak-Text -Text $text -Source (Get-UiText -Key 'ReadTextBox')
}

function Get-DefaultAudioExportFileName {
    $extension = Get-AudioExportExtension
    return "SpeakFlow-{0}{1}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $extension
}

function Select-AudioExportFilePath {
    $extension = Get-AudioExportExtension
    $dialog = [System.Windows.Forms.SaveFileDialog]::new()
    try {
        $dialog.Title = '导出音频文件'
        $dialog.InitialDirectory = Get-AudioExportDirectory
        $dialog.FileName = Get-DefaultAudioExportFileName
        if ($extension -eq '.mp3') {
            $dialog.Filter = 'MP3 音频文件 (*.mp3)|*.mp3'
            $dialog.DefaultExt = 'mp3'
        }
        else {
            $dialog.Filter = 'WAV 音频文件 (*.wav)|*.wav'
            $dialog.DefaultExt = 'wav'
        }
        $dialog.AddExtension = $true
        $dialog.OverwritePrompt = $true

        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dialog.FileName
        }
    }
    finally {
        $dialog.Dispose()
    }

    return $null
}

function Export-TextInputAudio {
    $text = Get-TextInputContent
    if ([string]::IsNullOrWhiteSpace($text)) {
        Show-Notice -Message (Get-UiText -Key 'NoTextToExport')
        return
    }

    $filePath = Select-AudioExportFilePath
    if ([string]::IsNullOrWhiteSpace($filePath)) {
        return
    }

    $controlPanelBounds = Get-ControlPanelBoundsSnapshot
    try {
        Stop-Speaking -Quiet
        $script:CurrentState = Get-UiText -Key 'Exporting'
        Update-ControlPanelState
        [System.Windows.Forms.Application]::DoEvents()

        Export-TextToAudioFile -Text $text -FilePath $filePath
        $script:CurrentState = Get-UiText -Key 'ExportDone'
        Update-ControlPanelState
        Show-Notice -Message (Get-UiText -Key 'ExportSaved' -Args @($filePath))
    }
    catch {
        $script:CurrentState = Get-UiText -Key 'ExportFailed' -Args @('')
        Update-ControlPanelState
        Show-Notice -Message (Get-UiText -Key 'ExportFailed' -Args @($_.Exception.Message)) -Icon Error
    }
    finally {
        Restore-ControlPanelBounds -Snapshot $controlPanelBounds
        Repair-ControlPanelBounds
    }
}

function Get-HotkeyText {
    param([Parameter(Mandatory)][string]$Action)

    if ($script:ActiveHotkeys.ContainsKey($Action)) {
        return [string]$script:ActiveHotkeys[$Action]
    }

    return Get-UiText -Key 'MenuUnregistered'
}

function Update-HotkeyUi {
    $readSelectedHotkey = Get-HotkeyText -Action 'ReadSelected'
    $readClipboardHotkey = Get-HotkeyText -Action 'ReadClipboard'
    $stopHotkey = Get-HotkeyText -Action 'Stop'
    $quitHotkey = Get-HotkeyText -Action 'Quit'

    if ($script:ReadSelectedMenuItem) {
        $script:ReadSelectedMenuItem.Text = "$(Get-UiText -Key 'ReadSelected')    $readSelectedHotkey"
    }
    if ($script:ReadClipboardMenuItem) {
        $script:ReadClipboardMenuItem.Text = "$(Get-UiText -Key 'ReadClipboard')      $readClipboardHotkey"
    }
    if ($script:StopMenuItem) {
        $script:StopMenuItem.Text = "$(Get-UiText -Key 'Stop')        $stopHotkey"
    }
    if ($script:QuitMenuItem) {
        $script:QuitMenuItem.Text = "$(Get-UiText -Key 'Quit')        $quitHotkey"
    }
    if ($script:ShortcutLabel) {
        $script:ShortcutLabel.Text = "$readSelectedHotkey $(Get-UiText -Key 'ReadSelected')    $readClipboardHotkey $(Get-UiText -Key 'ReadClipboard')    $stopHotkey $(Get-UiText -Key 'Stop')    $quitHotkey $(Get-UiText -Key 'Quit')"
    }
    if ($script:IntroLabel) {
        $script:IntroLabel.Text = Get-UiText -Key 'StartedNotice' -Args @($readSelectedHotkey)
    }
    if ($script:ReadSelectedButton) {
        $script:ReadSelectedButton.Text = "$(Get-UiText -Key 'ReadSelected')`r`n$readSelectedHotkey"
    }
    if ($script:ReadClipboardButton) {
        $script:ReadClipboardButton.Text = "$(Get-UiText -Key 'ReadClipboard')`r`n$readClipboardHotkey"
    }
    if ($script:StopButton) {
        $script:StopButton.Text = "$(Get-UiText -Key 'Stop')`r`n$stopHotkey"
    }
    if ($script:QuitButton) {
        $script:QuitButton.Text = "$(Get-UiText -Key 'Quit')`r`n$quitHotkey"
    }
    Update-ControlPanelState
}

function Read-ClipboardText {
    try {
        $text = Get-ClipboardTextSafe
        Speak-Text -Text $text -Source (Get-UiText -Key 'ReadClipboard')
    }
    catch {
        Show-Notice -Message "读取剪贴板失败：$($_.Exception.Message)" -Icon Error
    }
}

function Read-SelectedText {
    param([switch]$FromToolUi)

    $previousData = $null
    $hasPreviousData = $false

    try {
        if (-not $FromToolUi) {
            Update-LastExternalWindow
            Show-Loading -Message (Get-UiText -Key 'LoadingSelected')
        }
        else {
            if ($script:ControlPanel -and -not $script:ControlPanel.IsDisposed) {
                $script:ControlPanel.Hide()
            }

            if (-not (Focus-LastExternalWindow)) {
                Show-Notice -Message (Get-UiText -Key 'NoTargetWindow' -Args @((Get-HotkeyText -Action 'ReadSelected'))) -Icon Warning
                return
            }
            Show-Loading -Message (Get-UiText -Key 'LoadingSelected')
        }

        try {
            $previousData = Invoke-ClipboardOperation -Operation {
                [System.Windows.Forms.Clipboard]::GetDataObject()
            }
            $hasPreviousData = ($null -ne $previousData)
        }
        catch {
            $hasPreviousData = $false
        }

        Invoke-ClipboardOperation -Operation {
            [System.Windows.Forms.Clipboard]::Clear()
        } | Out-Null

        Send-CopyKeystroke

        $text = ''
        for ($i = 0; $i -lt 25; $i++) {
            Start-Sleep -Milliseconds 80
            $text = Get-ClipboardTextSafe
            if (-not [string]::IsNullOrWhiteSpace($text)) {
                break
            }
        }

        if ([string]::IsNullOrWhiteSpace($text)) {
            Hide-Loading
            Show-Notice -Message (Get-UiText -Key 'NoSelectedText')
            return
        }

        Speak-Text -Text $text -Source (Get-UiText -Key 'ReadSelected')
    }
    catch {
        Hide-Loading
        Show-Notice -Message "读取选中文本失败：$($_.Exception.Message)" -Icon Error
    }
    finally {
        Hide-Loading
        try {
            if ($hasPreviousData) {
                Invoke-ClipboardOperation -Operation {
                    [System.Windows.Forms.Clipboard]::SetDataObject($previousData, $true)
                } | Out-Null
            }
            else {
                Invoke-ClipboardOperation -Operation {
                    [System.Windows.Forms.Clipboard]::Clear()
                } | Out-Null
            }
        }
        catch {
            Show-Notice -Message '原剪贴板内容恢复失败，请手动检查剪贴板。' -Icon Warning
        }
    }
}

function Normalize-HotkeyText {
    param([Parameter(Mandatory)][string]$Text)

    $parts = @($Text -split '\+' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $hasCtrl = $false
    $hasAlt = $false
    $hasShift = $false
    $keyName = $null

    foreach ($part in $parts) {
        switch -Regex ($part) {
            '^(Ctrl|Control)$' { $hasCtrl = $true; continue }
            '^Alt$' { $hasAlt = $true; continue }
            '^Shift$' { $hasShift = $true; continue }
            default {
                if ($keyName) {
                    throw "热键只能有一个主按键：$Text"
                }
                $keyName = $part.ToUpperInvariant()
            }
        }
    }

    if (-not ($hasCtrl -or $hasAlt -or $hasShift)) {
        throw "热键至少要包含 Ctrl、Alt 或 Shift：$Text"
    }
    if (-not $keyName) {
        throw "热键缺少主按键：$Text"
    }

    $keyCode = $null
    if ($keyName -match '^[A-Z]$') {
        $keyCode = [uint32][byte][char]$keyName
    }
    elseif ($keyName -match '^[0-9]$') {
        $keyCode = [uint32][byte][char]$keyName
    }
    elseif ($keyName -match '^F([1-9]|1[0-2])$') {
        $keyCode = [uint32](0x70 + [int]$matches[1] - 1)
    }
    else {
        throw "暂不支持这个主按键：$keyName。请使用 A-Z、0-9 或 F1-F12。"
    }

    $modifiers = [uint32]0
    $normalizedParts = @()
    if ($hasCtrl) {
        $modifiers = $modifiers -bor 0x0002
        $normalizedParts += 'Ctrl'
    }
    if ($hasAlt) {
        $modifiers = $modifiers -bor 0x0001
        $normalizedParts += 'Alt'
    }
    if ($hasShift) {
        $modifiers = $modifiers -bor 0x0004
        $normalizedParts += 'Shift'
    }
    $normalizedParts += $keyName

    [pscustomobject]@{
        Text = ($normalizedParts -join '+')
        Modifiers = $modifiers
        Key = $keyCode
    }
}

function Get-DefaultHotkeyTexts {
    param([Parameter(Mandatory)][string]$Action)

    switch ($Action) {
        'ReadSelected' { return @('Ctrl+Alt+R', 'Ctrl+Shift+R', 'Ctrl+Shift+F9', 'Ctrl+Alt+F9') }
        'ReadClipboard' { return @('Ctrl+Alt+C', 'Ctrl+Shift+F10', 'Ctrl+Alt+F10', 'Ctrl+Alt+Shift+C') }
        'Stop' { return @('Ctrl+Alt+S', 'Ctrl+Shift+F11', 'Ctrl+Alt+F11', 'Ctrl+Alt+Shift+S') }
        'Quit' { return @('Ctrl+Alt+Q', 'Ctrl+Shift+F12', 'Ctrl+Alt+F12', 'Ctrl+Alt+Shift+Q') }
        default { return @() }
    }
}

function Get-ConfiguredHotkeysFromConfig {
    param($Config)

    $hotkeys = @{}
    foreach ($action in @('ReadSelected', 'ReadClipboard', 'Stop', 'Quit')) {
        $value = $null
        if ($Config -and $Config.Hotkeys) {
            $property = $Config.Hotkeys.PSObject.Properties[$action]
            if ($property) {
                $value = [string]$property.Value
            }
        }

        if ([string]::IsNullOrWhiteSpace($value)) {
            $value = (Get-DefaultHotkeyTexts -Action $action)[0]
        }
        $hotkeys[$action] = $value
    }
    return $hotkeys
}

function Get-HotkeyCandidates {
    param(
        [Parameter(Mandatory)][string]$Action,
        [Parameter(Mandatory)][string]$Label
    )

    $texts = @()
    if ($script:ConfiguredHotkeys.ContainsKey($Action)) {
        $texts += [string]$script:ConfiguredHotkeys[$Action]
    }
    $texts += Get-DefaultHotkeyTexts -Action $Action

    $seen = @{}
    $candidates = @()
    foreach ($text in $texts) {
        if ([string]::IsNullOrWhiteSpace($text)) {
            continue
        }

        try {
            $candidate = Normalize-HotkeyText -Text $text
            if (-not $seen.ContainsKey($candidate.Text)) {
                $seen[$candidate.Text] = $true
                $candidates += $candidate
            }
        }
        catch {
            $script:HotkeyConfigWarnings += "$Label：$($_.Exception.Message)"
        }
    }

    return $candidates
}

function Register-AppHotkeys {
    param([System.Windows.Forms.Form]$Form)

    $script:ActiveHotkeys = @{}
    $script:HotkeyConfigWarnings = @()
    $hotkeys = @(
        [pscustomobject]@{
            Action = 'ReadSelected'
            Id = 101
            Label = Get-UiText -Key 'ReadSelected'
        },
        [pscustomobject]@{
            Action = 'ReadClipboard'
            Id = 102
            Label = Get-UiText -Key 'ReadClipboard'
        },
        [pscustomobject]@{
            Action = 'Stop'
            Id = 103
            Label = Get-UiText -Key 'Stop'
        },
        [pscustomobject]@{
            Action = 'Quit'
            Id = 104
            Label = Get-UiText -Key 'Quit'
        }
    )

    $failed = @()
    $fallbacks = @()
    foreach ($hotkey in $hotkeys) {
        $registered = $false
        $candidates = @(Get-HotkeyCandidates -Action $hotkey.Action -Label $hotkey.Label)
        for ($i = 0; $i -lt $candidates.Count; $i++) {
            $candidate = $candidates[$i]
            $ok = [SpeakFlowNativeHotkey]::RegisterHotKey($Form.Handle, $hotkey.Id, $candidate.Modifiers, $candidate.Key)
            if ($ok) {
                $script:RegisteredHotkeys += $hotkey.Id
                $script:ActiveHotkeys[$hotkey.Action] = $candidate.Text
                if ($i -gt 0) {
                    $fallbacks += "$($hotkey.Label)：$($candidate.Text)"
                }
                $registered = $true
                break
            }
        }

        if (-not $registered) {
            $failed += "$($hotkey.Label)（所有候选热键都被占用）"
        }
    }

    Update-HotkeyUi
    return [pscustomobject]@{
        Failed = $failed
        Fallbacks = $fallbacks
        Warnings = $script:HotkeyConfigWarnings
    }
}

function Unregister-AppHotkeys {
    foreach ($hotkeyId in $script:RegisteredHotkeys) {
        [SpeakFlowNativeHotkey]::UnregisterHotKey($script:Form.Handle, [int]$hotkeyId) | Out-Null
    }
    $script:RegisteredHotkeys = @()
}

function Stop-App {
    if ($script:IsExiting) {
        return
    }

    $script:IsExiting = $true

    try { Stop-Speaking -Quiet } catch {}
    try { Unregister-AppHotkeys } catch {}
    try { Dispose-LoadingForm } catch {}

    if ($script:ForegroundTimer) {
        $script:ForegroundTimer.Stop()
        $script:ForegroundTimer.Dispose()
    }

    if ($script:ControlPanel -and -not $script:ControlPanel.IsDisposed) {
        $script:ControlPanel.Close()
        $script:ControlPanel.Dispose()
    }

    if ($script:Tray) {
        $script:Tray.Visible = $false
        $script:Tray.Dispose()
    }

    if ($script:Synth) {
        $script:Synth.Dispose()
    }

    if ($script:Mutex) {
        try { $script:Mutex.ReleaseMutex() } catch {}
        $script:Mutex.Dispose()
    }

    [System.Windows.Forms.Application]::Exit()
}

function ConvertTo-SingleQuotedPowerShellLiteral {
    param([Parameter(Mandatory)][string]$Value)
    return "'" + ($Value -replace "'", "''") + "'"
}

function Get-LauncherExePath {
    Join-Path $script:AppRoot 'SpeakFlow.exe'
}

function Get-StartupShortcutPath {
    Join-Path ([Environment]::GetFolderPath('Startup')) "$($script:AppName).lnk"
}

function Test-StartupInstalled {
    Test-Path -LiteralPath (Get-StartupShortcutPath)
}

function Install-StartupShortcut {
    $mainScript = Join-Path $script:ScriptDir 'Start-SpeakFlow.ps1'
    if (-not (Test-Path -LiteralPath $mainScript)) {
        throw "找不到主脚本：$mainScript"
    }

    $shortcutPath = Get-StartupShortcutPath
    $launcherExe = Get-LauncherExePath
    if (Test-Path -LiteralPath $launcherExe) {
        $wscriptShell = New-Object -ComObject WScript.Shell
        $shortcut = $wscriptShell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $launcherExe
        $shortcut.Arguments = '--minimized'
        $shortcut.WorkingDirectory = $script:AppRoot
        $shortcut.IconLocation = "$launcherExe,0"
        $shortcut.Description = 'SpeakFlow text-to-speech tray tool'
        $shortcut.Save()
        return
    }

    $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $mainLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $mainScript
    $titleLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $script:AppName
    $messageLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value 'SpeakFlow 启动失败：程序路径暂不可用，请确认同步目录已经挂载。'
    $startupCommand = "if (Test-Path -LiteralPath $mainLiteral) { & $mainLiteral -StartMinimized } else { Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.MessageBox]::Show($messageLiteral, $titleLiteral) | Out-Null }"

    $wscriptShell = New-Object -ComObject WScript.Shell
    $shortcut = $wscriptShell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $powershell
    $shortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -Command `"$startupCommand`""
    $shortcut.WorkingDirectory = $script:AppRoot
    $shortcut.IconLocation = "$powershell,0"
    $shortcut.Description = 'SpeakFlow text-to-speech tray tool'
    $shortcut.Save()
}

function Uninstall-StartupShortcut {
    $shortcutPath = Get-StartupShortcutPath
    if (Test-Path -LiteralPath $shortcutPath) {
        Remove-Item -LiteralPath $shortcutPath -Force
    }
}

function Get-UiColor {
    param([Parameter(Mandatory)][string]$Name)

    switch ($Name) {
        'Background' { return [System.Drawing.Color]::FromArgb(18, 19, 21) }
        'Sidebar' { return [System.Drawing.Color]::FromArgb(13, 14, 16) }
        'Panel' { return [System.Drawing.Color]::FromArgb(31, 32, 35) }
        'PanelAlt' { return [System.Drawing.Color]::FromArgb(25, 26, 29) }
        'Card' { return [System.Drawing.Color]::FromArgb(37, 38, 42) }
        'Input' { return [System.Drawing.Color]::FromArgb(18, 19, 21) }
        'Border' { return [System.Drawing.Color]::FromArgb(52, 54, 59) }
        'Text' { return [System.Drawing.Color]::FromArgb(245, 247, 250) }
        'Muted' { return [System.Drawing.Color]::FromArgb(146, 156, 172) }
        'Dim' { return [System.Drawing.Color]::FromArgb(92, 101, 116) }
        'Accent' { return [System.Drawing.Color]::FromArgb(232, 153, 44) }
        'AccentDark' { return [System.Drawing.Color]::FromArgb(96, 63, 26) }
        'AccentHover' { return [System.Drawing.Color]::FromArgb(211, 132, 28) }
        'NavSelected' { return [System.Drawing.Color]::FromArgb(36, 31, 24) }
        default { return [System.Drawing.Color]::FromArgb(245, 247, 250) }
    }
}

function New-UiFont {
    param(
        [float]$Size = 9,
        [System.Drawing.FontStyle]$Style = [System.Drawing.FontStyle]::Regular
    )

    [System.Drawing.Font]::new('Microsoft YaHei UI', $Size, $Style)
}

function New-ModernLabel {
    param(
        [string]$Text,
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height,
        [float]$Size = 9,
        [System.Drawing.FontStyle]$Style = [System.Drawing.FontStyle]::Regular,
        [System.Drawing.Color]$ForeColor = (Get-UiColor -Name 'Text'),
        [System.Drawing.ContentAlignment]$TextAlign = [System.Drawing.ContentAlignment]::MiddleLeft
    )

    $label = [System.Windows.Forms.Label]::new()
    $label.Text = $Text
    $label.AutoSize = $false
    $label.Location = [System.Drawing.Point]::new($X, $Y)
    $label.Size = [System.Drawing.Size]::new($Width, $Height)
    $label.Font = New-UiFont -Size $Size -Style $Style
    $label.ForeColor = $ForeColor
    $label.TextAlign = $TextAlign
    return $label
}

function New-ModernPanel {
    param(
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height,
        [System.Drawing.Color]$BackColor = (Get-UiColor -Name 'Panel'),
        [System.Windows.Forms.BorderStyle]$BorderStyle = [System.Windows.Forms.BorderStyle]::None
    )

    $panel = [System.Windows.Forms.Panel]::new()
    $panel.Location = [System.Drawing.Point]::new($X, $Y)
    $panel.Size = [System.Drawing.Size]::new($Width, $Height)
    $panel.BackColor = $BackColor
    $panel.BorderStyle = $BorderStyle
    return $panel
}

function New-ModernButton {
    param(
        [string]$Text,
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height,
        [scriptblock]$OnClick,
        [System.Drawing.Color]$BackColor = (Get-UiColor -Name 'Card'),
        [System.Drawing.Color]$ForeColor = (Get-UiColor -Name 'Text'),
        [float]$FontSize = 9,
        [System.Drawing.FontStyle]$FontStyle = [System.Drawing.FontStyle]::Regular
    )

    $button = [System.Windows.Forms.Button]::new()
    $button.Text = $Text
    $button.Location = [System.Drawing.Point]::new($X, $Y)
    $button.Size = [System.Drawing.Size]::new($Width, $Height)
    $button.FlatStyle = [System.Windows.Forms.FlatStyle]::Flat
    $button.FlatAppearance.BorderSize = 1
    $button.FlatAppearance.BorderColor = Get-UiColor -Name 'Border'
    $button.FlatAppearance.MouseOverBackColor = Get-UiColor -Name 'Panel'
    $button.FlatAppearance.MouseDownBackColor = Get-UiColor -Name 'AccentDark'
    $button.BackColor = $BackColor
    $button.ForeColor = $ForeColor
    $button.UseVisualStyleBackColor = $false
    $button.Font = New-UiFont -Size $FontSize -Style $FontStyle
    if ($OnClick) {
        $button.Add_Click($OnClick)
    }
    return $button
}

function New-PrimaryButton {
    param(
        [string]$Text,
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height,
        [scriptblock]$OnClick
    )

    $button = New-ModernButton -Text $Text -X $X -Y $Y -Width $Width -Height $Height -OnClick $OnClick -BackColor (Get-UiColor -Name 'Accent') -ForeColor ([System.Drawing.Color]::Black) -FontSize 9 -FontStyle ([System.Drawing.FontStyle]::Bold)
    $button.FlatAppearance.BorderSize = 0
    $button.FlatAppearance.MouseOverBackColor = Get-UiColor -Name 'AccentHover'
    return $button
}

function New-ModernComboBox {
    param(
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height
    )

    $combo = [System.Windows.Forms.ComboBox]::new()
    $combo.DropDownStyle = [System.Windows.Forms.ComboBoxStyle]::DropDownList
    $combo.FlatStyle = [System.Windows.Forms.FlatStyle]::Flat
    $combo.Location = [System.Drawing.Point]::new($X, $Y)
    $combo.Size = [System.Drawing.Size]::new($Width, $Height)
    $combo.BackColor = Get-UiColor -Name 'Input'
    $combo.ForeColor = Get-UiColor -Name 'Text'
    $combo.Font = New-UiFont -Size 9
    return $combo
}

function New-ModernListBox {
    param(
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height
    )

    $list = [System.Windows.Forms.ListBox]::new()
    $list.Location = [System.Drawing.Point]::new($X, $Y)
    $list.Size = [System.Drawing.Size]::new($Width, $Height)
    $list.BackColor = Get-UiColor -Name 'Input'
    $list.ForeColor = Get-UiColor -Name 'Text'
    $list.BorderStyle = [System.Windows.Forms.BorderStyle]::FixedSingle
    $list.Font = New-UiFont -Size 9
    $list.ItemHeight = 22
    $list.HorizontalScrollbar = $true
    return $list
}

function New-ModernTextBox {
    param(
        [int]$X,
        [int]$Y,
        [int]$Width,
        [int]$Height,
        [switch]$Multiline
    )

    $textBox = [System.Windows.Forms.TextBox]::new()
    $textBox.Location = [System.Drawing.Point]::new($X, $Y)
    $textBox.Size = [System.Drawing.Size]::new($Width, $Height)
    $textBox.BackColor = Get-UiColor -Name 'Input'
    $textBox.ForeColor = Get-UiColor -Name 'Text'
    $textBox.BorderStyle = [System.Windows.Forms.BorderStyle]::FixedSingle
    $textBox.Font = New-UiFont -Size 9
    if ($Multiline) {
        $textBox.Multiline = $true
        $textBox.ScrollBars = [System.Windows.Forms.ScrollBars]::Vertical
        $textBox.AcceptsReturn = $true
    }
    return $textBox
}

function Get-AppLogoPath {
    $logoPath = Join-Path $script:AppRoot 'assets\speakflow-logo.png'
    if (Test-Path -LiteralPath $logoPath) {
        return $logoPath
    }

    return $null
}

function Open-DirectorySafe {
    param([Parameter(Mandatory)][string]$Path)

    try {
        Ensure-Directory -Path $Path | Out-Null
        Start-Process -FilePath $Path
    }
    catch {
        Show-Notice -Message "打开目录失败：$($_.Exception.Message)" -Icon Error
    }
}

function Select-PortableConfigPath {
    $dialog = [System.Windows.Forms.SaveFileDialog]::new()
    try {
        $dialog.Title = '选择配置文件保存位置'
        $initialDirectory = Split-Path -Parent $script:ConfigPath
        if (-not (Test-Path -LiteralPath $initialDirectory)) {
            $initialDirectory = $script:AppRoot
        }
        $dialog.InitialDirectory = $initialDirectory
        $dialog.FileName = Split-Path -Leaf $script:ConfigPath
        $dialog.Filter = 'JSON 配置文件 (*.json)|*.json'
        $dialog.DefaultExt = 'json'
        $dialog.AddExtension = $true
        $dialog.OverwritePrompt = $false
        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dialog.FileName
        }
    }
    finally {
        $dialog.Dispose()
    }

    return $null
}

function Select-AudioExportDirectory {
    $dialog = [System.Windows.Forms.FolderBrowserDialog]::new()
    try {
        $dialog.Description = '选择音频文件默认保存目录'
        $dialog.SelectedPath = Get-AudioExportDirectory
        $dialog.ShowNewFolderButton = $true
        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dialog.SelectedPath
        }
    }
    finally {
        $dialog.Dispose()
    }

    return $null
}

function Save-PortablePathSettings {
    try {
        $newConfigPath = if ($script:ConfigPathTextBox) { $script:ConfigPathTextBox.Text.Trim() } else { $script:ConfigPath }
        $newAudioRoot = if ($script:ExportDirTextBox) { $script:ExportDirTextBox.Text.Trim() } else { $script:AudioExportRoot }

        $script:ConfigPath = Resolve-AppPath -Path $newConfigPath -DefaultPath $script:DefaultConfigPath
        $script:AudioExportRoot = Resolve-AppPath -Path $newAudioRoot -DefaultPath $script:DefaultAudioExportRoot
        $script:CacheRoot = $script:DefaultCacheRoot

        Ensure-Directory -Path (Split-Path -Parent $script:ConfigPath) | Out-Null
        Ensure-Directory -Path $script:AudioExportRoot | Out-Null
        Ensure-Directory -Path $script:CacheRoot | Out-Null
        Save-Config
        Update-ControlPanelState
        Show-Notice -Message (Get-UiText -Key 'PathSettingsSaved')
    }
    catch {
        Show-Notice -Message (Get-UiText -Key 'PathSettingsFailed' -Args @($_.Exception.Message)) -Icon Error
    }
}

function Get-VoiceFilterText {
    if ($script:VoiceFilterCombo) {
        switch ($script:VoiceFilterCombo.SelectedIndex) {
            1 { return 'Edge' }
            2 { return 'Local' }
            default { return 'All' }
        }
    }

    return 'All'
}

function Get-FilteredVoiceRecords {
    $filter = Get-VoiceFilterText
    switch ($filter) {
        'Edge' { return @($script:Voices | Where-Object { $_.Engine -eq 'Edge' }) }
        'Local' { return @($script:Voices | Where-Object { $_.Engine -ne 'Edge' }) }
        default { return @($script:Voices) }
    }
}

function Refresh-VoiceListUi {
    if (-not $script:VoiceListBox) {
        return
    }

    $script:UpdatingVoiceList = $true
    try {
        $script:VoiceListDisplayToName = @{}
        $script:VoiceListBox.BeginUpdate()
        $script:VoiceListBox.Items.Clear()
        $maxTextWidth = 0

        foreach ($voice in (Get-FilteredVoiceRecords)) {
            $display = $voice.DisplayName
            if ($script:VoiceListDisplayToName.ContainsKey($display)) {
                $display = "$($voice.DisplayName) [$($voice.Engine)]"
            }

            $script:VoiceListDisplayToName[$display] = $voice.Key
            [void]$script:VoiceListBox.Items.Add($display)
            $textWidth = [System.Windows.Forms.TextRenderer]::MeasureText($display, $script:VoiceListBox.Font).Width
            if ($textWidth -gt $maxTextWidth) {
                $maxTextWidth = $textWidth
            }
        }

        $script:VoiceListBox.HorizontalExtent = [Math]::Max(($maxTextWidth + 32), $script:VoiceListBox.ClientSize.Width)

        $selectedDisplay = $null
        foreach ($display in $script:VoiceListDisplayToName.Keys) {
            if ($script:VoiceListDisplayToName[$display] -eq $script:CurrentVoiceKey) {
                $selectedDisplay = $display
                break
            }
        }

        if ($selectedDisplay) {
            $script:VoiceListBox.SelectedItem = $selectedDisplay
        }
        else {
            $script:VoiceListBox.ClearSelected()
        }
    }
    finally {
        if ($script:VoiceListBox) {
            $script:VoiceListBox.EndUpdate()
        }
        $script:UpdatingVoiceList = $false
    }
}

function Show-ControlPanelPage {
    param([Parameter(Mandatory)][string]$PageKey)

    if (-not $script:PagePanels) {
        return
    }

    foreach ($key in $script:PagePanels.Keys) {
        $script:PagePanels[$key].Visible = ($key -eq $PageKey)
    }

    if ($script:NavButtons) {
        foreach ($key in $script:NavButtons.Keys) {
            $button = $script:NavButtons[$key]
            if ($key -eq $PageKey) {
                $button.BackColor = Get-UiColor -Name 'NavSelected'
                $button.ForeColor = Get-UiColor -Name 'Accent'
            }
            else {
                $button.BackColor = Get-UiColor -Name 'Sidebar'
                $button.ForeColor = Get-UiColor -Name 'Muted'
            }
        }
    }

    if ($script:PageTitleLabel -and $script:PageSubTitleLabel) {
        switch ($PageKey) {
            'Read' {
                $script:PageTitleLabel.Text = Get-UiText -Key 'PageRead'
                $script:PageSubTitleLabel.Text = Get-UiText -Key 'PageReadSubtitle'
            }
            'Voices' {
                $script:PageTitleLabel.Text = Get-UiText -Key 'PageVoices'
                $script:PageSubTitleLabel.Text = Get-UiText -Key 'PageVoicesSubtitle'
            }
            'Hotkeys' {
                $script:PageTitleLabel.Text = Get-UiText -Key 'PageHotkeys'
                $script:PageSubTitleLabel.Text = Get-UiText -Key 'PageHotkeysSubtitle'
            }
            'Settings' {
                $script:PageTitleLabel.Text = Get-UiText -Key 'PageSettings'
                $script:PageSubTitleLabel.Text = Get-UiText -Key 'PageSettingsSubtitle'
            }
        }
    }

    $script:CurrentPageKey = $PageKey
    Update-ControlPanelState
}

function Update-ControlPanelState {
    if ($script:VoiceCombo -and $script:VoiceDisplayToName) {
        $currentDisplay = $null
        foreach ($display in $script:VoiceDisplayToName.Keys) {
            if ($script:VoiceDisplayToName[$display] -eq $script:CurrentVoiceKey) {
                $currentDisplay = $display
                break
            }
        }

        if ($currentDisplay -and $script:VoiceCombo.SelectedItem -ne $currentDisplay) {
            $script:UpdatingVoiceCombo = $true
            $script:VoiceCombo.SelectedItem = $currentDisplay
            $script:UpdatingVoiceCombo = $false
        }
    }

    Refresh-VoiceListUi

    if ($script:StartupStatusLabel) {
        if (Test-StartupInstalled) {
            $script:StartupStatusLabel.Text = Get-UiText -Key 'StartupOn'
            $script:StartupStatusLabel.ForeColor = Get-UiColor -Name 'Accent'
        }
        else {
            $script:StartupStatusLabel.Text = Get-UiText -Key 'StartupOff'
            $script:StartupStatusLabel.ForeColor = Get-UiColor -Name 'Muted'
        }
    }

    if ($script:ToggleStartupButton) {
        if (Test-StartupInstalled) {
            $script:ToggleStartupButton.Text = Get-UiText -Key 'DisableStartup'
        }
        else {
            $script:ToggleStartupButton.Text = Get-UiText -Key 'EnableStartup'
        }
    }

    $voiceName = if ($script:CurrentVoiceName) { $script:CurrentVoiceName } else { 'Default system voice' }
    $engineName = switch ($script:CurrentVoiceEngine) {
        'Edge' { Get-UiText -Key 'FilterEdge' }
        'OneCore' { 'Windows OneCore' }
        default { 'Windows SAPI' }
    }

    if ($script:StatusLabel) {
        $script:StatusLabel.Text = "$voiceName ($($script:CurrentVoiceEngine))`r`n$($script:CurrentState)"
    }

    if ($script:ModernVoiceLabel) {
        $script:ModernVoiceLabel.Text = $voiceName
    }

    if ($script:ModernEngineLabel) {
        $script:ModernEngineLabel.Text = $engineName
    }

    if ($script:ConfigPathLabel) {
        $script:ConfigPathLabel.Text = $script:ConfigPath
    }

    if ($script:ExportDirLabel) {
        $script:ExportDirLabel.Text = $script:AudioExportRoot
    }

    if ($script:ConfigPathTextBox -and -not $script:ConfigPathTextBox.Focused) {
        $script:ConfigPathTextBox.Text = $script:ConfigPath
    }

    if ($script:ExportDirTextBox -and -not $script:ExportDirTextBox.Focused) {
        $script:ExportDirTextBox.Text = $script:AudioExportRoot
    }

    if ($script:AudioExportLabel) {
        $script:AudioExportLabel.Text = Get-UiText -Key 'AudioExportInfo' -Args @($script:AudioExportRoot)
    }

    if ($script:HotkeyValueLabels) {
        foreach ($action in @('ReadSelected', 'ReadClipboard', 'Stop', 'Quit')) {
            if ($script:HotkeyValueLabels.ContainsKey($action)) {
                $script:HotkeyValueLabels[$action].Text = Get-HotkeyText -Action $action
            }
        }
    }

    Repair-ControlPanelBounds
}

function Show-HotkeySettings {
    $settingsForm = [System.Windows.Forms.Form]::new()
    $settingsForm.Text = Get-UiText -Key 'PageHotkeys'
    $settingsForm.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterParent
    $settingsForm.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedDialog
    $settingsForm.MaximizeBox = $false
    $settingsForm.MinimizeBox = $false
    $settingsForm.AutoScaleMode = [System.Windows.Forms.AutoScaleMode]::None
    $settingsForm.ClientSize = [System.Drawing.Size]::new(430, 285)
    $settingsForm.Font = [System.Drawing.Font]::new('Microsoft YaHei UI', 9)

    $hint = [System.Windows.Forms.Label]::new()
    $hint.Text = 'Ctrl+Shift+R / Ctrl+Alt+F9. A-Z, 0-9, F1-F12.'
    $hint.AutoSize = $false
    $hint.Location = [System.Drawing.Point]::new(18, 16)
    $hint.Size = [System.Drawing.Size]::new(390, 34)
    $settingsForm.Controls.Add($hint)

    $definitions = @(
        [pscustomobject]@{ Action = 'ReadSelected'; Label = (Get-UiText -Key 'ReadSelected'); Y = 62 },
        [pscustomobject]@{ Action = 'ReadClipboard'; Label = (Get-UiText -Key 'ReadClipboard'); Y = 102 },
        [pscustomobject]@{ Action = 'Stop'; Label = (Get-UiText -Key 'Stop'); Y = 142 },
        [pscustomobject]@{ Action = 'Quit'; Label = (Get-UiText -Key 'Quit'); Y = 182 }
    )

    $textBoxes = @{}
    foreach ($definition in $definitions) {
        $label = [System.Windows.Forms.Label]::new()
        $label.Text = $definition.Label
        $label.AutoSize = $false
        $label.Location = [System.Drawing.Point]::new(22, $definition.Y + 4)
        $label.Size = [System.Drawing.Size]::new(100, 24)
        $settingsForm.Controls.Add($label)

        $textBox = [System.Windows.Forms.TextBox]::new()
        $textBox.Location = [System.Drawing.Point]::new(130, $definition.Y)
        $textBox.Size = [System.Drawing.Size]::new(165, 26)
        $textBox.Text = [string]$script:ConfiguredHotkeys[$definition.Action]
        $settingsForm.Controls.Add($textBox)
        $textBoxes[$definition.Action] = $textBox

        $activeLabel = [System.Windows.Forms.Label]::new()
        $activeLabel.Text = (Get-HotkeyText -Action $definition.Action)
        $activeLabel.AutoSize = $false
        $activeLabel.Location = [System.Drawing.Point]::new(305, $definition.Y + 4)
        $activeLabel.Size = [System.Drawing.Size]::new(105, 24)
        $settingsForm.Controls.Add($activeLabel)
    }

    $saveButton = [System.Windows.Forms.Button]::new()
    $saveButton.Text = Get-UiText -Key 'SaveSettings'
    $saveButton.Location = [System.Drawing.Point]::new(155, 232)
    $saveButton.Size = [System.Drawing.Size]::new(126, 32)
    $saveButton.Add_Click({
        try {
            $newHotkeys = @{}
            foreach ($definition in $definitions) {
                $value = $textBoxes[$definition.Action].Text.Trim()
                if ([string]::IsNullOrWhiteSpace($value)) {
                    $value = (Get-DefaultHotkeyTexts -Action $definition.Action)[0]
                }
                $normalized = Normalize-HotkeyText -Text $value
                $newHotkeys[$definition.Action] = $normalized.Text
            }

            Unregister-AppHotkeys
            $script:ConfiguredHotkeys = $newHotkeys
            Save-Config
            $result = Register-AppHotkeys -Form $script:Form
            Update-ControlPanelState
            Update-HotkeyUi

            $messages = @((Get-UiText -Key 'HotkeySaved'))
            if ($result.Warnings.Count -gt 0) {
                $messages += $result.Warnings
            }
            if ($result.Fallbacks.Count -gt 0) {
                $messages += ('已自动使用备用热键：' + ($result.Fallbacks -join '；'))
            }
            if ($result.Failed.Count -gt 0) {
                $messages += ('注册失败：' + ($result.Failed -join '；'))
            }

            Show-Notice -Message ($messages -join "`n")
            $settingsForm.Close()
        }
        catch {
            Show-Notice -Message (Get-UiText -Key 'HotkeyInvalid' -Args @($_.Exception.Message)) -Icon Error
        }
    })
    $settingsForm.Controls.Add($saveButton)

    $cancelButton = [System.Windows.Forms.Button]::new()
    $cancelButton.Text = Get-UiText -Key 'Cancel'
    $cancelButton.Location = [System.Drawing.Point]::new(302, 232)
    $cancelButton.Size = [System.Drawing.Size]::new(84, 32)
    $cancelButton.Add_Click({ $settingsForm.Close() })
    $settingsForm.Controls.Add($cancelButton)

    if ($script:ControlPanel -and -not $script:ControlPanel.IsDisposed) {
        $settingsForm.ShowDialog($script:ControlPanel) | Out-Null
    }
    else {
        $settingsForm.ShowDialog() | Out-Null
    }
}

function Show-ControlPanel {
    if ($script:ControlPanel -and -not $script:ControlPanel.IsDisposed) {
        $script:ControlPanel.Show()
        $script:ControlPanel.WindowState = [System.Windows.Forms.FormWindowState]::Normal
        Repair-ControlPanelBounds
        $script:ControlPanel.Activate()
        Update-ControlPanelState
        return
    }

    $form = [System.Windows.Forms.Form]::new()
    $form.Text = 'SpeakFlow v2.0'
    $form.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
    $form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedSingle
    $form.MaximizeBox = $false
    $form.MinimizeBox = $true
    $form.AutoScaleMode = [System.Windows.Forms.AutoScaleMode]::None
    $form.ClientSize = $script:ControlPanelClientSize
    $form.Font = New-UiFont -Size 9
    $form.BackColor = Get-UiColor -Name 'Background'
    $form.ForeColor = Get-UiColor -Name 'Text'
    $form.MinimumSize = $form.Size
    $form.MaximumSize = $form.Size

    $sidebar = New-ModernPanel -X 0 -Y 0 -Width 78 -Height 640 -BackColor (Get-UiColor -Name 'Sidebar')
    $form.Controls.Add($sidebar)

    $logoPath = Get-AppLogoPath
    $logoLoaded = $false
    if ($logoPath) {
        $logo = [System.Windows.Forms.PictureBox]::new()
        $logo.Location = [System.Drawing.Point]::new(18, 18)
        $logo.Size = [System.Drawing.Size]::new(42, 42)
        $logo.SizeMode = [System.Windows.Forms.PictureBoxSizeMode]::Zoom
        $logo.BackColor = Get-UiColor -Name 'Sidebar'
        try {
            $logo.Image = [System.Drawing.Image]::FromFile($logoPath)
        }
        catch {
            $logo.Dispose()
            $logo = $null
        }
        if ($logo) {
            $sidebar.Controls.Add($logo)
            $logoLoaded = $true
        }
    }
    if (-not $logoLoaded) {
        $fallbackLogo = New-ModernLabel -Text 'SF' -X 14 -Y 18 -Width 50 -Height 42 -Size 15 -Style ([System.Drawing.FontStyle]::Bold) -ForeColor (Get-UiColor -Name 'Accent') -TextAlign ([System.Drawing.ContentAlignment]::MiddleCenter)
        $sidebar.Controls.Add($fallbackLogo)
    }

    $script:PagePanels = @{}
    $script:NavButtons = @{}
    $script:NavToolTip = [System.Windows.Forms.ToolTip]::new()

    $navItems = @(
        [pscustomobject]@{ Key = 'Read'; Icon = '▶'; Text = (Get-UiText -Key 'PageRead'); Y = 96 },
        [pscustomobject]@{ Key = 'Voices'; Icon = '♪'; Text = (Get-UiText -Key 'PageVoices'); Y = 158 },
        [pscustomobject]@{ Key = 'Hotkeys'; Icon = '⌨'; Text = (Get-UiText -Key 'PageHotkeys'); Y = 220 },
        [pscustomobject]@{ Key = 'Settings'; Icon = '⚙'; Text = (Get-UiText -Key 'PageSettings'); Y = 282 }
    )

    foreach ($nav in $navItems) {
        $button = New-ModernButton -Text $nav.Icon -X 13 -Y $nav.Y -Width 52 -Height 52 -OnClick { param($sender, $eventArgs) Show-ControlPanelPage -PageKey ([string]$sender.Tag) } -BackColor (Get-UiColor -Name 'Sidebar') -ForeColor (Get-UiColor -Name 'Muted') -FontSize 16 -FontStyle ([System.Drawing.FontStyle]::Regular)
        $button.FlatAppearance.BorderSize = 0
        $button.Tag = $nav.Key
        $script:NavToolTip.SetToolTip($button, $nav.Text)
        $script:NavButtons[$nav.Key] = $button
        $sidebar.Controls.Add($button)
    }

    $script:PageTitleLabel = New-ModernLabel -Text (Get-UiText -Key 'PageRead') -X 104 -Y 20 -Width 360 -Height 34 -Size 18 -Style ([System.Drawing.FontStyle]::Bold)
    $form.Controls.Add($script:PageTitleLabel)

    $script:PageSubTitleLabel = New-ModernLabel -Text '' -X 104 -Y 56 -Width 560 -Height 24 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')
    $form.Controls.Add($script:PageSubTitleLabel)

    $hideButton = New-ModernButton -Text (Get-UiText -Key 'Hide') -X 746 -Y 24 -Width 82 -Height 30 -OnClick { $script:ControlPanel.Hide() } -BackColor (Get-UiColor -Name 'PanelAlt')
    $form.Controls.Add($hideButton)

    $exitTopButton = New-ModernButton -Text (Get-UiText -Key 'Exit') -X 844 -Y 24 -Width 82 -Height 30 -OnClick { Stop-App } -BackColor (Get-UiColor -Name 'PanelAlt')
    $form.Controls.Add($exitTopButton)

    $readPage = New-ModernPanel -X 104 -Y 92 -Width 832 -Height 536 -BackColor (Get-UiColor -Name 'Background')
    $script:PagePanels['Read'] = $readPage
    $form.Controls.Add($readPage)

    $script:ReadSelectedButton = New-PrimaryButton -Text (Get-UiText -Key 'ReadSelected') -X 0 -Y 0 -Width 156 -Height 66 -OnClick { Read-SelectedText -FromToolUi }
    $readPage.Controls.Add($script:ReadSelectedButton)

    $script:ReadClipboardButton = New-ModernButton -Text (Get-UiText -Key 'ReadClipboard') -X 168 -Y 0 -Width 156 -Height 66 -OnClick { Read-ClipboardText } -BackColor (Get-UiColor -Name 'Card')
    $readPage.Controls.Add($script:ReadClipboardButton)

    $readTextInputButton = New-ModernButton -Text (Get-UiText -Key 'ReadTextBox') -X 336 -Y 0 -Width 156 -Height 66 -OnClick { Read-TextInput } -BackColor (Get-UiColor -Name 'Card')
    $readPage.Controls.Add($readTextInputButton)

    $script:StopButton = New-ModernButton -Text (Get-UiText -Key 'Stop') -X 504 -Y 0 -Width 156 -Height 66 -OnClick { Stop-Speaking } -BackColor (Get-UiColor -Name 'Card')
    $readPage.Controls.Add($script:StopButton)

    $exportAudioButton = New-ModernButton -Text (Get-UiText -Key 'ExportAudio') -X 672 -Y 0 -Width 156 -Height 66 -OnClick { Export-TextInputAudio } -BackColor (Get-UiColor -Name 'Card')
    $readPage.Controls.Add($exportAudioButton)

    $textPanel = New-ModernPanel -X 0 -Y 78 -Width 500 -Height 436 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $readPage.Controls.Add($textPanel)
    $textPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'TextBoxTitle') -X 16 -Y 12 -Width 260 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))

    $script:TextCountLabel = New-ModernLabel -Text (Get-UiText -Key 'TextCount' -Args @(0)) -X 294 -Y 12 -Width 126 -Height 24 -Size 9 -ForeColor (Get-UiColor -Name 'Muted') -TextAlign ([System.Drawing.ContentAlignment]::MiddleRight)
    $textPanel.Controls.Add($script:TextCountLabel)

    $clearTextButton = New-ModernButton -Text (Get-UiText -Key 'ClearText') -X 432 -Y 12 -Width 52 -Height 24 -OnClick { Clear-TextInput } -BackColor (Get-UiColor -Name 'Card') -FontSize 8.5
    $textPanel.Controls.Add($clearTextButton)

    $textInputBox = New-ModernTextBox -X 16 -Y 46 -Width 468 -Height 328 -Multiline
    $textInputBox.MaxLength = 2000
    $textInputBox.Text = Get-DefaultTextInputText
    $textInputBox.Add_TextChanged({ Update-TextInputCount })
    $script:TextInputBox = $textInputBox
    $textPanel.Controls.Add($textInputBox)

    $script:AudioExportLabel = New-ModernLabel -Text '' -X 16 -Y 392 -Width 340 -Height 28 -Size 8.5 -ForeColor (Get-UiColor -Name 'Muted')
    $script:AudioExportLabel.AutoEllipsis = $true
    $textPanel.Controls.Add($script:AudioExportLabel)

    $openExportButton = New-ModernButton -Text (Get-UiText -Key 'OpenAudioFolder') -X 366 -Y 392 -Width 118 -Height 28 -OnClick { Open-DirectorySafe -Path $script:AudioExportRoot } -BackColor (Get-UiColor -Name 'PanelAlt') -FontSize 8.5
    $textPanel.Controls.Add($openExportButton)

    $voicePanel = New-ModernPanel -X 520 -Y 78 -Width 312 -Height 436 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $readPage.Controls.Add($voicePanel)
    $voicePanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'VoiceSelect') -X 16 -Y 12 -Width 104 -Height 28 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))

    $script:VoiceFilterCombo = New-ModernComboBox -X 140 -Y 12 -Width 154 -Height 28
    [void]$script:VoiceFilterCombo.Items.Add((Get-UiText -Key 'FilterAll'))
    [void]$script:VoiceFilterCombo.Items.Add((Get-UiText -Key 'FilterEdge'))
    [void]$script:VoiceFilterCombo.Items.Add((Get-UiText -Key 'FilterLocal'))
    $script:VoiceFilterCombo.SelectedIndex = 0
    $script:VoiceFilterCombo.Add_SelectedIndexChanged({ Refresh-VoiceListUi })
    $voicePanel.Controls.Add($script:VoiceFilterCombo)

    $script:VoiceListBox = New-ModernListBox -X 16 -Y 54 -Width 278 -Height 366
    $script:VoiceListBox.Add_SelectedIndexChanged({
        if ($script:UpdatingVoiceList) {
            return
        }
        $selectedDisplay = [string]$script:VoiceListBox.SelectedItem
        if (-not [string]::IsNullOrWhiteSpace($selectedDisplay) -and $script:VoiceListDisplayToName -and $script:VoiceListDisplayToName.ContainsKey($selectedDisplay)) {
            Set-CurrentVoice -VoiceKey $script:VoiceListDisplayToName[$selectedDisplay] -Persist
        }
    })
    $voicePanel.Controls.Add($script:VoiceListBox)

    $script:ModernVoiceLabel = $null
    $script:ModernEngineLabel = $null
    $script:AudioExportFormatLabel = $null

    $voicePage = New-ModernPanel -X 104 -Y 92 -Width 832 -Height 486 -BackColor (Get-UiColor -Name 'Background')
    $script:PagePanels['Voices'] = $voicePage
    $form.Controls.Add($voicePage)
    $voicePage.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'CurrentVoice') -X 0 -Y 0 -Width 160 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))

    $voiceCombo = New-ModernComboBox -X 0 -Y 38 -Width 560 -Height 30
    $script:VoiceDisplayToName = @{}
    foreach ($voice in $script:Voices) {
        $display = $voice.DisplayName
        $script:VoiceDisplayToName[$display] = $voice.Key
        [void]$voiceCombo.Items.Add($display)
    }
    $voiceCombo.Add_SelectedIndexChanged({
        if ($script:UpdatingVoiceCombo) {
            return
        }

        $selectedDisplay = [string]$script:VoiceCombo.SelectedItem
        if ($script:VoiceDisplayToName.ContainsKey($selectedDisplay)) {
            Set-CurrentVoice -VoiceKey $script:VoiceDisplayToName[$selectedDisplay] -Persist
        }
    })
    $script:VoiceCombo = $voiceCombo
    $voicePage.Controls.Add($voiceCombo)

    $voicePage.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'VoiceNote') -X 0 -Y 82 -Width 760 -Height 42 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))
    $voicePage.Controls.Add((New-PrimaryButton -Text (Get-UiText -Key 'TestVoice') -X 0 -Y 144 -Width 150 -Height 38 -OnClick { Speak-Text -Text (Get-UiText -Key 'TestVoiceSample') -Source (Get-UiText -Key 'TestVoice') }))
    $voicePage.Controls.Add((New-ModernButton -Text (Get-UiText -Key 'OpenAudioFolder') -X 166 -Y 144 -Width 150 -Height 38 -OnClick { Open-DirectorySafe -Path $script:AudioExportRoot } -BackColor (Get-UiColor -Name 'Card')))

    $voiceStatsPanel = New-ModernPanel -X 0 -Y 212 -Width 520 -Height 128 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $voicePage.Controls.Add($voiceStatsPanel)
    $localCount = @($script:Voices | Where-Object { $_.Engine -ne 'Edge' }).Count
    $edgeCount = @($script:Voices | Where-Object { $_.Engine -eq 'Edge' }).Count
    $voiceStatsPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'LocalVoiceCount' -Args @($localCount)) -X 18 -Y 18 -Width 300 -Height 24 -Size 10))
    $voiceStatsPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'EdgeVoiceCount' -Args @($edgeCount)) -X 18 -Y 52 -Width 300 -Height 24 -Size 10))
    $voiceStatsPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'VoiceSavedNote') -X 18 -Y 86 -Width 450 -Height 22 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))

    $hotkeyPage = New-ModernPanel -X 104 -Y 92 -Width 832 -Height 486 -BackColor (Get-UiColor -Name 'Background')
    $script:PagePanels['Hotkeys'] = $hotkeyPage
    $form.Controls.Add($hotkeyPage)
    $script:HotkeyValueLabels = @{}
    $hotkeyDefinitions = @(
        [pscustomobject]@{ Action = 'ReadSelected'; Name = (Get-UiText -Key 'ReadSelected'); Y = 0 },
        [pscustomobject]@{ Action = 'ReadClipboard'; Name = (Get-UiText -Key 'ReadClipboard'); Y = 68 },
        [pscustomobject]@{ Action = 'Stop'; Name = (Get-UiText -Key 'Stop'); Y = 136 },
        [pscustomobject]@{ Action = 'Quit'; Name = (Get-UiText -Key 'Quit'); Y = 204 }
    )
    foreach ($definition in $hotkeyDefinitions) {
        $row = New-ModernPanel -X 0 -Y $definition.Y -Width 520 -Height 52 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
        $hotkeyPage.Controls.Add($row)
        $row.Controls.Add((New-ModernLabel -Text $definition.Name -X 16 -Y 12 -Width 220 -Height 26 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))
        $value = New-ModernLabel -Text (Get-HotkeyText -Action $definition.Action) -X 330 -Y 12 -Width 160 -Height 26 -Size 10 -ForeColor (Get-UiColor -Name 'Accent') -TextAlign ([System.Drawing.ContentAlignment]::MiddleRight)
        $row.Controls.Add($value)
        $script:HotkeyValueLabels[$definition.Action] = $value
    }
    $hotkeyPage.Controls.Add((New-PrimaryButton -Text (Get-UiText -Key 'CustomHotkey') -X 0 -Y 294 -Width 160 -Height 38 -OnClick { Show-HotkeySettings }))
    $hotkeyPage.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'HotkeyHint') -X 0 -Y 352 -Width 720 -Height 48 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))

    $settingsPage = New-ModernPanel -X 104 -Y 92 -Width 832 -Height 486 -BackColor (Get-UiColor -Name 'Background')
    $script:PagePanels['Settings'] = $settingsPage
    $form.Controls.Add($settingsPage)

    $startupPanel = New-ModernPanel -X 0 -Y 0 -Width 400 -Height 126 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $settingsPage.Controls.Add($startupPanel)
    $startupPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'StartupTitle') -X 16 -Y 14 -Width 180 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))
    $script:StartupStatusLabel = New-ModernLabel -Text '' -X 16 -Y 48 -Width 180 -Height 24 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')
    $startupPanel.Controls.Add($script:StartupStatusLabel)
    $script:ToggleStartupButton = New-PrimaryButton -Text (Get-UiText -Key 'EnableStartup') -X 220 -Y 42 -Width 142 -Height 36 -OnClick {
        try {
            if (Test-StartupInstalled) {
                Uninstall-StartupShortcut
                Show-Notice -Message (Get-UiText -Key 'StartupDisabledNotice')
            }
            else {
                Install-StartupShortcut
                Show-Notice -Message (Get-UiText -Key 'StartupEnabledNotice')
            }
            Update-ControlPanelState
        }
        catch {
            Show-Notice -Message (Get-UiText -Key 'StartupChangeFailed' -Args @($_.Exception.Message)) -Icon Error
        }
    }
    $startupPanel.Controls.Add($script:ToggleStartupButton)
    $startupPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'StartupNote') -X 16 -Y 88 -Width 350 -Height 22 -Size 8.5 -ForeColor (Get-UiColor -Name 'Muted')))

    $languagePanel = New-ModernPanel -X 424 -Y 0 -Width 408 -Height 126 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $settingsPage.Controls.Add($languagePanel)
    $languagePanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'LanguageTitle') -X 16 -Y 14 -Width 150 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))
    $languageCombo = New-ModernComboBox -X 16 -Y 46 -Width 210 -Height 30
    $script:LanguageDisplayToCode = @{}
    foreach ($language in Get-LanguageDefinitions) {
        $script:LanguageDisplayToCode[$language.DisplayName] = $language.Code
        [void]$languageCombo.Items.Add($language.DisplayName)
        if ($language.Code -eq $script:CurrentLanguage) {
            $languageCombo.SelectedItem = $language.DisplayName
        }
    }
    $languageCombo.Add_SelectedIndexChanged({
        param($sender, $eventArgs)

        $selectedLanguage = [string]$sender.SelectedItem
        $selectedLanguageCode = Get-LanguageCodeFromDisplayName -DisplayName $selectedLanguage
        if (-not [string]::IsNullOrWhiteSpace($selectedLanguageCode) -and $selectedLanguageCode -ne $script:CurrentLanguage) {
            $script:PendingLanguageCode = $selectedLanguageCode
            $sender.BeginInvoke([System.Action]{
                Set-CurrentLanguage -LanguageCode $script:PendingLanguageCode -Persist -RefreshControlPanel
            }) | Out-Null
        }
    })
    $languagePanel.Controls.Add($languageCombo)
    $languagePanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'LanguageNote') -X 16 -Y 88 -Width 360 -Height 22 -Size 8.5 -ForeColor (Get-UiColor -Name 'Muted')))

    $pathPanel = New-ModernPanel -X 0 -Y 150 -Width 832 -Height 222 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $settingsPage.Controls.Add($pathPanel)
    $pathPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'PathTitle') -X 16 -Y 14 -Width 220 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))
    $pathPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'PathNote') -X 16 -Y 44 -Width 650 -Height 22 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))
    $pathPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'ConfigFile') -X 16 -Y 82 -Width 90 -Height 28 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))
    $script:ConfigPathTextBox = New-ModernTextBox -X 112 -Y 80 -Width 522 -Height 28
    $pathPanel.Controls.Add($script:ConfigPathTextBox)
    $pathPanel.Controls.Add((New-ModernButton -Text (Get-UiText -Key 'Choose') -X 650 -Y 78 -Width 70 -Height 32 -OnClick {
        $selectedPath = Select-PortableConfigPath
        if (-not [string]::IsNullOrWhiteSpace($selectedPath) -and $script:ConfigPathTextBox) {
            $script:ConfigPathTextBox.Text = $selectedPath
        }
    } -BackColor (Get-UiColor -Name 'Card')))
    $pathPanel.Controls.Add((New-ModernButton -Text (Get-UiText -Key 'Open') -X 732 -Y 78 -Width 70 -Height 32 -OnClick { Open-DirectorySafe -Path (Split-Path -Parent $script:ConfigPath) } -BackColor (Get-UiColor -Name 'Card')))

    $pathPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'AudioFolder') -X 16 -Y 128 -Width 90 -Height 28 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))
    $script:ExportDirTextBox = New-ModernTextBox -X 112 -Y 126 -Width 522 -Height 28
    $pathPanel.Controls.Add($script:ExportDirTextBox)
    $pathPanel.Controls.Add((New-ModernButton -Text (Get-UiText -Key 'Choose') -X 650 -Y 124 -Width 70 -Height 32 -OnClick {
        $selectedPath = Select-AudioExportDirectory
        if (-not [string]::IsNullOrWhiteSpace($selectedPath) -and $script:ExportDirTextBox) {
            $script:ExportDirTextBox.Text = $selectedPath
        }
    } -BackColor (Get-UiColor -Name 'Card')))
    $pathPanel.Controls.Add((New-ModernButton -Text (Get-UiText -Key 'Open') -X 732 -Y 124 -Width 70 -Height 32 -OnClick { Open-DirectorySafe -Path $script:AudioExportRoot } -BackColor (Get-UiColor -Name 'Card')))

    $pathPanel.Controls.Add((New-PrimaryButton -Text (Get-UiText -Key 'SavePathSettings') -X 650 -Y 172 -Width 152 -Height 34 -OnClick { Save-PortablePathSettings }))
    $pathPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'DefaultConfig' -Args @($script:DefaultConfigPath)) -X 16 -Y 176 -Width 610 -Height 22 -Size 8.5 -ForeColor (Get-UiColor -Name 'Dim')))

    $aboutPanel = New-ModernPanel -X 0 -Y 396 -Width 832 -Height 78 -BackColor (Get-UiColor -Name 'Panel') -BorderStyle ([System.Windows.Forms.BorderStyle]::FixedSingle)
    $settingsPage.Controls.Add($aboutPanel)
    $aboutPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'VersionInfo') -X 16 -Y 14 -Width 160 -Height 24 -Size 10 -Style ([System.Drawing.FontStyle]::Bold)))
    $aboutPanel.Controls.Add((New-ModernLabel -Text (Get-UiText -Key 'AboutLine') -X 16 -Y 42 -Width 620 -Height 22 -Size 9 -ForeColor (Get-UiColor -Name 'Muted')))
    $aboutPanel.Controls.Add((New-PrimaryButton -Text (Get-UiText -Key 'SaveSettings') -X 696 -Y 22 -Width 112 -Height 36 -OnClick { Save-PortablePathSettings }))

    $script:StatusLabel = New-ModernLabel -Text '' -X 0 -Y 0 -Width 1 -Height 1 -Size 1
    $script:StatusLabel.Visible = $false
    $form.Controls.Add($script:StatusLabel)

    $form.Add_FormClosing({
        param($sender, $eventArgs)
        if (-not $script:IsExiting) {
            $eventArgs.Cancel = $true
            $sender.Hide()
        }
    })
    $form.Add_Move({ Remember-ControlPanelBounds })
    $form.Add_Resize({ Remember-ControlPanelBounds })

    $script:ControlPanel = $form
    $form.Show()
    $form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
    Repair-ControlPanelBounds
    Update-TextInputCount
    Update-HotkeyUi
    Update-ControlPanelState
    Show-ControlPanelPage -PageKey 'Read'
    $form.Activate()
}

function New-MenuItem {
    param(
        [string]$Text,
        [scriptblock]$OnClick
    )

    $item = [System.Windows.Forms.ToolStripMenuItem]::new($Text)
    if ($OnClick) {
        $item.Add_Click($OnClick)
    }
    return $item
}

[System.Windows.Forms.Application]::EnableVisualStyles()

$script:Synth = [System.Speech.Synthesis.SpeechSynthesizer]::new()
$script:Synth.SetOutputToDefaultAudioDevice()
$script:Voices = Get-InstalledVoiceRecords
$config = Read-Config
$script:CurrentLanguage = Resolve-LanguageCode -LanguageCode $config.Language
$script:CurrentState = Get-UiText -Key 'Ready'
$script:ConfiguredHotkeys = Get-ConfiguredHotkeysFromConfig -Config $config
$resolvedVoice = Resolve-VoiceRecord -ConfiguredVoiceKey $config.VoiceKey -ConfiguredVoiceName $config.VoiceName
if ($resolvedVoice) {
    Set-CurrentVoice -VoiceKey $resolvedVoice.Key -Quiet
}

$script:Form = [SpeakFlowHotkeyWindow]::new()
[void]$script:Form.Handle
$script:Form.Add_HotkeyPressed({
    param([int]$HotkeyId)

    switch ($HotkeyId) {
        101 { Read-SelectedText }
        102 { Read-ClipboardText }
        103 { Stop-Speaking }
        104 { Stop-App }
    }
})

$script:Tray = [System.Windows.Forms.NotifyIcon]::new()
$script:Tray.Icon = [System.Drawing.SystemIcons]::Information
$script:Tray.Text = $script:AppName
$script:Tray.Visible = $true

$menu = [System.Windows.Forms.ContextMenuStrip]::new()
$menu.Items.Add((New-MenuItem -Text (Get-UiText -Key 'OpenPanel') -OnClick { Show-ControlPanel })) | Out-Null
$menu.Items.Add([System.Windows.Forms.ToolStripSeparator]::new()) | Out-Null
$script:ReadSelectedMenuItem = New-MenuItem -Text "$(Get-UiText -Key 'ReadSelected')    $(Get-UiText -Key 'MenuUnregistered')" -OnClick { Read-SelectedText -FromToolUi }
$script:ReadClipboardMenuItem = New-MenuItem -Text "$(Get-UiText -Key 'ReadClipboard')      $(Get-UiText -Key 'MenuUnregistered')" -OnClick { Read-ClipboardText }
$script:StopMenuItem = New-MenuItem -Text "$(Get-UiText -Key 'Stop')        $(Get-UiText -Key 'MenuUnregistered')" -OnClick { Stop-Speaking }
$menu.Items.Add($script:ReadSelectedMenuItem) | Out-Null
$menu.Items.Add($script:ReadClipboardMenuItem) | Out-Null
$menu.Items.Add($script:StopMenuItem) | Out-Null
$menu.Items.Add([System.Windows.Forms.ToolStripSeparator]::new()) | Out-Null

$script:VoiceMenu = [System.Windows.Forms.ToolStripMenuItem]::new((Get-UiText -Key 'VoiceMenu'))
foreach ($voice in $script:Voices) {
    $voiceItem = [System.Windows.Forms.ToolStripMenuItem]::new($voice.DisplayName)
    $voiceItem.Tag = $voice.Key
    $voiceItem.Add_Click({
        param($sender, $eventArgs)
        Set-CurrentVoice -VoiceKey ([string]$sender.Tag) -Persist
    })
    $script:VoiceMenu.DropDownItems.Add($voiceItem) | Out-Null
}
Update-VoiceMenuChecks
$menu.Items.Add($script:VoiceMenu) | Out-Null
$menu.Items.Add([System.Windows.Forms.ToolStripSeparator]::new()) | Out-Null
$script:QuitMenuItem = New-MenuItem -Text "$(Get-UiText -Key 'Quit')        $(Get-UiText -Key 'MenuUnregistered')" -OnClick { Stop-App }
$menu.Items.Add($script:QuitMenuItem) | Out-Null

$script:Tray.ContextMenuStrip = $menu
$script:Tray.Add_DoubleClick({ Show-ControlPanel })

$script:ForegroundTimer = [System.Windows.Forms.Timer]::new()
$script:ForegroundTimer.Interval = 300
$script:ForegroundTimer.Add_Tick({ Update-LastExternalWindow })
$script:ForegroundTimer.Start()

$hotkeyRegistration = Register-AppHotkeys -Form $script:Form
Ensure-Directory -Path $script:AudioExportRoot | Out-Null
Ensure-Directory -Path $script:CacheRoot | Out-Null
if ($script:ShouldSaveConfigAfterStartup) {
    Save-Config
}
if ($script:ConfigReadWarning) {
    Show-Notice -Message $script:ConfigReadWarning -Icon Warning
}
if ($script:OneCoreVoiceWarning) {
    Show-Notice -Message $script:OneCoreVoiceWarning -Icon Warning
}
if ($hotkeyRegistration.Warnings.Count -gt 0) {
    Show-Notice -Message ("部分自定义热键无效，已使用默认候选：`n" + ($hotkeyRegistration.Warnings -join "`n")) -Icon Warning
}
if ($hotkeyRegistration.Failed.Count -gt 0) {
    Show-Notice -Message ("以下功能没有注册到可用热键，请使用控制面板按钮：`n" + ($hotkeyRegistration.Failed -join "`n")) -Icon Warning
}
elseif ($hotkeyRegistration.Fallbacks.Count -gt 0) {
    Show-Notice -Message ("部分首选热键被占用，已自动改用备用热键：`n" + ($hotkeyRegistration.Fallbacks -join "`n")) -Icon Warning
}
else {
    Show-Notice -Message (Get-UiText -Key 'StartedNotice' -Args @((Get-HotkeyText -Action 'ReadSelected')))
}

if (-not $StartMinimized) {
    Show-ControlPanel
}

try {
    [System.Windows.Forms.Application]::Run($script:Form)
}
finally {
    Stop-App
}
