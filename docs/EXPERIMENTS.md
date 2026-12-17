# 实验记录与设计决策

本文记录 PhoneAudio（仓库目录与内部工程名仍为 `Linked`）的技术路线如何被实验决定，以及每个选择背后的观察与代价。逐项验收状态见 [ACCEPTANCE.md](ACCEPTANCE.md)。

## 测试环境

- iPhone 17，iOS 27.3，作为 A2DP Source。
- Windows 11 家庭版中文 build 26300 x64，18 个逻辑核；Intel 无线蓝牙（适配器地址 `<adapter-address>`）；电脑蓝牙广播名 `My-PC`。
- 默认媒体输出：`耳机 (Realtek(R) Audio)`，ID `{0.0.0.00000000}.{c4f53b95-e3f7-4431-a839-72fd1a91ca96}`；另一个活动渲染端点是静音的音箱 `扬声器 (Realtek(R) Audio)`。
- iPhone 已绑定蓝牙地址 `<iphone-address>`，A2DP Sink 接口 ID 包含 `BTHENUM\...&<iphone-address>_C00000000#...`，蓝牙 VID `0x004C` / PID `0x792E`。
- 隐藏 A2DP 采集端点：`\\?\...` 不公开枚举；通过 loopback 会话反查得到 ID `{0.0.1.00000000}.{126E2911-8FA0-4552-B843-04ED2B8913F6}`，名称为 `麦克风 (iPhone A2DP SNK)`。
- 2026-12-17 22:30 至 2026-12-18 01:05（Asia/Shanghai）期间在本机完成下述实验；后续的界面、启动项与最终构建验证在 2026-12-18 01:15 前完成。

## 1. 原生 A2DP Sink 路线

### 初始探针

Windows `AudioPlaybackConnection.GetDeviceSelector()` 仅枚举到一个匹配 A2DP Sink 的 iPhone。`TryCreateFromId` → `StartAsync` 成功 → `OpenAsync` 成功 → `State=Opened`。这证明了 A2DP Sink 控制 API 可用，但没有证明真的出声。

### 关键教训：StartAsync 不等于开始出声

第一次 3 分钟监听只调用了 `StartAsync`（`runs\discovery-1`）。iPhone 主动连上后，Session 状态变为 `Opened`，但在已启动的两个 WASAPI 回环录音里没有手机音频；只有连接建立之前的 PC 本机声音。Microsoft 文档与 AudioPlaybackConnector 源码都要求：

> `StartAsync` 让系统知道有应用愿意接收；音频要等调用 `Open`/`OpenAsync` 打开连接后才开始。

第二次监听同时调用 `StartAsync` 和 `OpenAsync`，`OpenAsync` 返回 `Success`（`elapsedMs≈1.4–2.0s`）。此后耳机渲染端点的回环数据开始连续出现，但内容只有若干段“提示音 + 数字静音”。

### 听到提示音、却听不到手机媒体声

- 用户多次确认 iPhone 正在播放音乐、音量最大；iPhone 控制中心里电脑名为 `My-PC`，并选择了它。
- 耳机端点回环在每次手机动作后出现约 0.65 秒的提示音（主频约 6075 Hz / 2533 Hz，峰值约 −6 dBFS），随后是精确数字静音约 31 秒，然后流停止。
- 同一时段，扬声器端点也录不到；两个端点都没有手机媒体音频。
- PC 自己播放的 880 Hz 测试音可以在静音的音箱端点回环里录到，排除了“静音端点无法回环”的采集盲区。
- 本机没有 AirPlay/第三方接收端；`My-PC` 不是其他接收软件。iPhone 控制中心的名称问题经排查后由用户确认是 My-PC。

Windows 音频引擎的实际渲染端点始终只有 Realtek 音箱/耳机；`麦克风 (iPhone A2DP SNK)` 是隐藏的 **采集** 端点，不是新的播放端点。媒体音频确实到达了该隐藏采集端点，只是没有被渲染到默认输出。

### 尝试已知的静音捕获 workaround

