using System;
using System.Windows;

namespace SpeakFlow;

internal static class UiText
{
    public static string Language { get; private set; } = "zh-CN";
    public static string Get(string key) => Application.Current.TryFindResource(key) as string ?? key;
    public static void Apply(string language)
    {
        Language = language;
        int column = language switch { "zh-TW" => 2, "en-US" => 3, "ja-JP" => 4, _ => 1 };
        foreach (string row in Rows.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] cells = row.TrimEnd('\r').Split('|');
            Application.Current.Resources[cells[0]] = cells[column].Replace("\\n", "\n");
        }
    }
    private const string Rows = """
Workspace|你的声音工作台|你的聲音工作台|WORKSPACE|ワークスペース
ReadPage|朗读工作台|朗讀工作台|Reading studio|読み上げ
VoicesPage|语音库|語音庫|Voice library|音声ライブラリ
HotkeysPage|快捷键|快捷鍵|Shortcuts|ショートカット
SettingsPage|设置|設定|Settings|設定
ReadSubtitle|让文字成为声音，专注于你想听的内容。|讓文字成為聲音，專注於你想聽的內容。|A little space for words. A voice to bring them to life.|テキストを音声に。聞きたい内容に集中しましょう。
VoicesSubtitle|找到适合内容的声音，选择后即可试听。|找到適合內容的聲音，選擇後即可試聽。|Find the right voice. Select one and give it a listen.|内容に合う音声を選んで試聴できます。
HotkeysSubtitle|不切换窗口，也能随时开始和停止朗读。|不切換視窗，也能隨時開始和停止朗讀。|Read and stop without leaving the app you are in.|ウィンドウを切り替えずに読み上げを操作。
SettingsSubtitle|让 SpeakFlow 适合你的使用习惯。|讓 SpeakFlow 適合你的使用習慣。|Make yourself at home.|SpeakFlow を使いやすく。
TrayHintTitle|随时待命|隨時待命|Always within reach|いつでも使えます
TrayHint|关闭或最小化窗口后，仍可通过托盘和快捷键使用。|關閉或最小化視窗後，仍可透過系統匣和快捷鍵使用。|Close or minimize to keep reading from the tray and shortcuts.|閉じる・最小化後もトレイとキーから操作できます。
HideTray|收起到托盘|收起至系統匣|Hide to tray|トレイに格納
EditorLabel|朗读文本|朗讀文字|Your text|テキスト
EditorPlaceholder|在这里输入或粘贴文字。\n\n一段文章、一份笔记，或下一条视频的旁白。|在這裡輸入或貼上文字。\n\n一段文章、一份筆記，或下一段影片的旁白。|Type or paste your text here.\n\nAn article, a note, or the narration for your next video.|ここにテキストを入力・貼り付け。\n\n記事やメモ、動画のナレーションなど。
Clear|清空|清空|Clear|消去
Paste|粘贴文本|貼上文字|Paste text|貼り付け
ReadSelected|朗读选中文本|朗讀選取文字|Read selection|選択範囲を読む
ReadClipboard|朗读剪贴板|朗讀剪貼簿|Read clipboard|クリップボードを読む
VoiceSelect|选择声音|選擇聲音|Choose a voice|音声を選ぶ
AllVoices|全部语音|全部語音|All voices|すべての音声
LocalVoices|本机 · 离线|本機 · 離線|Local · offline|ローカル・オフライン
HelloModelVoices|第三方模型|第三方模型|Third-party models|外部モデル
HelloModelConnection|第三方模型接入 · HelloModel|第三方模型接入 · HelloModel|Third-party model connection · HelloModel|外部モデル接続 · HelloModel
HelloModelHint|支持本机、局域网及 Tailscale。远程连接须填写推理 API Key；普通 HTTP 局域网仅建议用于可信网络。文字只发送至所选 HelloModel，不会自动切换在线语音。|支援本機、區域網路及 Tailscale。遠端連線需要推理 API Key，HTTP 僅適用於受信任網路。不會自動切換線上語音。|Supports loopback, private LAN and Tailscale. Remote connections require an inference API key. Use HTTP only on trusted networks. No online fallback.|ローカル、LAN、Tailscale に対応。リモート接続には API キーが必要です。オンライン音声には自動切替しません。
HelloModelUrl|HelloModel API 地址|HelloModel API 位址|HelloModel API URL|HelloModel API URL
HelloModelModel|模型 ID（留空自动识别已加载模型）|模型 ID（留空自動辨識已載入模型）|Model ID (blank to discover loaded models)|モデルID（空欄で自動検出）
HelloModelKey|API Key（仅本次会话，可留空）|API Key（僅本次工作階段，可留空）|API key (optional, session only)|APIキー（今回のみ、省略可）
HelloModelRefresh|保存并刷新音色|儲存並重新整理音色|Save and refresh voices|保存して音色を更新
HelloModelNoVoices|未发现本地语音模型。请在 HelloModel 加载语音合成模型后刷新。|未發現本地語音模型。請在 HelloModel 載入後重新整理。|No local TTS model found. Load one in HelloModel and refresh.|ローカル音声モデルがありません。HelloModel で読み込んで更新してください。
HelloModelUnavailable|本地语音暂不可用，请检查 HelloModel 后刷新。|本地語音暫不可用，請檢查 HelloModel 後重新整理。|Local voices unavailable. Check HelloModel and refresh.|ローカル音声を利用できません。HelloModel を確認して更新してください。
HelloModelLoaded|可用本地音色|可用本地音色|Available local voices|利用可能なローカル音色
OnlineVoices|Edge · 在线|Edge · 線上|Edge · online|Edge・オンライン
OnlinePrivacy|Edge 语音将文本发送至 Microsoft；第三方模型仅发送至配置的服务。Windows 语音可离线使用。|Edge 語音將文字傳送至 Microsoft；第三方模型僅傳送至設定的服務。Windows 語音可離線使用。|Edge sends text to Microsoft; third-party models use the configured service. Windows voices work offline.|Edge は Microsoft に送信します。外部モデルは指定サービスのみ、Windows 音声はオフラインです。
SearchVoices|搜索语音名称或语言|搜尋語音名稱或語言|Search by voice or language|音声名・言語を検索
TestVoice|试听声音|試聽聲音|Preview voice|音声を試聴
Sample|欢迎使用 SpeakFlow。让文字成为声音，轻松聆听每一个想法。|歡迎使用 SpeakFlow。讓文字成為聲音，輕鬆聆聽每一個想法。|Welcome to SpeakFlow. Give your words a voice, and listen at your own pace.|SpeakFlow へようこそ。テキストを音声に変えて、自分のペースで聞きましょう。
HotkeyHint|使用 Ctrl、Alt 或 Shift 组合 A–Z、0–9、F1–F12。快捷键被占用时会显示实际生效的替代组合。|使用 Ctrl、Alt 或 Shift 組合 A–Z、0–9、F1–F12。快捷鍵被佔用時會顯示實際生效的替代組合。|Combine Ctrl, Alt or Shift with A–Z, 0–9 or F1–F12. If a shortcut is occupied, its active alternative appears here.|Ctrl・Alt・Shift と A–Z、0–9、F1–F12 を組み合わせます。競合時は有効な代替キーを表示します。
Action|操作|操作|Action|操作
Shortcut|快捷键设置|快捷鍵設定|Preferred shortcut|設定キー
ActiveShortcut|实际生效|實際生效|Active shortcut|有効なキー
Stop|停止|停止|Stop|停止
Exit|退出 SpeakFlow|結束 SpeakFlow|Exit SpeakFlow|SpeakFlow を終了
SaveHotkeys|保存快捷键|儲存快捷鍵|Save shortcuts|キーを保存
Language|界面语言|介面語言|Interface language|表示言語
LanguageHint|更改后立即生效。|變更後立即生效。|Changes apply immediately.|変更はすぐに反映されます。
Startup|开机启动|開機啟動|Launch at sign-in|ログイン時に起動
StartupHint|登录 Windows 后，自动在托盘待命。|登入 Windows 後，自動在系統匣待命。|Start quietly in the tray when you sign in to Windows.|Windows ログイン時にトレイで起動します。
Enable|启用|啟用|Enable|有効にする
Disable|停用|停用|Disable|無効にする
UpdateStartup|更新为当前版本|更新為目前版本|Use this version|このバージョンに更新
ReplaceStartup|重建启动项|重建啟動項|Replace shortcut|起動設定を作り直す
StartupCurrent|已启用，登录后以当前版本在托盘启动。|已啟用，登入後以目前版本在系統匣啟動。|Enabled. This version starts in the tray at sign-in.|有効です。このバージョンがログイン時にトレイで起動します。
StartupOther|检测到旧版或其他位置的启动项，可点击更新。|偵測到舊版或其他位置的啟動項，可點擊更新。|An existing shortcut points to another version or location. You can update it here.|別のバージョンまたは場所への起動設定があります。ここで更新できます。
StartupUnreadable|现有启动项无法读取，可手动重建。|現有啟動項無法讀取，可手動重建。|The existing startup shortcut cannot be read. You can replace it.|既存の起動設定を読み取れません。作り直せます。
PortablePaths|文件与保存位置|檔案與儲存位置|Files & folders|ファイルと保存先
PortableHint|默认跟随程序目录。复制软件文件夹即可携带配置与音频。|預設跟隨程式目錄。複製軟體資料夾即可攜帶設定與音訊。|Defaults stay with the app. Copy its folder to take your settings and audio with you.|初期設定ではアプリのフォルダーに保存します。フォルダーごとコピーして持ち運べます。
ConfigFile|配置文件|設定檔|Settings file|設定ファイル
AudioFolder|音频保存目录|音訊儲存目錄|Audio export folder|音声の保存先
Browse|选择…|選擇…|Browse…|選択…
SavePaths|保存路径|儲存路徑|Save locations|保存先を保存
OpenAudio|打开音频目录|開啟音訊目錄|Open audio folder|音声フォルダーを開く
About|SpeakFlow 3.1 · Windows 桌面版 · MIT License\n本机语音离线处理。不记录剪贴板历史和朗读文本。|SpeakFlow 3.1 · Windows 桌面版 · MIT License\n本機語音離線處理。不記錄剪貼簿歷史和朗讀文字。|SpeakFlow 3.1 · Windows desktop · MIT License\nLocal speech stays offline. Clipboard history and spoken text are not logged.|SpeakFlow 3.1 · Windows デスクトップ版 · MIT License\nローカル音声はオフライン処理。クリップボード履歴と読み上げ文は記録しません。
LoadingVoices|正在加载语音…|正在載入語音…|Loading voices…|音声を読み込み中…
Ready|准备就绪|準備就緒|Ready when you are|準備完了
Export|导出音频|匯出音訊|Export audio|音声を書き出す
Play|开始朗读|開始朗讀|Read aloud|読み上げる
PlaybackSpeed|播放速度|播放速度|Playback speed|再生速度
PlaybackSpeedHint|立即调整朗读速度，导出音频仍为原速。|立即調整朗讀速度，匯出音訊仍為原速。|Changes reading speed immediately. Exported audio stays at its original speed.|読み上げ速度はすぐに変わります。書き出す音声は元の速度です。
PlaybackSpeedSaveFailed|本次播放速度已生效，但未能保存；重启后可能恢复原设置|本次播放速度已生效，但未能儲存；重新啟動後可能恢復原設定|Playback speed applied for this session but could not be saved; restarting may restore the previous setting|今回の再生速度は変更されましたが、保存できませんでした。再起動後は元の設定に戻る場合があります
Generating|正在准备朗读…|正在準備朗讀…|Preparing to read…|読み上げを準備中…
ReadingSelection|正在读取选中文字…|正在讀取選取文字…|Reading selected text…|選択テキストを取得中…
Playing|正在朗读|正在朗讀|Reading aloud|読み上げ中
Exporting|正在导出…|正在匯出…|Exporting audio…|書き出し中…
Stopped|已停止|已停止|Stopped|停止しました
Completed|朗读完成|朗讀完成|Finished reading|読み上げ完了
Saved|已保存|已儲存|Saved|保存しました
EmptyText|没有可朗读的文本，请先输入、粘贴或选中文字。|沒有可朗讀的文字，請先輸入、貼上或選取文字。|There is no text to read. Type, paste or select some text first.|テキストがありません。入力・貼り付け・選択してください。
NoVoice|没有可用语音。请检查 Windows 语音设置。|沒有可用語音。請檢查 Windows 語音設定。|No voices are available. Check Windows speech settings.|利用できる音声がありません。Windows の音声設定を確認してください。
Failed|操作未完成|操作未完成|Could not complete this action|操作を完了できませんでした
OnlineFailed|在线语音暂时不可用。请检查网络或选择本机语音后重试。|線上語音暫時無法使用。請檢查網路或選擇本機語音後重試。|Online speech is unavailable. Check your connection or try a local voice.|オンライン音声を利用できません。接続を確認するか、ローカル音声をお試しください。
Busy|请先停止当前操作。|請先停止目前操作。|Stop the current operation first.|現在の操作を停止してください。
OpenWindow|打开 SpeakFlow|開啟 SpeakFlow|Open SpeakFlow|SpeakFlow を開く
Unregistered|未注册|未註冊|Unavailable|未登録
TooLong|文本最多支持 2000 字，请分段朗读。|文字最多支援 2000 字，請分段朗讀。|Please split this text into sections of up to 2,000 characters.|テキストを 2,000 文字以内に分割してください。
DuplicateHotkeys|不同操作不能使用同一快捷键。|不同操作不能使用相同快捷鍵。|Each action needs a different shortcut.|操作ごとに異なるキーを指定してください。
Local|本机|本機|Local|ローカル
Online|在线|線上|Online|オンライン
TruncatedPaste|已粘贴前 2000 字，剩余文字请分段处理。|已貼上前 2000 字，剩餘文字請分段處理。|Pasted the first 2,000 characters. Process the rest in a separate section.|最初の 2,000 文字を貼り付けました。残りは分割して処理してください。
""";
}
