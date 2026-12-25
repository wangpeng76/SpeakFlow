# SpeakFlow 3.0

SpeakFlow 是使用 C# / WPF 编写的 Windows 文字朗读软件，可朗读其他软件中的选中文字、剪贴板文字和工作台内输入的内容。它以正常 Windows EXE 运行，不会在后台启动 PowerShell、脚本窗口或浏览器。

## 下载

请从 [GitHub Releases](https://github.com/wangpeng76/SpeakFlow/releases) 下载发布文件：

- `SpeakFlow-3.1.2-win-x64-setup.exe`：推荐普通用户使用的安装包。
- `SpeakFlow-3.1.2-win-x64-portable.zip`：解压即用的绿色版。
- `SHA256SUMS.txt`：两个发布文件的完整性校验值。

当前发布文件尚未进行代码签名，Windows SmartScreen 可能显示“未知发布者”。运行下载文件前，请先对照 `SHA256SUMS.txt` 验证 SHA-256。

## 安装、启动与托盘

支持 Windows 10 2004 及以上版本和 Windows 11 x64，无需另外安装 .NET。面向普通用户推荐运行安装包：

```text
SpeakFlow-3.1.2-win-x64-setup.exe
```

安装包只为当前用户安装到 `%LocalAppData%\Programs\SpeakFlow`，不需要管理员权限；自动创建开始菜单入口，桌面快捷方式可选。需要绿色使用时，解压 `SpeakFlow-3.1.2-win-x64-portable.zip` 即可。两种版本都包含 .NET 运行时；部分运行时组件会自动解压到系统临时目录。

- 最小化或关闭窗口：收起到系统托盘，朗读和快捷键继续可用。
- 双击托盘图标：恢复窗口。
- 托盘右键菜单或 Ctrl+Alt+Q：彻底退出。
- 再次双击 EXE：唤回已有实例。
- 支持调整窗口大小、最大化和高 DPI 显示。
- 窗口隐藏时触发朗读，会在屏幕底部显示不抢焦点的安静进度提示。

## 功能

朗读工作台支持选中文本、剪贴板和文本框朗读；文本最多 2000 字。启动时提供简短测试文字。右侧选择声音，底部执行朗读、停止和导出。

语音库支持搜索及试听。SAPI、OneCore 本机语音离线运行并导出 WAV；23 个 Edge 在线语音导出 MP3。在线语音会将本次文本发送至 Microsoft，需要联网，不要求安装 Edge 浏览器。

界面支持简体中文、繁體中文、English 和日本語。快捷键、声音和保存位置可在软件内设置。

底部和系统托盘右键菜单中的“播放速度”支持 0.75×、1.0×、1.25×、1.5×、1.75×、2.0×，两处选择实时同步，朗读中切换立即生效并自动记住。各类朗读与试听共用倍速，导出的 WAV/MP3 保持原速。

默认快捷键：

| 操作 | 快捷键 |
| --- | --- |
| 朗读选中文本 | Ctrl+Alt+R |
| 朗读剪贴板 | Ctrl+Alt+C |
| 停止 | Ctrl+Alt+S |
| 退出 | Ctrl+Alt+Q |

快捷键被占用时，设置页会显示实际生效的替代组合。选区朗读会临时复制文字，并在剪贴板没有被其他操作改变时恢复原内容；遇到无法安全备份的格式会提示处理方法。

## 便携配置

默认配置 `config.json`、缓存 `cache/`、导出音频 `audio/` 均跟随 EXE 所在目录。可在设置页修改配置文件和音频目录；原有 JSON 字段和 `config-location.json` 指针兼容。保存配置时保留旧文件备份；损坏的配置不会被默认设置直接覆盖。软件不保存朗读文本或剪贴板历史。

普通朗读不会保留导出文件：在线语音返回 MP3 数据，本机语音返回 WAV 数据，播放器使用的临时缓存会在播放完成或程序退出时删除。只有用户主动点击“导出音频”才会保留文件。

迁移旧版时，把已有 config.json、config-location.json 和相关音频文件夹复制到新 EXE 旁；应用内路径迁移保留原配置文件。旧版源码保留作参考，不进入新版运行包。

## 开发

需要 .NET 8 SDK。构建脚本使用 PowerShell，软件运行不需要。

```powershell
# 增量开发构建（不发布）：build\app\SpeakFlow.exe，需要本机 .NET 8 Desktop Runtime
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1

# 单文件便携构建：build\portable\SpeakFlow.exe
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1 -SelfContained

# 安装包、绿色 ZIP 和 SHA-256 清单（需要 Inno Setup）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 3.1.2
```

首次编译需要联网还原 Windows SDK 引用包。开发版要保留整个 build/app 目录的依赖文件；便携版只需 EXE 即可启动。

日常修改复用 `build/cache` 中的固定 SDK 缓存，不执行 `clean`，不新建时间戳整包。只有明确需要便携版或发布包时才运行对应命令；源码目录不再存放 `bin/obj`。

日常离线自检不需要便携打包：

```powershell
$artifacts = Join-Path $PWD 'build\verification\current'
$test = Start-Process .\build\app\SpeakFlow.exe -ArgumentList "--self-test --artifacts-dir `"$artifacts`"" -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

测试目录非空时拒绝覆盖，先保留证据并确认具体清理路径。运行 `scripts/Get-BuildArtifactInventory.ps1` 可只读查看候选及保护项，详见[产物治理说明](docs/build-artifacts.md)。脚本不会自动删除旧产物。

发布前应运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-ReleasePackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-InstallerPackaging.ps1
$artifacts = Join-Path $PWD 'build\verification\current'
$test = Start-Process .\build\portable\SpeakFlow.exe -ArgumentList "--self-test --artifacts-dir `"$artifacts`"" -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

详见 [使用说明](docs/usage.md)、[开发说明](docs/development.md)、[发布说明](docs/release.md) 和 [隐私说明](docs/privacy.md)。项目采用 [MIT License](LICENSE)。

## HelloModel 本地 AI 语音

在 HelloModel 中加载语音合成模型（如 Qwen3-TTS-12Hz-1.7B-Base），再到 SpeakFlow 设置中的 HelloModel 区域刷新音色。默认连接本机 http://127.0.0.1:8080/v1，也支持 HelloModel 的局域网与 Tailscale 地址（远程必须填写推理 API Key）。模型 ID 留空可自动发现已加载的语音模型。若本机要求 API Key，请填入 HelloModel 的推理密钥（仅保留在当前会话，不写入配置）。朗读工作台可在第三方模型分类中选择音色，继续使用原有的快捷键、剪贴板、试听、变速和 WAV 导出。失败时不自动回退到在线语音。