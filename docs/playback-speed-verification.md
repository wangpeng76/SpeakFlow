# 播放倍速开发与验证记录

日期：2026-09-15。环境：Windows build 26200，.NET SDK 8.0.423。

## 历史验收：已接入 WinRT，自动化验收通过

已实现底部六档倍速选择、实时设置、配置保存与兼容、多语言文字和导出原速提示。旧配置使用 1.0×，无效数值恢复默认；保存失败保留会话速度并说明错误。经用户确认，播放组件已替换为 Windows 自带的 WinRT MediaPlayer。语音合成及导出格式沿用原实现，未增加包依赖。

最终单文件测试版通过 18 项完整回归，包括本机 WAV、在线 MP3、实际音频输出、原速恢复、停止后重播、错误后恢复及文件释放。选中文字的测试注入固定选区文本，不读取真实剪贴板；托盘和快捷键使用同一个朗读入口，未单独进行真人桌面操作验收。

原计划的 WPF MediaPlayer 在 Edge MP3 播放中切换倍速时出现可重复的长段静音，2× 恢复到 1× 还可能停滞。此问题在最终 WinRT 版本未再复现；下文保留旧草稿及原型证据作为技术选择依据。

## 验证证据

- 最终程序：18 项通过、0 失败。SAPI、OneCore、Edge 的应用内 1×→2×、2×→1× 检查均通过；每次切换同时检测自身进程音频峰值，防止“进度变化但没有声音”。
- 实际朗读流程：准备期间修改速度在播放开始时生效；停止后可重新朗读固定选区；1× 和 2× 设置下导出的同一句 SAPI 音频时长均为 3.8636281 秒。
- 生命周期：停止活动播放、损坏/缺失来源报错、报错后重播、退出时取消、独占打开已释放的音频文件均通过。原生回调回到 UI 线程处理，已关闭会话的延迟事件不会影响下一次朗读。
- 离线自检：16 项通过，包含配置往返、坏配置保护、倍速控件、四语言、960/1180 宽度以及 96/192 DPI 离屏渲染。本机 SAPI 和 OneCore 的播放中变速、位置连续性、恢复原速与停止检查通过。
- WPF 固定档位探针：3 类文件 × 6 档速度，18 项有非零音频峰值且耗时近似符合倍速。该结果仅能证明固定档位可用，不能证明实时切换可靠。
- WPF 实时探针：固定 Edge MP3 在约 0.38 秒从 1× 切到 2×，随后约 1.2 秒会话音频峰值为零；2× 切回 1× 发生超时。保持位置重新定位、暂停后刷新也未解决。
- 独立 WinRT 原型：相同 Edge MP3 的 1×→2×、2×→1× 均完成，切换缓冲约 0.1–0.2 秒后音频继续，未复现 WPF 的长段静音或停滞。
- WinRT 固定档位：3 类文件 × 6 档速度，18 项通过。SAPI 原速 3.09 秒、2× 1.54 秒；OneCore 原速 3.28 秒、2× 1.68 秒；Edge 原速 3.45 秒、2× 1.74 秒。

音频探针读取自身进程的 Windows 音频会话峰值，不读取麦克风或其他应用的声音。峰值与时长不能替代主观音质试听；尚未做跨 Windows 版本和实体高 DPI 屏幕验证。

## 本地成果与复现

2026-10-13 治理更新：当前开发程序为 `build/app/SpeakFlow.exe`。下面是历史版本的验收记录，不是当前程序推荐；旧预览二进制已列为待确认回收项，验证证据一次性保存在 `build/verification/history/`。历史报告内部的原始路径字段未改写。

- 历史托盘倍速版：`build/speed-tray-20260916/SpeakFlow.exe`。系统托盘右键菜单新增“播放速度”子菜单，六档速度显示当前勾选项；托盘与主界面双向同步，并共用实时播放和设置保存逻辑。完整回归 18 项通过、0 失败，结果在 `build/verification/history/build/speed-tray-20260916/verification/20260916-220745-226/results.json`。
- 历史紧凑底栏版：`build/speed-compact-20260915/SpeakFlow.exe`。状态、56px 短进度条、倍速和朗读按钮位于同一排，底栏约 61px 高；当前声音名称保留在状态区域的悬停提示中。四语言/最小窗口布局和 16 项离线自检通过，结果在 `build/verification/history/build/speed-compact-20260915/verification/20260915-232703-419/results.json`。
- 历史同排布局版：`build/speed-inline-20260915/SpeakFlow.exe`。播放速度位于“朗读选中文本、朗读剪贴板、导出音频、开始朗读”的同一行左侧；四语言、最小窗口布局检查及 16 项离线自检通过，结果在 `build/verification/history/build/speed-inline-20260915/verification/20260915-232219-667/results.json`。此调整仅涉及布局，播放逻辑沿用下述已验证版本。
- 当时最终单文件测试版：`build/speed-ready-20260915/SpeakFlow.exe`，仅记录历史产物。
- 当时最终完整回归：`build/verification/history/build/speed-ready-20260915/verification/20260915-231703-827/results.json`。同目录包含四语言渲染图、各引擎 `live-speed-results.json` 和 `reading-workflow/export-durations.json`。
- 历史单文件草稿：`build/speed-preview-20260915-draft/SpeakFlow.exe`。存在上述 MP3 实时变速问题，不作为正式交付版。
- 草稿完整回归：`build/verification/history/build/speed-preview-20260915-draft/verification/20260915-230644-308/results.json`，16 项通过、1 项失败（Edge MP3 从 2× 恢复原速时播放进度停滞）。
- 离线自检结果：`build/verification/history/build/speed-debug-20260915/verification/20260915-230141-073/results.json`。
- WPF 实时失败记录：`build/verification/history/build/speed-probe/bin/Release/net8.0-windows/probe-20260915-230201.json`。
- WinRT 实时记录：`build/verification/history/build/winrt-speed-probe/bin/Release/net8.0-windows10.0.19041.0/probe-20260915-230416.json`。
- WinRT 18 档位记录：`build/verification/history/build/winrt-speed-probe/bin/Release/net8.0-windows10.0.19041.0/probe-20260915-230533.json`。
- 两套独立探针源码分别位于 `build/speed-probe/`、`build/winrt-speed-probe/`，均为本地验证文件，不进入发布包。

开发完整自检命令：`SpeakFlow.exe --self-test --online-test --playback-test --artifacts-dir <空目录>`，固定使用 `build/verification/current`。在线/播放检查按需显式开启；未指定 `--artifacts-dir` 时仍兼容原来的 `verification/<timestamp>/`。

## 实现选择与限制

使用 `Windows.Media.Playback.MediaPlayer` 替换 WPF 播放部分，保留六档实时交互和现有语音合成。当前目标框架已引用 Windows SDK，不需要新增 NuGet 包或安装依赖。播放封装按音频创建独立会话，负责原生事件的线程切换和取消、关闭及资源释放。

倍速切换存在约 0.1–0.2 秒的原生缓冲，不重新生成语音或从头播放。不提供专业保调保证，主观音质仍建议用户试听；未宣称跨 Windows 版本已全面验证。

没有提交、推送、发布或覆盖已有安装版。沙箱内打包时 NuGet 漏洞信息请求出现 NU1900 网络警告；之后获准联网重新运行 `dotnet restore -r win-x64`，成功且没有警告。程序编译与完整回归通过。
