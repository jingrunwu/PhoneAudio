# PhoneAudio — iPhone 蓝牙音频接收（Windows）

PhoneAudio 把已配对 iPhone 正在播放的媒体声音，经蓝牙 A2DP 送到 Windows 电脑，再桥接到电脑的默认输出设备（通常是耳机）。手机端不装 App：在 iPhone 控制中心把音频输出选为电脑的蓝牙名即可（本机为 `YELLOW`）。

> 内部名称仍为 `Linked`：源码工程 `src/Linked`、数据目录 `%LOCALAPPDATA%\Linked`、日志 `linked-YYYYMMDD.jsonl`。显示名与可执行文件名为 PhoneAudio。
>
> 状态快照：2026-12-27 中午。前端、AMS 播放信息与控制、双声修复、低延迟缓冲、联网封面、拖动 seek 降级均已在真机上验证（细节与未验证项见下文和 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)）。30–60 分钟长测等项目仍为 PENDING，不在此宣称完成。当前状态入口见 [docs/STATUS.md](docs/STATUS.md)。

实测环境（唯一完整验证组合）：iPhone 17 / iOS 27.3（A2DP Source）；Windows 11 家庭版中文 build 26300 x64、Intel 无线蓝牙、电脑蓝牙名 `YELLOW`（A2DP Sink）；默认媒体输出为 Realtek 耳机。其他 iPhone、蓝牙适配器、声卡与系统语言未验证。

## 功能

- **接收与桥接**：只枚举、只接受已配对的 iPhone；断开后自动重连（默认开）；关闭窗口隐藏到托盘继续接收；单实例；可选开机自启（当前用户 Run 项，默认不自动开始接收）。
- **播放信息与控制（AMS）**：歌名、艺人、专辑、时长、进度（本地插值推进）、播放状态为真数据；播放/暂停已真机实测，上一首/下一首按钮已启用（实测切歌为 PENDING，避免打断听歌而暂缓）。AMS 未连接时显示“暂无播放信息”与空进度条，不造假。
- **封面**：AMS/ANCS 不提供封面图，由可选的联网查图补齐（iTunes Search API，免 key，默认开，可在设置页关闭）；查不到或不自信时保留占位图，宁占位、不显示错图。
- **拖动进度**：AMS 没有绝对 seek，只有无参数的 SkipForward/SkipBackward。应用用闭环差值方案（反复 skip 并回读位置学习跳距）；播放器忽略 skip 时自动降级为只读进度条并以 tooltip 说明，换响应 skip 的 App 自动恢复可拖。网易云音乐已真机验证为忽略 skip（见“已知限制”）。
- **双声防护**：桥接启动前关闭该采集端点的 Windows「监听此设备」并静音原生渲染会话，周期复查，且不自动恢复（恢复会让原生路径在停止后重新出声）。需要时在声音控制面板/音量合成器手动恢复。
- **听感三档**：低延迟 60 ms / 均衡 120 ms / 更稳定 160 ms（手动缓冲 40–240 ms），只调整本机缓冲，不改变蓝牙编码。

## 不做什么

- 不支持 HFP/通话/微信语音/麦克风、多设备切换、AirPlay、跨平台；不按 App 抓取手机声音，不控制手机音量与音频输出选择（输出必须在 iPhone 控制中心手动选电脑）。
- 不实现蓝牙协议、Codec Negotiation 或音频解码；不添加硬件、不装驱动、不创建 Windows 服务。
- 不自动切换 Windows 默认输出设备；可在接收页手动选择，应用随后跟随系统默认输出。
- 音质上限为蓝牙 AAC（约 256 kbps 量级）：iPhone 的 A2DP 只提供 AAC/SBC，没有 aptX/LDAC，无损不可能。这一上限已被接受，后续优化只做本机延迟与缓冲。

## 工作方式

