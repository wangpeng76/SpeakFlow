# Edge 在线语音修复验证

日期：2026-10-13。环境：本机 Windows x64、.NET 8。按现有 `bin/obj` 缓存增量构建，版本号仍为 3.0.0。

## 原因与修改

当前软件的旧合成地址 `speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1` 在 WebSocket 握手时返回 HTTP 403。相同机器和网络改用 `api.msedgeservices.com/tts/cognitiveservices/websocket/v1` 后，晓晓、云希和英语 Aria 均成功返回音频。这与 [edge-tts 故障报告 #490](https://github.com/rany2/edge-tts/issues/490) 和 [迁移方案 #491](https://github.com/rany2/edge-tts/pull/491) 一致；上述社区报告不代表微软发布了正式停用公告。

- 合成地址改为新地址，客户端标识参数改为 `Ocp-Apim-Subscription-Key`。
- 保留现有客户端标识、时间哈希算法、23 个声音及 MP3 格式，未引入新依赖。
- 首次回归时，云希的一次请求遇到 HTTP 429。因此补上只针对握手 429 的重试：总共最多三次连接，每次创建新连接并生成当前时间的哈希。
- 优先使用服务端 `Retry-After`（秒数或 HTTP 日期），没有有效值时等待 2 秒、4 秒。服务端要求等待超过 30 秒时直接提示限流，避免提前重试。
- 等待支持取消，保留单次连接 20 秒及整个生成过程 2 分钟的超时。403 和其他错误不会按限流重试；持续 429 显示明确的限流提示。

## 验证结果

增量构建成功，0 个错误。存在 NuGet 漏洞数据源不可访问的 `NU1900` 警告；本次使用已还原的依赖，没有新增依赖。

最终执行 `SpeakFlow.exe --self-test --online-test --playback-test`：20 项 PASS、0 FAIL，退出码 0。结果：

`build/verification/history/src/SpeakFlow.App/bin/Release/net8.0-windows10.0.19041.0/verification/20261013-165415-600/results.json`

2026-10-13 产物治理时已一次性复制至上述历史位置，报告内容及当时的原始产物路径字段保持不变；治理未重复在线测试。

| 声音 | 返回 MP3 字节数 | 1×→2× 实测进度倍率 | 2×→1× 实测进度倍率 |
|---|---:|---:|---:|
| zh-CN-XiaoxiaoNeural | 20,448 | 2.05 | 1.00 |
| zh-CN-YunxiNeural | 20,016 | 2.05 | 1.00 |
| en-US-AriaNeural | 20,880 | 2.05 | 1.00 |

六次倍速切换均检测到本进程非零音频输出峰值，并检查保留播放位置、停止、重新打开及退出释放。现有配置、主界面/托盘同步、原速导出、本机 SAPI/OneCore 和四语言布局检查也通过。

另外使用仅监听本机回环地址的模拟服务检查了以下六种情况，全部通过：

- 持续 429 在三次请求后终止。
- 等待重试期间取消，约 0.26 秒退出且仅发出一次请求。
- `Retry-After: 31` 直接提示限流，仅发出一次请求。
- 403 不重试，仅发出一次请求。
- 前两次 429、第三次成功时，使用新连接恢复。
- 缺少 `Retry-After` 时，等待约 2.02 秒后第二次连接成功。

模拟代码保存在忽略的 `build/edge-diagnostics/RateLimitProbe.cs`；验证时仅在内存中的源码副本替换目标地址，正式源码和配置未引入可修改的测试地址。

## 本地交付与限制

当前增量测试程序：`build/app/SpeakFlow.exe`。产物治理后复用 `build/cache`，需保留同目录依赖，并使用 .NET 8 Desktop Runtime。旧源码目录程序不再作为当前开发入口。

本次未重建 `dist` 发布包，未提交或推送 Git。验证覆盖上述三个在线声音及当前机器，未宣称所有声音、网络和 Windows 版本都已实测；Microsoft 在线服务仍可能返回限流或临时故障。
