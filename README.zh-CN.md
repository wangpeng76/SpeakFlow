# SpeakFlow v2.0

## 1. 结论

这是一个 Windows 常驻托盘文字朗读和文本转语音工具，适合日常阅读、剪贴板朗读、文本框朗读和自媒体旁白音频生成。

本地 v2.0 目录已经按用途拆分：

```text
app\            直接运行的软件和运行时数据，不作为源码提交
github-repo\    准备开源到 GitHub 的源码仓库
private-docs\   不开源的原型、检查清单和内部资料
```

HTML GUI 原型暂不进入 GitHub，因为它还不是已完整实现的产品文档。

v2.0 在 v1.0 的基础上做了四件事：

- 主界面改成深色左侧导航 GUI；
- 增加“文本框朗读”和“文本转音频文件”；
- 默认使用绿色便携路径，配置、缓存和音频默认都保存在程序目录内。
- 增加界面语言切换，暂时支持 English、简体中文、繁體中文。

## 2. 常用功能

- `朗读选中文本`：在任意应用中选中文字后触发朗读。
- `朗读剪贴板`：朗读当前剪贴板文字。
- `朗读文本框`：朗读工具内文本框中的文字，最多 2000 字。
- `默认测试文字`：每次启动都会恢复一段简短介绍，方便新用户直接测试朗读。
- `导出音频`：把文本框中的文字导出为音频文件。
- `停止朗读`：立即停止当前朗读。
- `语音选择`：支持 Windows 本机语音和 Edge 在线 TTS。
- `热键设置`：支持自定义全局热键，冲突时会显示实际生效热键。
- `开机自启`：支持当前用户启动项。

默认热键：

```text
Ctrl+Alt+R  朗读选中文本
Ctrl+Alt+C  朗读剪贴板
Ctrl+Alt+S  停止朗读
Ctrl+Alt+Q  退出工具
```

## 3. 语音和音频导出

语音来源：

- Windows SAPI Desktop 语音，例如 `Microsoft Huihui Desktop`；
- Windows OneCore 语音，例如 `Microsoft Yaoyao`、`Microsoft Kangkang`；
- Edge 在线自然语音，例如 `Microsoft Xiaoxiao Neural`、`Microsoft Yunxi Neural`。

Edge 在线 TTS 不要求用户电脑安装 Edge 浏览器，但需要联网访问 Microsoft 在线语音服务。公司网、校园网、防火墙、代理或地区网络策略都可能导致不可用；如果 Edge 在线 TTS 无法使用，可以切换到 Windows 本机语音作为离线回退。

音频导出规则：

- 选择 `Edge 在线 TTS` 语音时，导出为 `MP3`；
- 选择 Windows 本机语音时，导出为 `WAV`；
- 默认保存目录：程序目录下的 `audio\`。
- 可以在“设置与关于”里自定义音频保存目录。

## 4. 配置路径

v2.0 默认把用户配置写在程序目录中，方便复制到其他电脑继续使用。

运行时路径：

```text
用户配置：app\config.json 或构建输出目录下的 config.json
配置指针：app\config-location.json（仅当你自定义配置文件路径时生成）
临时缓存：app\cache\
音频导出：app\audio\
```

如果要把配置文件或音频目录放到其他位置，可以在 GUI 的“设置与关于”页面修改路径并保存。

如果从之前的 v2.0 版本升级，程序会尝试读取旧 AppData 配置，但后续保存会回到程序目录或你手动设置的配置路径。

## 5. 启动方式

绿色版直接双击：

```text
app\SpeakFlow.exe
```

源码运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File ".\src\Start-SpeakFlow.ps1"
```

后台启动：

```powershell
".\build\app\SpeakFlow.exe" --minimized
```

如果是在当前本地工作区中构建，输出目录会优先使用同级的 `..\app\SpeakFlow.exe`；如果是单独 clone 这个 GitHub 仓库，输出目录是 `.\build\app\SpeakFlow.exe`。

## 6. 开发阶段构建

重新构建 exe：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\Build-Launcher.ps1"
```

开发测试阶段使用：

```text
build\app\SpeakFlow.exe
```

不需要每次生成 `dist\` 发布包，避免出现多份重复程序。

准备 GitHub Release 或发给别人使用时，再生成绿色包：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\Package-Release.ps1" -Version 2.0
```

生成目录：

```text
dist\SpeakFlow-2.0\
```

## 7. 可选安装

v2.0 仍提供轻量安装脚本，但更推荐直接作为绿色便携程序使用。

如果确实要复制成一个独立程序目录，建议指定非 C 盘路径：

```text
D:\Tools\SpeakFlow
```

安装：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\Install-App.ps1" -InstallDir "D:\Tools\SpeakFlow"
```

卸载：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\Uninstall-App.ps1"
```

这个安装脚本不需要管理员权限。后续如果要发布标准安装包，可以继续用 Inno Setup 或 NSIS 把同样的文件打包成安装器。

## 8. 隐私边界

- Windows 本机语音：默认本机处理，不发送文本到外网。
- Edge 在线 TTS：不要求安装 Edge 浏览器，但需要联网，会把本次朗读或导出的文本发送到 Microsoft 在线语音服务。
- Edge 在线 TTS 可能受地区网络、公司网、校园网、防火墙或代理影响；不可用时可切换到 Windows 本机语音离线使用。
- 本工具不修改任何目标应用，不注入页面，不读取历史聊天记录。
- 本工具不保存剪贴板历史；导出的音频文件只保存到你选择的位置。

## 9. 版本目录

当前项目按版本拆分：

```text
v1.0\  初代版本归档
v2.0\  当前开发版本
```

v1.0 保留旧版本所有文件；v2.0 从 v1.0 复制后继续开发。

## 10. License

MIT License. See `LICENSE`.