```text
iPhone（A2DP Source，已配对）
   │  Bluetooth Classic / A2DP，编码 AAC
   ▼
Windows 蓝牙音频（A2DP Sink，AudioPlaybackConnection: StartAsync → OpenAsync）
   │  媒体 PCM 落在隐藏采集端点“麦克风 (iPhone A2DP SNK)”
   ▼
PhoneAudio 桥接：WASAPI 采集（44.1 kHz float，20 ms 分块）
   → rebuffer 门（目标 = 听感档位）→ 时钟漂移校正（±0.1%，死区内直通）
   → WDL 重采样 → WasapiOut 50 ms
   ▼
Windows 默认媒体输出端点 → 耳机出声

播放信息/控制（独立 BLE 通道）：PhoneAudio 以 BLE 中央身份直连已配对 iPhone，
读取 Apple Media Service (AMS) 并发送 Remote Command。
```

为什么需要桥接：本机实验证明，Windows 原生 `AudioPlaybackConnection` 打开后只渲染连接提示音与数字静音，iPhone 媒体音频只到达隐藏采集端点；直接采集该端点能得到真实 PCM，桥接到默认输出后可正常出声。上游记录的 mute/unmute workaround 在本机无效。完整实验见 [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)。

AMS 为何走 BLE 直连：正规 AMS 流程要求配件广播 Service Solicitation（AD type `0x15`），Windows 将其列为系统保留、禁止发布；AVRCP Controller 也不随 A2DP Sink 自动建立。现方案是扫描 Apple 广播、只连接已配对且暴露 AMS 服务的 iPhone，真机实测成立。

状态严格分层：**已配对 ⇏ 已启用（StartAsync）⇏ 已打开（OpenAsync）⇏ 正在传输真实音频**。界面只在检测到真实非静音 PCM 时显示“正在接收”；排查时以日志事件为准（`sink-enabled`、`connection-opened`、`capture-started`、`streaming-start` 等）。

## 环境要求与构建

- Windows 10 2004（19041）或更新，x64（只在上述 Windows 11 环境实测）；运行成品需 .NET 7 Desktop Runtime (x64)。
- 一台已与电脑完成蓝牙配对的 iPhone；一副电脑能识别的耳机（设为默认输出，或启动后在接收页选择）。
- 从源码构建需 .NET SDK 7.0；首次构建需联网还原 NuGet 包 `NAudio 2.2.1`。可选 PowerShell 7 + Python 3（numpy）仅用于验收脚本。

```powershell
dotnet build .\src\Linked\Linked.csproj -c Release --nologo
# 产物：src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe
```

当前 Release 构建 0 警告、0 错误；单元测试 120/120（见“开发”）。若已有 PhoneAudio 进程在运行，构建会因文件锁定失败（`MSB3061`），先退出应用再构建。

打包状态：非打包（unpackaged）x64 程序，未签名、无安装器、无自动更新、无需管理员权限；exe 须与其依赖 DLL 放在同一目录。`--data-dir <dir>` 可把设置与日志放到指定目录（测试用；单实例限制仍按 Windows 会话生效）。

## 使用

1. **一次性配对**：iPhone「设置 → 蓝牙」与 Windows「设置 → 蓝牙和设备 → 添加设备」完成配对。PhoneAudio 只显示已配对的 iPhone。
2. **准备耳机**：在 Windows「设置 → 系统 → 声音」把耳机设为默认输出并确认未静音、音量大于 0；或启动后在接收页点开输出设备列表选择。
3. **启动并启用接收**：运行 `PhoneAudio.exe`（已在托盘运行时再次启动只会提示已在运行）。设置页选择来源手机（只有一个已配对 iPhone 时自动选中；没有时显示“未找到已配对手机”，配对后点刷新）。回接收页点右上角胶囊的**启用并接收**（停过后为**继续接收**；**停止**与**刷新**为独立按钮，状态互斥）。启动时自动连接默认关：开机自启只启动应用，不自动接收；断线自动重连默认开。
4. **在 iPhone 上切输出**：开始播放后，下拉控制中心，点媒体卡片的音频输出按钮，选择电脑蓝牙名（本机 `YELLOW`）。这一步只能在手机上完成；手机把输出切到别处后需重新选择。
5. **确认出声**：采集启动可能需数秒，手机空闲时首次打开隐藏端点可能等待约 30 秒（日志 `capture-starting`），失败会自动重试。成功后状态胶囊显示“正在接收”（蓝底 + 呼吸点），播放卡显示歌名/艺人/进度/封面，电平曲线随音乐滚动，声音从默认输出播放。
6. **日常**：关窗只隐藏到托盘、接收继续；托盘菜单可显示窗口、启用/停止接收、退出，双击恢复窗口。保持 PhoneAudio 运行是出声的必要条件，它不是 Windows 服务。