参考 N0ahTM/AudioPlaybackConnector2 的 [Issue #1](https://github.com/N0ahTM/AudioPlaybackConnector2/issues/1) 与其看门狗源码（本机仅作参考，并未作为交付物）：

- 该问题记录：Windows 蓝牙音频驱动接收并调度 A2DP 数据，但在某些连接中 capture 侧从未把音频交给音频引擎，于是“已连接但无声”；手动或自动地静音再取消静音对应音频会话可重启 capture pin。
- 我们自写 C# 原型，从活动渲染端点的音频会话中反查 `%b{guid}` 对应的隐藏采集端点，按上游策略做了：
  - 连接后踢一次；
  - 仅在检测到流、且持续无音频时最多踢 3 次；
  - 每次静音约 1 秒，再取消静音；
  - 用户手动静音的会话不触碰。
- 在 23:18 的受控测试中（用户确认开始播放并保持），自动 mute/unmute 的确作用在了 A2DP loopback 会话上（`sessionMuted=True`，随后 `unmuted=True`），但峰值仍为 0，回环依旧没有音频。
- 另测得 `IKsJackDescription.IsConnected` 在连接打开期间始终为 `True`，不随手机暂停/重新播放变化，不能作为“正在推流”的判据。
- 结论：本机这个场景没有被该 workaround 恢复。进一步直接打开隐藏端点采集拿到了真实 PCM，证明问题在 Windows 的自动渲染路径，而非蓝牙链路或手机。

上游链接：[AudioPlaybackConnector2](https://github.com/N0ahTM/AudioPlaybackConnector2)。

## 2. 直接采集与桥接验证

- 直接按隐藏端点 ID 打开 `WasapiCapture`：
  - 手机不在推流时，`AudioClient.Initialize` 可能阻塞约 30 秒，然后抛 `COMException 0x8000FFFF`（灾难性故障）；推流时通常数秒内成功；
  - 5 秒采样 `runs\directcap-test\direct.wav` 得到 4.95 秒真实音频（44.1 kHz、2 通道、float32，RMS≈0.18，峰值≈0.704）；
  - 源音频在此时段是立体声：左右声道相关系数 0.695，最大差 0.685。
- 桥接原型：隐藏端点 `WasapiCapture` → `BufferedWaveProvider`（400 ms，`ReadFully=true`，`DiscardOnBufferOverflow=true`）→ `WdlResamplingSampleProvider` 到默认输出 MixFormat（48000 Hz）→ `SampleToWaveProvider` → `WasapiOut`（Shared、event sync、100 ms，输出为默认 Multimedia 端点）。
- 2026-12-17 23:27:57–23:28:25 的 25 秒桥接测试中，用户确认从电脑耳机听到了声音；进程退出后用户立即反馈“又没了”。这一步把“能听到”与“程序在运行”明确地关联起来。
- 用户在此前已同意制作常驻应用（“好”）；后续实现保持这条桥接路线。

### 路由决定

- 仍走 A2DP Sink 与 `AudioPlaybackConnection`，不实现蓝牙协议、Codec Negotiation 或解码。
- 由于本机原生自动渲染路径不工作，应用负责从 Windows 隐藏采集端点取 PCM 并通过 WASAPI 渲染到默认输出。
- 没有花时间实现 AirPlay 接收端：A2DP 路线在桥接后已满足“能听到”，且用户没有要求换路线。
- 代价：必须常驻运行、增加 400 ms 缓冲和 WASAPI 延迟、CPU/内存开销、与系统默认输出耦合。这些都已告知用户，并列入待验证项。

## 3. 产品实现后的 60 秒证据

实现常驻 WinForms 应用（`src\Linked`）后：

- 用户选择 iPhone，点击“启用并接收”；`StartAsync` 成功、`OpenAsync` 在 1.76 秒内 Success、状态 Opened。
- 在用户开始播放并把 iPhone 输出选到电脑后，应用在 23:43:06.951 找到隐藏采集端点，23:43:12.473 采集启动（`elapsedMs=4931`），随后 `capture-ready`、`streaming-start`。
- 独立 WASAPI 回环工具（`LoopRec`，仅验收用）在 23:43:13.816–23:44:14.632 录下默认耳机端点，用户当时确认“听到了，连续”。
- 分析结果（[evidence/app-proof-1-analysis.json](evidence/app-proof-1-analysis.json)）：

  | 指标 | 值 |
  | --- | --- |
  | 时长 | 60.75 s |
  | 帧 | 2,916,000 |
  | 采样 | 48 kHz、2 ch、PCM16 |
  | 峰值 | −0.76 dBFS |
  | RMS | −21.99 dBFS |
  | 削波 | 0 样本 |
  | L/R 相关 | 0.998 |
  | 可听 50 ms 帧 | 1,195 |
  | 可听跨度 | 0.00–60.75 s |
  | ≥100 ms 静音 | 1 段，14.8–15.7 s（0.9 s） |

- 用户确认那 0.9 秒来自其切歌/暂停/缓冲，而非桥接丢失。峰值 −0.76 dBFS、零削波说明链路有足够余量；RMS 较低是因为内容本身音量较小。

## 4. 300 秒证据与立体声复核

### 300 秒录音

2026-12-17 23:48:12.461–23:53:12.965 的录音（[evidence/listen-1-analysis.json](evidence/listen-1-analysis.json)）：

| 指标 | 值 |
| --- | --- |
| 时长 | 300.44 s |
| 峰值 | −1.58 dBFS |
| RMS | −30.92 dBFS |
| 削波 | 0 样本 |
| L/R 相关 | 0.9965 |
| ≥100 ms 安静段 | 23 段（0.1–1.9 s） |
| 最长 50 ms 安静 run | 2.0 s |
| 安静 50 ms 帧（< −60 dBFS） | 479 |

- 用户确认这些安静段期间发生了切歌/暂停/缓冲；因此它们不是已证实的桥接断音。
- 但这同时说明这份 300 秒证据**不是无干扰的连续播放证明**。30–60 分钟无干扰长测仍待做。
- 在 300 秒录音前后，应用日志的最后一条 `streaming-start` 是 23:46:04；日志未出现错误。

### 左右声道是否被压成单声道？

60 秒回环的 L/R 相关系数 0.998 一度引起怀疑。复核过程：

- 一次 4.95 秒直接端点采集（`runs\directcap-test\direct.wav`）的相关系数为 0.695——那一段源是立体声。
- 但另一次直接采集（`runs\src-live-1`，23:51，同时应用仍在运行）得到 L/R 相关 0.997、最大差 0.010：那一段手机内容本身就是近乎单声道。把 60 秒回环与不同内容的源录音直接比较不可靠。
- 用与产品相同的 NAudio 重采样图做了受控测试（`.probe\StereoProbe`）：输入 44.1 kHz 双声道正弦（左 440 Hz、右 1000 Hz），输出相关为 0.000000，两声道 RMS 均约 0.283。说明该链路保留声道。
- 结论：没有证据表明桥接把立体声压成单声道；需要选一首已知立体声的曲目做最终用户侧确认。该项是最终报告的待补证据。

### 关于“立体声 44.1 kHz → 48 kHz”

隐藏采集端点报告 32-bit float 44.1 kHz/2ch，而本机默认耳机端点的共享模式 MixFormat 是 32-bit float 48 kHz/2ch。应用使用 WDL 重采样器做 44.1→48 kHz，播放通过 `WasapiOut` 共享模式。使用哪一采样率由 Windows 决定；没有强制独占模式，也没有修改系统音频设置。

## 5. CPU 调查与优化（已用真实播放的 60 秒验收）

- 旧构建推流时测得：进程占单核 61%–90%（中位数约 76%，占全部 18 核约 4%），工作集约 135–138 MB、私有内存约 54–57 MB。用户表示“我都没感觉到”明显的卡顿。
- 系统级工具显示进程 CPU 时间中内核态占比异常高（761.89 秒 CPU 中内核约 726.05 秒）；三个热线程是 ThreadPool worker，而非 UI 线程（约 0.3%）或 WASAPI 采集/播放线程（按 DOTNET trace 的样本约数毫秒到数十毫秒）。
- .NET 采样 trace 的最显眼托管递增开销落在频繁的音频端点属性轮询上：`BridgeSession.EnsureOutputCurrent`（每 200 ms）→ `AudioEndpointInfo.Read`（`PropertyStore.get_Item/Contains`、`MMDevice.get_FriendlyName`），以及每秒一次的默认输出监视。采集/渲染管线和 WDL 重采样的占比很小。
- 由此做的第一轮优化（已构建并重启，并在优化版构建上完成真实播放验收）：
  - `BridgeSession`：默认端点 ID 每 200 ms 仍检查一次；完整的 `AudioEndpointInfo.Read` 缓存 2 秒刷新一次；`ensureOutputCurrent` 在非必要循环不再持续刷新属性；
  - `ReceiverEngine`：supervisor 循环 200→400 ms；已打开状态轮询 250→500 ms；默认输出监视 1000→2000 ms；
  - `BridgeSession` 新增 `capture-gap` 日志（数据回调间隔 ≥250 ms 时记录 `gapMs`、`bufferedMs`），并暴露 `CaptureGapCount`/`MaxCaptureGapMs` 以便长测区分采集回调的间断。
- 未推流状态：`capture-starting` 后可能约 29.8 秒才 `capture-started`（00:04:32），不能以“UI 已打开”推断采集已即时启动；空闲时单核 CPU 约 10.8%（10 秒采样，无数据）。连接在 00:12:14 自动重开成功，`capture-started` 仅用 9 ms；这一阶段与推流 CPU 无关。
- **优化版 60 秒真实播放验收**（2026-12-18 00:26:32.476–00:27:33.322；`runs\accept-optimized-2`，证据 `docs\evidence\accept-optimized-2-*`）：
  - 构建：优化版 `Linked` 0.1.0.0（PID 22952，session 58010145），默认输出为 Realtek 耳机；用户确认该次点击“启用并接收”和“连贯正常”的听感。音频路径代码与最终 PhoneAudio 构建相同，但最终构建的**真实播放确认**仍待复测（§7）。
  - 回环：60.78 s，48 kHz/2ch/PCM16（默认混合格式为 32-bit float 48 kHz/2ch）；峰值 −23.6 dBFS、RMS −36.31 dBFS、削波 0、L/R 相关 0.9954；3 个 ≥100 ms 安静段为 15.3–15.6 s（0.3 s，−78.7 dBFS）、44.0–46.0 s（2.0 s，−240 dBFS）、47.2–47.8 s（0.6 s，−240 dBFS），用户确认它们来自切歌/暂停/缓冲；每段 `nearCaptureGapLogCount=0`。应用日志窗口：errorEntries 0、failedOpenResults 0、streamingEndEvents 0、connectionClosedOrStopped 0、captureGapEvents 0、streamingActiveAtStart true。技术 `verdict=PASS`。
  - CPU/内存：12 个采样，单核中位 23.2%、最高 32.5%；工作集中位 112.15 MB。旧版 300 秒推流基线为单核中位 76.0%（61.3%–90.0%）、工作集约 135–138 MB；两次内容与时长不同，属于指示性而非严格受控对照。
  - 验收工具曾因 `tools\LoopRec` 对 WAVE_FORMAT_EXTENSIBLE 32-bit float 的误判而失败（`docs\evidence\looprec-helper-format-failing-before.txt`），修复后重跑成功；失败不在产品路径。
- 优化版在 00:30:48.686–00:47:50 还有一段约 17 分钟的连续推流（session 58010145；`streaming-start` seq=19 到 `streaming-end` seq=23，用户随后手动停止）。`bridge-disposed` 记 bytes=477,504,216、dataCallbacks=21,674、captureGapCount=2、maxCaptureGapMs=65,430；两个 `capture-gap` 都发生在 00:30:48 之前的暂停期间。该段没有回环录音，不是 30 分钟验收。
- 三次长测尝试（`runs\accept-long-1`、`-2`、`-3`）均因监控误判/测试操作中断；完整 30 分钟录音等用户方便时重做（§7）。

## 6. 自动重连与状态模型

- 状态分层：已绑定/配对 → A2DP 端点枚举 → 本应用调用 `StartAsync` 启用接收 → 调用 `OpenAsync` 打开连接 → 找到隐藏采集端点 → `capture-started` → 最近 2.5 秒检测到非静音 PCM（`streaming-start`）。
- `OpenAsync` 失败的重试循环：每次 `OpenAsync` 约 5.1 秒，失败后等待约 2.5 秒，再重建连接尝试。手机蓝牙不在线时返回 `UnknownFailure` + 扩展错误 `0x8007001F`（设备不工作）；用户恢复手机后，00:12:14 的尝试成功（`status=Success`、`theState=Closed` 的时序由后续 `StateChanged` 更新为 `Opened`）。
- 该次回连成功说明默认自动重试能够恢复已关闭的会话；尚未覆盖睡眠唤醒、蓝牙关闭/打开、反复断开、播放中切换设备等场景。
- `StartRecording` 在空载/满载时都可能快速返回或阻塞约 30 秒；不能用“UI 显示已打开”推断采集已启动。

## 7. 未验证/未解决的实验项

- 30–60 分钟无干扰连续播放（用户 00:44 选择稍后再测；三次尝试均被监控/测试操作中断）；来源暂停/切歌导致的安静段是否计入断音，需要用户按实际听感定义。
- 最终 PhoneAudio 构建的真实媒体播放、电脑耳机出声与用户确认；最终构建目前只验证了 UI、接收器状态、启动项和验证技能，音频路径与已验收的优化版相同但尚未复测。
- 端到端延迟（从 iPhone 到电脑耳机）与 A/V Sync；桥接缓冲、重采样、WASAPI 共享模式均有贡献，尚未测；尚未问用户可接受阈值。
- 蓝牙实际的 A2DP Profile/Codec（Windows 未直接暴露；本机仅确认 A2DP Sink）；不承诺 aptX/LDAC。
- 锁屏、切到已配对 WF-1000XM5 再切回、PC 休眠唤醒、蓝牙关/开、离开范围再回来。
- 默认输出端点切换热更新、默认端点非耳机/静音/音量 0 时的告警 UI、托盘菜单完整流程；自动重连在矩阵场景中的表现仍待测。
- 2.4 GHz Wi-Fi / Bluetooth 共存（Wi-Fi 此前关闭）与 5 GHz 对照。
- 默认输出设备自动切换的可行性与产品偏好；当前应用只跟随系统默认端点。
- 更省电/事件驱动的默认输出监听或进一步 CPU 优化；第一轮优化已把推流单核 CPU 中位从约 76% 降到 23.2%，但两者测试时长与内容不同。
- 用已知立体声曲目确认声道；当前测试只能说明链路保留双声道，未对实际音乐做 L/R 对照。
- 实际 Windows 注销/重新登录后的开机自启（当前只验证了注册表值与开关）。
- 没有运行 AudioPlaybackConnector 便携版作为基线（仅下载了压缩包，未执行）。
- 另一名不看代码的人按最终 README 从零复现。

## 8. 证据位置

以下原始录音/日志在运行机 `runs\` 中（不提交到 git，体积较大的 WAV 尤其不提交）；选入仓库的摘要、分析、截图、备份与日志切片在 [docs/evidence](evidence/)：

- `runs\accept-optimized-2\loopback-default.wav`（优化版 60 秒真实播放；分析/结果/资源采样副本在 `docs\evidence\accept-optimized-2-*`）。
- `runs\app-proof-1\loopback-default.wav`（旧构建 60.75 s；`evidence/app-proof-1-analysis.json`）。
- `runs\listen-1\loopback-default.wav`（旧构建 300.44 s；`evidence/listen-1-analysis.json`）。
- `runs\accept-long-1`、`runs\accept-long-2`、`runs\accept-long-3`（被中断的 30 分钟尝试，均无完整验收结果；不要当成 30 分钟证据）。
- `runs\directcap-test\direct.wav`（4.95 s 直接采集，立体声源）、`runs\src-live-1\direct.wav`（14.95 s 并发直接采集）。
- `runs\proc-sample-1.csv`（旧构建 300 秒播放期间的 CPU/内存采样；副本 `docs\evidence\proc-sample-1.csv`）。
- `runs\trace-1.nettrace`、`runs\trace-1.speedscope.json`、`runs\stack-1.txt`（CPU trace 与线程栈）。
- `docs\evidence\session-58010145-linked-20261218.jsonl`（优化版 00:23–00:47 会话，包含约 17 分钟推流、用户停止与隐藏命令）。
- `docs\evidence\session-6534b20c-working.jsonl`、`session-7f26c16b-optimized.jsonl`（早期工作会话、自动重连会话片段）。
- `docs\evidence\final-build-20261218-01\`（最终 PhoneAudio 构建的接收器打开、启动项 Off/On、注册表与清理；`00-context.txt` 含 exe hash，`20-final-ui.png` 为最终界面）。
- `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`（验证技能最终自证：launch→doctor→drive device-discovery→evidence→cleanup，清理后 15 个文件仍在）。
- `docs\evidence\verify-phoneaudio-receiver-20261218-01\`、`verify-phoneaudio-selfproof-20261218-03\`（接收器状态与较早的界面自证）。
- `docs\evidence\startup-20261218-01\`、`startup-backup-20261218-010217\`（开机自启往返、HKCU Run 原始导出与 `rollback-startup.ps1`）。
- `docs\evidence\ui-accessibility-phoneaudio.txt` 及 `ui-accessibility-failing-before.txt` / `ui-accessibility-passing-after.txt` / `ui-accessibility-repeat-1..3.txt`。
- `runs\screens\` 下的早期 UI 状态、深色滚动条对比等临时截图；`docs\evidence\final-build-20261218-01\` 与自证目录内为归档截图。
- `%LOCALAPPDATA%\Linked\logs\linked-20261217.jsonl`、`linked-20261218.jsonl`（完整应用日志；隔离数据目录的日志在各自 `data\logs` 中）。
- 复现命令见 [ACCEPTANCE.md](ACCEPTANCE.md)、[README.md](../README.md) 与 [tools/README.md](../tools/README.md)。