## 界面

WebView2 前端，左侧栏品牌图标 + `PhoneAudio` 一行（Phone 黑/白字 + Audio 海蓝 `#0066ff`），只保留**接收 / 设置**两页，点切换、一屏显示、无长滚动、无详情页。浅色为白卡浅灰底，深色为纯黑底；思源黑体 / Noto Sans SC，数字 Consolas。界面只显示功能、状态与值，说明文字藏在 hover tooltip 中。

- **接收页**：顶部合并胶囊——左为来源手机与状态（“正在接收”为蓝底胶囊 + 呼吸点，减少动态效果时不呼吸），右为 继续｜停止｜刷新 胶囊。横向播放卡：左封面，右歌名/艺人/进度条/时间/电平曲线；下方上一首小圆 + 播放/暂停大蓝胶囊 + 下一首小圆。输出设备在接收页底部：点展开为单列可滑列表，选中自动收起，Esc 收起。
- **设置页**：来源手机、听感三档、自动开关（断线重连、启动自动连接、开机自启）、“联网获取封面”开关（默认开，tooltip 说明会把艺人/专辑/歌名发给 Apple iTunes 查询、图片缓存在本机）。
- **电平曲线**：真实电平的时间戳采样 + `requestAnimationFrame` 逐帧插值滚动；sqrt 显示映射让安静段也有起伏，包络与空间平滑 + 贝塞尔描边防尖峰闪烁。均为显示层处理，无障碍文本保留真实线性电平。宿主每 200 ms 推送一次样本是细节瓶颈（可提至 50–100 ms 小消息，尚未做）。
- **图标**：蓝 2 桥拱 + 三道水波，透明底、四角已清理；桌面快捷方式、标题栏、任务栏、托盘、exe 嵌入、应用内品牌均为新图标，注意状态为琥珀角标版。Windows 图标缓存可能延迟刷新，注销/重启 Explorer 后更新（未擅自重启，刷新结果 PENDING）。

## 音频链路与延迟

- 采集 44.1 kHz float、20 ms 分块（默认约 100 ms 的突发交付会让缓冲水位锯齿摆动超过 100 ms，低缓冲必欠载）。
- rebuffer 门：欠载、暂停恢复、切歌后重新蓄水再出声，释放/欠载尾部 5 ms 淡入淡出防爆音；积压过高时修剪，不再涨满后丢样本。
- 时钟漂移校正：缓冲水位反馈微调消费速率，上限 ±0.1%，死区内直通以保音质。
- 输出 `WasapiOut` 50 ms；低延迟档 60 ms（手动下限 40 ms，40 ms 档 PENDING 未实测）。60 ms 档已实测约 30 s 连续播放零欠载、暂停恢复重新蓄水、自然切歌过渡正常。
- 总延迟估算约 260–360 ms（蓝牙 150–250 ms + 缓冲 60 ms + 输出 50 ms 等），**为估算、非实测**；A/V Sync 未测，看视频唇形同步不作承诺。

## 播放信息、封面与 seek 细节

- AMS 连接后主动读一遍 Player/Track 属性（订阅不回放当前值），修复重连后进度/总时长为空的问题；未知时长显示 `--:--`，进度按播放速率本地插值。
- 某些播放器（如网易云音乐）经 AMS 给出的标题字段会轮换歌词/制作信息行、艺人字段也会轮换变体，不是稳定的歌名/艺人；封面身份因此按艺人首段 + 专辑判定。
- 联网封面门控：艺人 + 专辑 + 歌名 + 时长齐全且曲目标识稳定超过 1.2 s 才查询；候选打分要求艺人与专辑双匹配（简繁折叠比较），错艺人/错专辑直接拒绝；多区（CN/TW/IT/JP/HK/US）与专辑实体搜索做召回，单曲搜索兜底；封面取 600×600，缓存于 `%LOCALAPPDATA%\Linked\artwork\`。召回修复已部署，用户确认封面准确；命中率仍随曲目元数据完整度而定。
- seek：AMS Remote Command 只有 0–13，SkipForward=9、SkipBackward=10 为单字节无参数命令，跳距由播放器决定，播放位置属性不可写。闭环方案反复 skip 并回读真实位置、学习跳距，精度上限为跳距一半。真机验证网易云广告了 9/10 却忽略命令（多次拖动位置不变），检测到连续两跳不动后判定不支持、进度条只读；其他播放器的 seek 精度 PENDING。

## 设置、日志与开机自启

- 设置：`%LOCALAPPDATA%\Linked\settings.json`。字段含 `SelectedDeviceId`、`AutoReconnect`（默认 `true`）、`AutoConnectOnLaunch`（默认 `false`）、`ThemePreference`（auto/light/dark）、`AudioQuality`（low 60 / auto 120 / stable 160 ms）、`BufferMs`（40–240，步长 20）、`OnlineArtwork`（默认 `true`）。未知值与越界值在加载/保存时归一化；保存失败不崩溃。输出设备选择不写入设置文件，它直接切换系统默认输出。
- 日志：`%LOCALAPPDATA%\Linked\logs\linked-YYYYMMDD.jsonl`（JSON Lines，UTF-8），每条含 `ts`、`seq`、`session`、`level`、`kind`、`message` 与可选 `data`。常见事件含 `app-start`、`device-scan`、`sink-enabled`、`connection-opened`、`capture-started`、`capture-gap`（回调间隔 ≥250 ms）、`streaming-start/end`、`bridge-prefill/underrun/trim/stats`、`listen-state/listen-disabled`、`ams-attribute-read`、`ams-seek*`、`artwork-lookup`、`output-switched` 等。日志含设备名与端点标识，不要当作公开材料分享；应用不上传遥测。
- 开机自启：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `PhoneAudio` 值（带引号的 exe 路径），仅当前用户、无需管理员、不建服务/计划任务。应用启动时只读该值，只有用户在界面切换开关时才写入/删除；移动 exe 后需重新设置。登记与开关往返已验证，实际注销/重新登录启动 PENDING。

## 验证现状（摘要）

已验证（证据与逐项状态见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)）：

- 真机出声与桥接：60 s 回环录音验收（峰值 −23.6 dBFS、RMS −36.31 dBFS、削波 0，用户确认连贯，安静段来自切歌/暂停）与更早的 60 s / 300 s 录音；优化后推流单核 CPU 中位 23.2%（优化前约 76%，非严格受控对照）。
- 2026-12-26 深夜至 12-27 中午：定版两页前端与新图标全位置更换、AMS 真数据与播放/暂停、双声修复（继续/停止恢复不双声；亲耳单声确认以用户最终听感为准）、60 ms 低延迟零欠载、进度/总时长修复、电平曲线流畅度（用户确认基本流畅）、联网封面与召回修复（用户确认封面准确）、seek 闭环实现与网易云忽略 skip 的自动降级。
- Release 构建 0 警告/0 错误，单元测试 120/120（状态/设置/视图、缓冲、封面匹配、seek 规划）。

PENDING / PARTIAL（未验证，不宣称完成）：30–60 分钟无干扰长测；上一首/下一首实测切歌；响应 skip 的其他播放器 seek 精度；40 ms 档；总延迟绝对值与 A/V Sync；锁屏/休眠唤醒/蓝牙关开/离开范围的恢复矩阵与 AMS 地址轮换后重连；输出长列表多设备与切换后热切换出声；深色主题与 tooltip 浮层的截图级验证（PARTIAL，实机所见、无截图留档）；图标缓存刷新；托盘完整人工路径；注销/重登录自启；另一人按本 README 从零复现。

## 已知限制

- 本机必须桥接才能出声且必须保持应用运行；其他电脑的原生路径是否正常不在验证范围。
- 手机侧输出必须手动选电脑；初始采集启动可能阻塞约 30 秒或失败后重试，建议先在手机播放并选好输出再等待采集就绪。
- 自动重连只在一次真实断连恢复中验证过；完整恢复矩阵 PENDING。
- 单实例：同一 Windows 会话只能运行一个 PhoneAudio，不能用两个数据目录并排运行。
- 未签名非打包应用，PowerShell/杀毒软件可能对 exe 给出警告；无安装器/卸载器/自动更新。

## 故障排查

| 现象 | 先检查 |
| --- | --- |
| 来源手机里没有 iPhone / “未找到已配对手机” | iPhone 是否已与电脑配对、蓝牙是否打开并显示已连接；点**刷新**。只枚举已配对且存在 A2DP Sink 的 iPhone。 |
| iPhone 控制中心看不到电脑名 | 确认 Windows 中 iPhone 已配对/连接、PhoneAudio 已启用接收；本机电脑名为 `YELLOW`。仍看不到时在 Windows 中断开再重连 iPhone，或开关手机蓝牙。 |
| 一直等待连接 / 连接未打开 | 手机蓝牙未连接、距离太远或已关闭。自动重连默认开，保持应用运行并恢复手机连接。 |
| 已打开但无音频流 | iPhone 是否正在播放且控制中心输出选了电脑；等待采集启动；确认默认输出为耳机、未静音、音量 > 0；看日志 `capture-starting/started`、`streaming-start`。 |
| 错误含 `UnknownFailure` / `0x8007001F` | 多为手机不在线或蓝牙链路不可用，默认自动重试；恢复连接后应见 `open-result` Success。持续失败时在 Windows 蓝牙设置中重连 iPhone。 |
| 听到双声/回声 | Windows「监听此设备」被重新打开时原生路径会与桥接同时出声。应用启动桥接时会关闭监听并静音原生会话；若仍双声，检查声音控制面板中该采集端点的监听设置与音量合成器。 |
| 采集中但耳机没声音 | 默认输出、耳机音量、音量合成器中 PhoneAudio 会话是否被单独静音；iPhone 播放内容与输出选择。 |
| 输出警告（橙色） | 默认输出缺失、被静音或音量接近 0。用警告里的“声音设置”调整，或在接收页输出列表选其他活动设备。 |
| 播放卡无歌名/封面 | AMS 未连接时只显示空态；封面需“联网获取封面”开启且曲目元数据齐全，查不到保留占位。网易云标题/艺人字段本身会轮换。 |
| 进度条不能拖 | 当前播放器忽略 AMS skip（如网易云，真机已验证），进度条自动只读，tooltip 有说明；换响应 skip 的 App 自动可用。 |
| 关闭窗口后不再接收 | 关窗默认只隐藏到托盘；若从托盘退出或点了停止则接收结束。重新打开并启用接收。 |
| “PhoneAudio 已经在运行” | 单实例。看托盘/任务栏图标，从托盘退出旧实例后再启动。 |
| 开机自启未生效 | 检查 Run 项 `PhoneAudio` 是否指向当前 exe 路径（移动后需重新勾选）；实际登录启动尚未验证。 |
| 音画不同步 | 已知限制：总延迟为估算、A/V Sync 未测。 |

仍无法解决时，保留 `%LOCALAPPDATA%\Linked\logs\` 的 JSONL 日志（尤其最后一次会话），连同 Windows 版本、iPhone 型号/iOS 版本、蓝牙适配器与耳机类型一起反馈。

## 开发

```text
src/Linked/                  产品源码（.NET 7 WinForms + WebView2，x64，NAudio 2.2.1）
  Program.cs                 单实例、--data-dir、日志初始化、app-start
  MainForm.cs                WebView2 宿主、消息路由、托盘、设置与视图推送
  ReceiverEngine.cs          连接生命周期、打开/重试、采集守护、输出监视
  BridgeSession.cs           隐藏端点采集 → rebuffer → 漂移校正 → 重采样 → 默认输出
  AudioBuffering.cs          rebuffer 门与时钟漂移校正
  NativeA2dpSessionGuard.cs  关闭「监听此设备」+ 静音原生会话，防双声
  AmsClient.cs               AMS BLE 直连：播放信息/控制/闭环 seek
  SeekPlanner.cs             闭环差值 seek 的跳距学习与步进规划
  ArtworkLookup.cs           联网封面：门控/打分/召回/缓存（iTunes）
  SimplifiedTraditional.cs   OpenCC 简繁字表（封面查询与匹配归一）
  ReceiverStatus.cs          状态、文案、按钮、托盘摘要与无障碍名称
  ReceiverFailure.cs         类型化失败（kind + raw detail）
  ViewState.cs / ViewModelBuilder.cs  宿主到前端的视图模型
  A2dpEndpointLocator.cs     从活动 WASAPI 会话反查隐藏 A2DP 采集端点
  AudioEndpointInfo.cs / OutputEndpointCatalog.cs  默认输出信息、活动输出枚举与切换
  AudioProfile.cs            缓冲范围与听感三档映射
  DeviceCatalog.cs           枚举已配对 iPhone 的 A2DP Sink
  AppSettings.cs / StartupRegistration.cs  settings.json、HKCU Run 开机自启
  HostTheme.cs / UiTheme.cs / UiSurface.cs / UiControls.cs / UiIcons.cs  主题与控件辅助
  Web/                       前端（index.html 内嵌脚本 + styles.css；旧 app.js 不再引用）
  Assets/                    PhoneAudio.ico 与 PhoneAudioAttention.ico
  AppLog.cs / app.manifest
scripts/                     linked-ui.ps1（UI 验证 helper）、acceptance-audio.ps1（一键音频验收）
tools/LoopRec/               验收回环录制工具（非产品功能）
tools/AmsSpike/              AMS 只读探针（非产品功能）
tools/analyze_loopback.py    WAV 分析（验收用）
tests/Unit/                  无硬件单元测试（120 项）
tests/Integration/           端点定位硬件集成测试（需真实 iPhone）
tests/acceptance-log-window.ps1  验收助手日志窗口回归（需运行中的 PhoneAudio）
docs/                        STATUS / ACCEPTANCE / EXPERIMENTS 与证据
.dsh/skills/verify-phoneaudio/  项目验证技能与功能地图
runs/                        本地运行产物（git 忽略，不提交）
```

关键约定：只有真实非静音 PCM 才显示“正在接收”；隐藏采集端点不硬编码，每次连接后从活动渲染会话反查并校验对应所选 A2DP Sink；输出跟随系统默认媒体端点，变化或播放失败时尝试重绑；听感档位只映射本机缓冲；开机自启只在用户切换开关时写注册表。

```powershell
dotnet build .\src\Linked\Linked.csproj -c Release --nologo
dotnet test .\tests\Unit\ReceiverStatus.UnitTests.csproj -c Release -o .dsh\runs\receiver-status-tests -a x64 --nologo
# 前端脚本内嵌 Web/index.html；旧 app.js 不再引用，勿用 node --check app.js 当新版证据
pwsh -NoProfile -File .\scripts\acceptance-audio.ps1 -Seconds 300 -RunId my-run  # 需真实播放
pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch   # 隔离实例 UI 验证，另有 doctor/status/click/start/stop/cleanup
pwsh -NoProfile -File .\tests\acceptance-log-window.ps1 # 需运行中的 PhoneAudio，只采样 PID
```

验收脚本只做技术证据（回环录音、峰值/RMS/削波/声道相关/静音段与日志对照、CPU/内存采样），静音段成因与人耳听感仍需用户确认；它不会替用户启动应用或在手机上操作。

## 第三方组件

- [NAudio](https://github.com/naudio/NAudio) 2.2.1（MIT）：WASAPI 采集/渲染与重采样，未修改。
- OpenCC 简繁字表（Apache-2.0）：封面查询简转繁与候选名归一。封面图片来自 Apple iTunes Search API（免 key），仅在“联网获取封面”开启时查询并缓存在本机。
- .NET 7 / Windows Forms（Microsoft .NET Foundation）。

## 相关文档

- [docs/STATUS.md](docs/STATUS.md)：当前状态、阅读路径与未完成项。
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)：逐项 PASS / PARTIAL / PENDING 与证据。
- [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)：路线实验、设计决策与代价。
- [GLOSSARY.md](GLOSSARY.md)：术语表。

## 还原与卸载

应用不装驱动、不建服务；持久状态只有：`%LOCALAPPDATA%\Linked`（设置、日志、封面缓存，或 `--data-dir` 目录）；勾选开机自启时的 Run 项 `PhoneAudio`；用户在接收页主动选择时改变的系统默认输出（不记录旧值、无自动回滚，在 Windows 声音设置中改回）。双声防护关闭的「监听此设备」不会自动恢复，如需原生监听请在声音控制面板手动打开。

完全移除：退出 PhoneAudio；取消开机自启；删除程序目录与 `%LOCALAPPDATA%\Linked`；按需恢复系统默认输出与监听设置。
