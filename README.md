# PhoneAudio — iPhone A2DP 音频接收

PhoneAudio（仓库目录、源码工程、内部命名空间仍保留 `Linked`，数据目录仍是 `%LOCALAPPDATA%\Linked`，日志仍是 `linked-YYYYMMDD.jsonl`）是一个只做一件事的 Windows 桌面小工具：把已绑定 iPhone 正在播放的音乐、视频或短视频媒体声音，通过蓝牙 A2DP 送到这台 Windows 电脑，再播放到 Windows 当前的默认音频输出设备（默认耳机）。

> 当前版本：0.1.0.0（2026-12-18 交付构建）
>
> 实测环境：iPhone 17 / iOS 27.3 作为 A2DP Source；Windows 11 家庭版中文（build 26300）x64、Intel 无线蓝牙、电脑蓝牙名 `YELLOW` 作为 A2DP Sink；默认媒体输出为 `耳机 (Realtek(R) Audio)`。
>
> 已确认的产品偏好：应用名 **PhoneAudio**、**深色主题**（当前工作树支持自动 / 浅色 / 深色切换）、**开机自启开启**、启动时**不自动连接**（每次由用户点击“启用并接收”）。
>
> PhoneAudio 不是通用蓝牙音频接收器。目前只验证了这一台 iPhone 与这一台 Windows 电脑的组合；30–60 分钟无人为干扰长测和最终构建的真实播放确认仍未完成，详见“当前验证结果”。
>
> 当前工作树（2026-12-26 深夜至 12-27 中午）：在 0.1.0.0 之后继续开发。Web 前端已完全重做并定版为左侧栏品牌 + 接收/设置两页（详情页已删），输出设备选择在接收页，应用图标已换蓝 2 新图标。双声（Windows「监听此设备」与桥接同时出声）已加 guard 修复；AMS 已真机接通（播放信息真数据 + 播放/暂停实测，上一首/下一首已启用未实测切歌）；音频链路已做 rebuffer + 漂移校正，低延迟档 60 ms，AAC 为编码上限、用户已接受；封面由可选联网查图补齐（召回修复已部署、用户确认准确）；拖动进度 seek 已实现闭环差值方案，真机验证网易云忽略 skip 并自动降级只读。Release 构建 0 警告/0 错误、120 个单元测试通过（未验证项见“当前验证结果”）；30–60 分钟验收仍未完成。
>
> **想先了解整个应用目前的状态？** 最短阅读路径、当前现场与未解决事项在 [docs/STATUS.md](docs/STATUS.md)。

## 目录

- [能做什么、不做什么](#能做什么不做什么)
- [工作方式](#工作方式)
- [环境要求](#环境要求)
- [从源码构建](#从源码构建)
- [从零到能听到](#从零到能听到)
- [界面与状态](#界面与状态)
- [日志、设置与开机自启](#日志设置与开机自启)
- [当前验证结果（如实）](#当前验证结果如实)
- [已知限制与待验证项](#已知限制与待验证项)
- [故障排查](#故障排查)
- [验收脚本与验证技能](#验收脚本与验证技能)
- [开发与目录结构](#开发与目录结构)
- [第三方组件](#第三方组件)
- [相关文档](#相关文档)

## 能做什么、不做什么

**做：**

- 接收已绑定 iPhone 的 A2DP 媒体音频（音乐、视频、短视频里的声音）。
- 只枚举、只接受已绑定的 iPhone；不接收附近其他蓝牙音频设备。
- 在 Windows 上显示接收状态、连接状态、音频流状态和实际输出端点。
- 把手机音频送到 Windows 当前默认媒体输出端点；默认跟随系统，也可以在接收页的输出设备卡里展开列表并切换系统默认输出。
- 断线后自动重试（默认开启），把连接/错误信息写入本地日志。
- 关闭窗口时隐藏到系统托盘，接收继续运行。
- 支持可选的开机自启（当前用户 Run 启动项，可在应用内开关并还原）。
- 在设置页选择来源手机与听感三档（低延迟 60 ms/均衡 120 ms/更稳定 160 ms），并开关自动选项与“联网获取封面”（默认开）；听感档位只调整本机缓冲，不改变蓝牙编码（AAC 上限）。
- 在接收页查看当前输出设备，点开单列列表（限高可滑）切换系统默认输出，选中后自动收起（Esc 也可收起）；PhoneAudio 随后跟随新的默认输出。设置页不再重复输出选择。
- 接收页播放卡（封面在左，歌名/艺人/进度条/电平曲线在右；上一首小圆 + 播放/暂停大胶囊 + 下一首小圆）由 AMS 真数据驱动，封面由可选联网查图补齐（查不到保留占位、不显示错图）；AMS 未连接时只显示“暂无播放信息”与空进度条、不造假。接收控制为右上角合并胶囊（继续/启用接收｜停止｜刷新），“正在接收”为蓝底胶囊 + 呼吸点。
- 拖动进度条 seek：AMS 无绝对 seek，现用闭环 SkipForward/SkipBackward 差值方案；播放器不响应 skip 时（如网易云，真机已验证）进度条自动恢复只读并提示，换响应 skip 的 App 自动可用。
- 双声防护：桥接启动时关闭该 A2DP 采集端点的 Windows「监听此设备」并静音带 `%b{采集端点 GUID}` 标记的原生渲染会话，周期复查；不自动恢复监听/静音（恢复会在停止后让原生路径重新出声），需要时可在声音控制面板/音量合成器手动恢复。

**不做：**

- 不支持 HFP / 通话 / 微信语音 / 麦克风输入 / 多设备切换 / 跨平台。
- 不能按 App 抓取手机声音、控制手机音量。播放信息与播放控制走 AMS：正规 AMS 征集广播被 Windows 禁止（AD type 0x15 为系统保留），AVRCP 也不通；现用 BLE 中央扫描 Apple 广播、只连接已配对且暴露 AMS 服务的设备（2026-12-27 真机验证，支持命令含播放/暂停/切换/上一首/下一首）。播放/暂停已实测，上一首/下一首未实测切歌；拖动 seek 在网易云下不成立（广告 skip 却忽略，真机已验证），进度条自动只读。网易云音乐经 AMS 给的标题字段会轮换歌词/制作信息行、艺人字段也会轮换变体，不是稳定歌名/艺人。封面图 AMS/ANCS 都不提供，现由可选的联网查图补齐（iTunes，设置页「联网获取封面」开关，默认开，查不到保留占位、不显示错图）。蓝牙编码为 AAC 上限、无损不可能（用户已接受）。
- 唯一的声音来源是手机当前发给电脑的 A2DP 媒体声。手机把输出切到其他蓝牙耳机、扬声器或 AirPlay 时，Windows 收不到声音。
- 不实现蓝牙协议、Codec Negotiation 或音频解码；不承诺 aptX、LDAC 等编码。
- 不支持 AirPlay。Wi-Fi 不是本工具的音频传输方式。
- 不添加硬件、不安装蓝牙/音频驱动、不创建 Windows 服务。
- 不会根据连接状态自动切换 Windows 的系统默认输出设备；自动切换仍需实验和用户决定。应用只在接收页提供手动选择。

## 工作方式

手机通过标准蓝牙 A2DP 把音频交给 Windows 的 A2DP Sink。PhoneAudio 用 `AudioPlaybackConnection` 启用并打开接收会话，然后经 Windows 的 WASAPI 采集、重采样，再把 PCM 播放到默认媒体输出端点：

```text
iPhone（A2DP Source）
   │  Bluetooth Classic / A2DP（已绑定）
   ▼
Windows 11 蓝牙音频（A2DP Sink）
   │  AudioPlaybackConnection（StartAsync → OpenAsync）
   ▼
隐藏采集端点“麦克风 (iPhone A2DP SNK)”
   │  PhoneAudio：WASAPI Capture（20 ms 分块）→ rebuffer 门（目标：低延迟 60/均衡 120/更稳定 160 ms，手动 40–240 ms）→ 时钟漂移校正 ±0.1% → 重采样 → WasapiOut 50 ms
   ▼
Windows 默认媒体输出端点（此机为 Realtek 耳机）→ 耳机出声
```

为什么没有直接让 Windows 把 A2DP 音频播放到默认渲染端点？

在这台电脑上，用 Windows 原生 `AudioPlaybackConnection` 打开连接后，回环录音证明 Windows 只输出了连接提示音和数字静音，iPhone 的媒体音频没有进入任何活动渲染端点。进一步实验确认：

- 手机音频确实通过 A2DP 到达了 Windows 的隐藏采集端点 `麦克风 (iPhone A2DP SNK)`。
- 上游项目记录的“静音再取消静音 A2DP 会话”的 workaround 在本机没有恢复声音。
- 直接采集隐藏端点能得到真实手机 PCM；把 PCM 桥接播放到默认耳机后，用户听到了连续声音。

因此当前实现采用了“隐藏端点采集 → WASAPI 播放”的桥接方式。它仍然使用 Windows 自带的 A2DP Sink 与音频 API，不实现蓝牙协议或解码，但会给音频增加应用内缓冲与重采样，并且必须保持 PhoneAudio 运行。完整实验过程与数据见 [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)。

## 环境要求

- Windows 10 2004（19041）或更新版本，x64；本项目只在 Windows 11 build 26300 x64 上测试过。
- 运行成品需要 .NET 7 Desktop Runtime（x64）。
- 从源码构建需要 .NET SDK 7.0（本机使用 7.0.100）。
- 首次构建需要联网还原 NuGet 包 `NAudio 2.2.1`。
- 一台已与电脑完成蓝牙配对的 iPhone。手机端不需要安装任何 App。
- 一副接在电脑上的耳机；它需要在 **Windows 设置 → 系统 → 声音** 中设为默认输出，或启动后在接收页的输出设备卡里选择。其他活动输出设备也可以在该列表中选择。
- 可选：PowerShell 7 与 Python 3（带 `numpy`）仅用于验收脚本；日常使用不需要。

> 打包状态：目前是非打包（unpackaged）的 .NET 7 WinForms x64 程序，未签名、无安装器、无需管理员权限。把输出目录复制到其他目录即可移动；但可执行文件必须能在其依赖 DLL 旁边找到。应用内可勾选“开机自启”，它只写当前用户的 Run 启动项（见“开机自启与还原”）。

## 从源码构建

```powershell
cd E:\Mysoftware\Linked

dotnet build .\src\Linked\Linked.csproj -c Release --nologo
```

构建产物：

```text
src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe
```

最终交付构建应为 0 个警告、0 个错误。工程文件和数据目录名仍叫 `Linked`，这是为兼容旧设置和日志而保留的内部名称。

如果已有 PhoneAudio/Linked 进程在运行，构建时无法覆盖被锁定的旧文件，会出现 `MSB3061`。请先退出应用再构建，否则不要使用可能没有更新的构建。

可选的 `--data-dir` 参数把设置和日志放到指定目录，便于测试（同时只能运行一个 PhoneAudio 实例）：

```powershell
.\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe --data-dir E:\Mysoftware\Linked\runs\my-test-data
```

不传 `--data-dir` 时，数据目录为 `%LOCALAPPDATA%\Linked`。

## 从零到能听到

以下步骤不需要看代码。请按顺序做，并在每一步核对对应的界面或手机界面。

### 1. 一次性配对 iPhone

1. 在 iPhone 上打开 **设置 → 蓝牙**。
2. 在 Windows 上打开 **设置 → 蓝牙和设备 → 添加设备 → 蓝牙**，选择你的 iPhone 并完成配对。
3. 配对完成后 Windows 会保留一条已绑定的蓝牙记录。PhoneAudio 只显示已绑定的 iPhone；它不会显示或接收其他未绑定设备。

### 2. 准备电脑耳机

1. 把耳机接到电脑并让 Windows 识别它。
2. 在 **设置 → 系统 → 声音** 中把耳机设为默认输出（媒体/音量图标的输出）；也可以启动 PhoneAudio 后，在接收页点开输出设备卡直接选择目标设备。
3. 确认耳机没有静音、音量大于 0。

PhoneAudio 会显示当前实际输出端点；如果找不到默认播放设备、默认输出被静音或音量接近 0，界面会显示警告，并提供一个“声音设置”按钮。PhoneAudio 不会自动更改系统默认输出；你可以在接收页的输出设备卡里手动切换设备（默认只跟随系统默认输出）。

### 3. 启动 PhoneAudio 并启用接收

1. 运行 `PhoneAudio.exe`。如果托盘里已经有一个 PhoneAudio，再次运行只会提示“PhoneAudio 已经在运行”。
2. 在设置页的“来源手机”中选择你的 iPhone（只有一个已绑定 iPhone 时会自动选中）；没有已配对手机时界面只显示“未找到已配对手机”，先在 Windows 蓝牙设置中配对，再点刷新（刷新按钮的悬停提示有说明）。
3. 回到接收页，点击右上角胶囊里的 **启用并接收**（停过后变 **继续接收**；停止用胶囊里的 **停止**，刷新手机列表用 **刷新**）。歌曲播放控制（上一首小圆/播放暂停大胶囊/下一首小圆）在播放卡下方，AMS 连接后启用。
4. 观察接收页状态与输出设备卡：状态只显示功能/状态/值本身，说明文字在悬停 tooltip 里；输出设备卡应显示当前系统默认媒体设备（如 `耳机 (Realtek(R) Audio)`），点开可切换。

   如果手机此刻不在附近或蓝牙未连接，OpenAsync 可能失败；默认会自动重试（界面会显示错误信息）。把手机拿回来、保持蓝牙配对连接，PhoneAudio 会自动再次尝试。

> 启动时自动连接默认未勾选（已确认的产品偏好）：每次打开应用后需要手动点击“启用并接收”。登录自启只负责启动应用，不会自动开始接收。断线后的自动重试是另一项，默认开启。

### 4. 在 iPhone 上把声音切到电脑

这一步必须在 iPhone 上手动完成，PhoneAudio 无法代替：

1. 先在 iPhone 上开始播放一段有声音的音乐、视频或短视频。
2. 从 iPhone 右上角下拉打开 **控制中心**，点击/长按媒体卡片里的音频输出按钮。
3. 在输出设备列表中选择电脑的蓝牙名称。本机在列表里显示为 **YELLOW**。
4. 保持播放。如果列表里没有电脑，先确认 iPhone 的蓝牙已连接这台电脑、PhoneAudio 处于启用状态，再重新打开控制中心。

### 5. 等待采集开始并确认出声

1. 启动采集可能需要几秒钟；在某些状态下，首次打开隐藏采集端点可能要等待约 30 秒，期间日志会出现 `capture-starting`。如果启动失败，PhoneAudio 会自动重试。
2. 采集成功后，状态胶囊显示“正在接收”（蓝底 + 呼吸点），播放卡显示 AMS 歌名/艺人/进度与封面，蓝色电平曲线（真实电平，rAF 插值 + sqrt 显示映射）随音乐变化。
3. 声音会从第 2 步选定的默认媒体输出端点（耳机）播放。
4. 如果“接收服务/连接”已打开但界面仍显示“无音频流”，先确认 iPhone 确实在播放、控制中心输出选的是电脑，并检查电脑默认输出和音量。

### 6. 日常使用

- 关闭窗口（右上角 X）默认只是 **隐藏到托盘**，接收继续运行；从托盘菜单选择“退出”才会真正退出。
- 点击胶囊里的 **停止** 会结束当前接收会话并释放采集/播放；**继续接收** 恢复。
- 保持 PhoneAudio 运行是出声的必要条件；它不是 Windows 服务。只有勾选“开机自启”后，登录 Windows 时才会启动应用（普通启动，不自动连接）。
- 手机每次把媒体输出切到别处后，都需要重新在控制中心选择电脑；iPhone 是否记住输出设备取决于系统行为。
- 单实例：同一 Windows 会话只能运行一个 PhoneAudio。

## 界面与状态

主窗口为 WebView2 前端（2026-12-26 深夜重做、12-27 定版）：左侧栏品牌图标 + `PhoneAudio` 一行（Phone 黑/白字 + Audio 海蓝 `#0066ff`，整体左移、无副标题）+ 接收/设置两页切换，点切换不下滑、两页均一屏显示（详情页已删）。浅色为白卡浅灰底海蓝，深色为纯黑底海蓝；字体思源黑体，数字用 Consolas。界面只显示功能/状态/值，说明文字移到悬停 tooltip（如刷新按钮“在 Windows 蓝牙设置中配对后，点击刷新手机列表”、听感档位与开关说明）；没有已配对手机时状态只留“未找到已配对手机”。

- **接收页**：
  - 右上角合并胶囊：继续/启用接收｜停止｜刷新（宿主 `action:start` 只启动、`action:stop` 只停止，不再共用 toggle）。左侧来源 + 状态胶囊；“正在接收”为蓝底胶囊 + 呼吸点（减少动态效果时不呼吸）。
  - 播放卡横向：封面在左（联网查图或蓝色音符占位），歌名/艺人/进度条/电平曲线在右。前端接 `view.nowPlaying{title,artist,album,artworkDataUri,elapsedSeconds,durationSeconds,isPlaying,canPrevious,canNext,canPlayPause,canSeek}`；AMS 未连接时显示“暂无播放信息”、播放控制禁用。进度本地插值推进、总时长显示，未知时长 `--:--`；进度条可拖动 seek（拖动显示目标时间，方向键 ±15 s），播放器不响应 skip 时自动只读、tooltip 提示“当前播放器不支持拖动调整进度”。
  - 上一首小圆 + 播放/暂停大胶囊 + 下一首小圆，分别向宿主发送 `previousTrack`/`playPause`/`nextTrack`，宿主经 AMS 发命令。
  - 电平曲线：蓝色渐变 canvas，时间戳采样 + rAF 插值连续滚动，sqrt 显示映射 + 尖峰包络/空间平滑 + 贝塞尔描边（显示层平滑，aria 保留真实线性电平）。
  - 输出设备卡默认显示当前设备，点展开为单列列表（限高可滑），选中即切换系统默认输出并自动收起，Esc 收起。
  - 错误与输出警告（如默认输出缺失、静音、音量接近 0）仍由宿主状态模型生成并显示。
- **设置页**：来源手机、听感三档（低延迟 60/均衡 120/更稳定 160 ms；只映射本机缓冲，A2DP 编码由 Windows 与 iPhone 协商，AAC 上限）、自动开关（断线后自动重连默认开、启动时自动连接默认关、开机自启）与“联网获取封面”开关（默认开，说明藏 tooltip）。输出选择不在设置页重复。
- **托盘**：关闭窗口隐藏到系统托盘、接收继续；托盘菜单显示主窗口、启用/停止接收、退出，双击恢复窗口。
- **图标**：蓝 2 新图标（桥拱 + 水波，海蓝 `#0066ff` 系，透明底、四角清理）已用于 exe 嵌入、托盘、标题栏、任务栏、应用内品牌与桌面快捷方式；提醒态为新图标 + 琥珀感叹角标。Windows 图标缓存可能延迟刷新，Explorer 重启/注销后才会更新（未擅自重启）。

> 状态模型有意区分：**已绑定 ⇏ 已启用（StartAsync）⇏ 已打开（OpenAsync）⇏ 正在传输真实音频**。PhoneAudio 只在检测到真实非静音 PCM 时显示“正在接收”；调试日志中对应 `sink-enabled`、`connection-opened`、`capture-started`、`streaming-start` 等事件。两页界面不再逐行展示这组内部状态，排查时以日志为准。

## 日志、设置与开机自启

### 日志

- 默认目录：`%LOCALAPPDATA%\Linked\logs\`
- 文件名：`linked-YYYYMMDD.jsonl`（JSON Lines，每行一条事件，UTF-8）
- 每条记录包含：`ts`、`seq`、`session`、`level`、`kind`、`message`，以及可选的 `data`。
- 系统区域设置/用户名不同时目录会相应变化；“打开日志”按钮直接打开当前实际日志目录。
- 使用 `--data-dir <dir>` 时，日志在 `<dir>\logs\`。
- 日志会包含蓝牙设备名称、MAC/A2DP 设备标识、音频端点 ID 等信息；请勿把日志当作公开材料随意分享。

常见事件（`kind`）包括：`app-start`、`device-scan`、`default-output`、`output-warning`、`ui-enable`、`ui-audio`、`ui-output`、`sink-enabling`、`sink-enabled`、`open-result`、`connection-opened`、`connection-closed`、`capture-endpoint-found`、`capture-starting`、`capture-started`、`capture-ready`、`capture-stopped`、`capture-gap`、`streaming-start`、`streaming-end`、`engine-stopped`、`ui-auto-reconnect`、`ui-auto-connect`、`ui-hide-to-tray`、`ui-startup`、`engine-buffer`、`bridge-buffer`、`bridge-prefill`、`bridge-underrun`、`bridge-trim`、`bridge-stats`、`output-rebuffered`、`output-switched`、`listen-state`、`listen-disabled`、`ams-attribute-read`、`ams-supported-commands`、`ui-seek`、`ams-seek`、`ams-seek-step`、`ams-seek-done`、`ams-seek-unsupported`、`artwork-lookup`。最新构建会在每次数据回调间隔 ≥ 250 ms 时记录 `capture-gap`（用于区分真正丢音和手机暂停/切歌）。

### 设置

- 默认文件：`%LOCALAPPDATA%\Linked\settings.json`
- 字段：`SelectedDeviceId`（上次选中的 A2DP 设备 ID）、`AutoReconnect`（默认 `true`）、`AutoConnectOnLaunch`（默认 `false`）、`ThemePreference`（`auto` / `light` / `dark`）、`AudioQuality`（`auto` 均衡 120 ms / `stable` 更稳定 160 ms / `low` 低延迟 60 ms）、`BufferMs`（40–240，步长 20，默认 120；40 ms 档未实测）、`OnlineArtwork`（默认 `true`，联网封面开关）。封面缓存另存 `%LOCALAPPDATA%\Linked\artwork\`。
- 音频控件在加载和保存时会归一化：未知质量值回到 `auto`，缓冲值限制在 40–240 ms 并按 20 ms 取整。输出设备选择不写入 `settings.json`，它直接切换系统默认输出，应用跟随系统默认设备。
- 设置保存为尽力而为；保存失败不会让应用崩溃。开机自启状态不在 `settings.json` 中，以注册表中的 Run 值是否可读/可写为准。

### 开机自启与还原

- 位置：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `PhoneAudio`，类型 REG_SZ，内容为带引号的 `PhoneAudio.exe` 完整路径。
- 作用域：仅当前 Windows 用户；不需要管理员权限，不创建服务或计划任务。
- 行为：应用启动时只读取该值来设置“开机自启”复选框；只有用户在界面上切换复选框时才写入/删除注册表。验证脚本使用隔离的数据目录，不会因为它们启动应用就改动这个启动项。
- 本机当前状态：复选框已开启，Run 值指向 `E:\Mysoftware\Linked\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe`。移动 exe 后需要重新设置。
- 已备份的原状在 `docs\evidence\startup-backup-20261218-010217\`：`HKCU-Run.reg` 是改动前的整个 Run 键导出（原本没有 `PhoneAudio` 值），`ORIGINAL_RUN_VALUES.txt` 列出当时的值，`rollback-startup.ps1` 可一键删除本项目的 `PhoneAudio` 值并验证缺失。若要整体恢复改动前的 Run 键，可运行 `reg import docs\evidence\startup-backup-20261218-010217\HKCU-Run.reg`；注意这会覆盖之后新加的其他 Run 值，通常优先用回滚脚本。
- 已验证：开关往返、注册表存在/缺失、清理后启动项仍保留、回滚脚本路径。**未实际执行 Windows 注销/重新登录来观察登录时启动**，因此这是登记的机制验证而非登录端到端验证。

## 当前验证结果（如实）

本节只列已经由可复现记录证明的事实；更细的逐项结果见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)，实验记录见 [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)。

### 已经验证

- **最终 PhoneAudio 构建**：干净构建 0 警告/0 错误；深色主题、PhoneAudio 显示名、启动项复选框均已进入 exe。旧 WinForms 界面的 UIA 回归脚本及证据已随 WebView2 迁移移除（历史见 git 提交）。验证 helper 的 launch → doctor → status → refresh → screenshot → snapshot → cleanup 自证在 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`；接收器 StartAsync/OpenAsync/Opened/停止、启动项 Off/On 与清理在 `docs\evidence\final-build-20261218-01\`（`receiverOpened=True`、启动项开关及注册表验证）。
- **最终构建的真实媒体播放确认仍待用户**：以上最终构建测试覆盖了接收器状态和开机自启注册，**没有让真实 iPhone 音频从最终构建播放并由用户确认**。
- **音频桥接（优化版 Linked 构建，音频代码路径与最终构建相同）**：60 秒真实手机播放的 WASAPI 回环验收通过（`docs\evidence\accept-optimized-2-*`）：实际 60.78 秒、峰值 −23.6 dBFS、RMS −36.31 dBFS、削波 0、L/R 相关 0.9954；用户确认听到“连贯正常”，并确认 3 个安静段（15.3–15.6、44.0–46.0、47.2–47.8 秒）来自切歌/暂停/缓冲，对应应用 `capture-gap` 事件 0 个。技术判定 PASS。
- **CPU/内存**：优化版 60 秒验收 12 个样本，单核 CPU 中位 23.2%、最高 32.5%；工作集 `112.15 MB`。优化前旧构建 300 秒基线为单核中位约 76%（61.3%–90.0%）、工作集约 135–138 MB。两段内容/时长不同，属于同机对比而非严格受控实验。
- **较早证据**：旧构建的 60 秒回环录音（60.75 秒，峰值 −0.76 dBFS，RMS −21.99 dBFS，用户确认可听，唯一 0.9 秒静音来自切歌）与 300 秒录音（300.44 秒，23 段安静，用户确认发生切歌/暂停/缓冲）保留在 `docs\evidence\app-proof-1-*`、`listen-1-*`。这些不能替代 30 分钟以上无干扰长测。
- **原生路径对照**：Windows 原生 `AudioPlaybackConnection` 渲染路径在这台机器上只有提示音+数字静音；隐藏采集端点有真实手机 PCM。证据见 `docs\EXPERIMENTS.md`。
- **状态分层与设备范围**：仅枚举已绑定 iPhone（设备发现过滤修复后 `acceptedIphones=1`）；日志/界面区分 StartAsync、OpenAsync、采集启动与真实音频流；`AutoReconnect` 默认开启，`AutoConnectOnLaunch` 默认关闭。
- **连接恢复（部分）**：一次连接关闭后 `OpenAsync` 连续失败（`0x8007001F`），保持应用运行时于 2026-12-18 00:12:14 自动重开成功（`open-result` Success、`connection-opened`、`capture-started`）。
- **开机自启**：当前用户 Run 项登记与开关测试通过；原状备份和回滚脚本已保留。实际注销/重新登录启动未验证。
- **验证技能**：`.dsh\skills\verify-phoneaudio\` 已创建并实际跑通 launch → doctor → drive（device-discovery）→ evidence → cleanup；清理后证据仍在。该技能的 receiver-state 路径也由 `docs\evidence\verify-phoneaudio-receiver-20261218-01\` 和最终构建测试佐证；tray/后台与开机自启已写入功能地图，托盘图标与实际登录步骤仍标注为人工检查。
- **2026-12-20 工作树的新控件（构建与单元测试）**：隔离构建 0 警告/0 错误；`tests\Unit\ReceiverStatus.UnitTests.csproj` 的 82 个单元测试通过，覆盖缓冲/质量归一化、设置读写、设置视图与输出设备视图及空设备 ID 错误；`node --check` 与 HTML/JS 引用检查通过；新版已替换正常构建目录并通过一次正常启动检查（窗口响应，`app-start` 记录 `bufferMs=120`、`audioQuality=auto`，用户 `settings.json` 未改写）。
- **2026-12-20 新控件的隔离真实界面验证**：`uia-buffer.txt`（UIA）显示缓冲步进 120→140→120 ms 且设置文件随动；`cdp-audio-results.json`（CDP 驱动页面事件）显示连接质量三档使缓冲与持久化在 160/80/120 ms 往返、三档选项与说明正确、输出搜索可见项 `2→1→0→2`、“没有匹配的输出设备”空态可见且清空后隐藏，默认设备标记、采样率文本与可访问名正确。证据在 `.dsh\runs\verify-phoneaudio-audio-controls-20261220\`。**没有**执行输出设备切换，未测切换后的桥接输出、修改缓冲后的听感、独立键盘操作与真实读屏软件。

- **2026-12-26 深夜至 12-27 凌晨新前端与图标（实机验证）**：两页一屏切换、接收页输出设备展开/选中收起/Esc 收起、设置页精简与 tooltip 说明、真实电平曲线、播放信息空态不造假均已实机验证；新图标已替换全部位置并重新构建 Release（0 警告/0 错误）。未留深色与 tooltip 浮层截图证据，长列表多设备、图标缓存刷新未验证（见下）。
- **2026-12-27 凌晨双声修复 + 按钮拆分 + AMS（实机验证）**：双声根因为 Windows「监听此设备」开启（注册表 VT_BOOL True）使 svchost 原生会话（峰值 0.57–0.75）与 PhoneAudio 桥接会话（峰值 0.45–0.71）同时在耳机出声，桥接预填充延迟造成回声感；单实例与单 BridgeSession 已排除。修复后日志 `listen-state enabled=True` → `listen-disabled`，注册表监听值变 False，原生会话 Inactive/静音/峰值 0，只剩桥接会话出声。继续/停止双按钮实测：停止→已停止接收→继续接收→恢复接收且不双声。AMS 实测：扫描 Apple 广播直连已配对 iPhone，支持命令含 0/1/2/3/4，播放信息真数据进前端，点暂停声音停、点播放恢复。Release 构建 0 警告/0 错误，82 个单元测试通过。上一首/下一首未实测切歌（避免打断听歌），用户听感确认、AMS 地址轮换后重连、30 分钟长测未验证。
- **2026-12-27 凌晨延迟/缓冲 + 进度修复（实机验证）**：rebuffer 门 + 漂移校正 ±0.1% + WasapiOut 50 ms + 采集 20 ms 分块，低延迟档 80→60 ms；60 ms 档连续播放零欠载、暂停 32 s 恢复重新蓄水、自然切歌过渡正常。AMS 属性主动读修复进度/总时长（重启即显示 3:23/3:38，切歌后 0:03→0:15/4:45 正常走动）。总延迟约 260–360 ms 为估算、未实测；40 ms 档未实测。
- **2026-12-27 电平曲线 + 联网封面（实机验证）**：曲线 rAF 插值修复约 5 fps 跳格，后续 sqrt 显示映射 + 尖峰包络/空间平滑 + 贝塞尔描边；联网封面门控/打分/简繁/缓存上线，召回修复（三段扩宽搜索）已部署，用户确认封面准确。查不到保留占位、不显示错图。
- **2026-12-27 中午拖动 seek（真机验证：网易云不支持）**：闭环差值 seek 已实现；网易云四次拖动 jump 均为 0 s（广告 skip 却忽略），自动降级只读。Release 0 警告/0 错误，单元测试 120/120。响应 skip 的其他播放器落点精度未验证。
- **验收助手日志窗口回归（2026-12-26 整理）**：`tests\acceptance-log-window.ps1` 在修复前失败、修复后通过（`docs\evidence\acceptance-logwindow-failing-before.txt`、`acceptance-logwindow-passing-after.txt`）。该测试只验证验收脚本的日志窗口处理，不是产品音频验收，且需要运行中的 PhoneAudio。

### 尚未证明 / 待完成

- ~~2026-12-25“现在听不到”现场~~：已于 2026-12-27 配对放歌闭环（真实出声 + 双声修复 + AMS/封面/seek 验证）。
- 0.1.0.0 最终构建本身的真实播放确认已被当前工作树实机播放 supersede；当前工作树的正式 30–60 分钟听感验收仍待完成。
- 30–60 分钟完全不受干扰的连续播放测试。优化版有一次约 17 分钟连续推流观察（00:30:48–00:47:50，用户随后手动停止，日志见 `docs\evidence\session-58010145-linked-20261218.jsonl`），但它没有回环录音，也不是 30–60 分钟；当前仍没有合格的 30 分钟长测结果。
- 端到端延迟绝对值（约 260–360 ms 为估算）、A/V Sync、Bluetooth Codec 细节数据（AAC 上限已确认并被用户接受）。
- 锁屏、切换到已配对 WF-1000XM5 再切回、PC 休眠/唤醒、蓝牙关闭再开、离开范围再回来的完整恢复矩阵。
- 2.4 GHz Wi-Fi 与蓝牙共存；本机 Wi-Fi 当前软件关闭，未测。
- 修改缓冲/质量后桥接按新预填充目标重开输出时的实际声音表现；独立键盘操作与真实读屏软件路径。
- 接收页输出列表在多设备长列表下的滚动/选中表现；切换后桥接热切换是否出声，以及静音/音量 0 的告警 UI 实测。
- 上一首/下一首实测切歌、AMS BLE 地址轮换后的自动重连。封面图已实现联网查图（见文末 2026-12-27 追加），命中率随曲目元数据完整度而定。拖动进度条 seek 已实现并验证（见文末 2026-12-27 中午追加）：AMS 无绝对 seek，闭环 SkipForward/SkipBackward 被网易云忽略，该播放器下进度条自动恢复只读。
- 深色主题与 tooltip 浮层的截图证据、Windows 图标缓存刷新（Explorer 重启/注销后）。
- 托盘菜单、双击恢复窗口、退出与隐藏路径的完整正式测试（“隐藏到托盘”已有日志观察；托盘菜单仍为人工验证项）。
- Windows 注销后重新登录的自动启动实测。
- 另一名不看代码的人按本 README 从零复现。
- 剩余产品偏好：是否要自动切换 Windows 默认输出设备（手动选择已实现，自动切换需实验和决定）、音质/延迟/A-V Sync 可接受阈值。

## 已知限制与待验证项

- **这台机器需要桥接才能出声**。如果你的电脑原生路径正常，也可以按 README 直接运行 PhoneAudio，但是否能脱离桥接不在本项目验证范围。
- **必须先配对 iPhone**。PhoneAudio 只接受已绑定的 iPhone；不是“装好就自动接收任何附近的手机”。
- **手机侧输出必须手动选电脑**。PhoneAudio 不能控制 iPhone 的音频输出；每次手机把输出改为其他设备后，通常需要在控制中心重新选择电脑。
- **产物必须保持运行**。关闭到托盘会继续；托盘退出或停止接收即停止。开机自启只负责启动应用，默认不自动开始接收。
- **默认输出设备不会被自动切换**。默认跟随系统；手动选择可在接收页输出设备卡完成。是否应根据连接状态自动切换仍需实验与用户偏好，当前未实现自动切换。
- **初始采集启动可能阻塞**。手机空闲时，启动 WASAPI 采集可能等待约 30 秒或失败，随后自动重试；界面可能长时间显示“正在启动采集”。理想的使用顺序是先在手机开始播放、控制中心选电脑，再等待采集就绪。
- **延迟未实测**。当前链路：采集 20 ms 分块 + rebuffer 目标（低延迟 60/均衡 120/更稳定 160 ms，手动 40–240 ms）+ 漂移校正 + 重采样 + WasapiOut 50 ms，另有蓝牙编码/传输延迟；总延迟约 260–360 ms 为估算。A/V Sync 可能无法满足看视频唇形同步要求。
- **CPU**：优化版 60 秒推流测量已降到单核中位 23.2 %，但长时高负载、热稳定性和其它内容下的表现仍未测；旧构建曾经达到单核中位约 76 %。
- **自动重连**目前只在一次真实断连后恢复的场景中得到验证；长时间断连、反复断开、不同原因中断仍需测。
- **开机自启**依赖当前用户 Run 启动项和当前 exe 路径；移动程序目录后需要重新勾选；实际注销/重新登录行为未实测。注册表改动前的原状和回滚脚本见 `docs\evidence\startup-backup-20261218-010217\`。
- **打包与权限**：当前为非打包 x64 应用；未签名。PowerShell/防病毒软件可能对生成的 exe 给出警告。没有安装器或卸载器，也不提供自动更新。
- **单实例**：整个 Windows 会话只能运行一个 PhoneAudio。不能用两个数据目录并排运行两份（互斥锁按 Windows 会话生效）。
- **仅在本机实测**：未验证其他 iPhone 型号/iOS 版本、其他蓝牙适配器、其他声卡/耳机、其他系统语言或区域设置。隐藏采集端点名称来自 Windows 蓝牙音频组件，使用本地化名称。
- **NAudio 依赖**：应用使用 MIT 许可的 NAudio 2.2.1 库操作 WASAPI，不是 Windows 原生自带的代码，但它不需要安装驱动。详见 [第三方组件](#第三方组件)。
- **测试覆盖**：最终构建的 UI/接收器/启动项已测试；真实音频与 30 分钟长测未在最终构建上执行。当前工作树有 120 个单元测试（状态/设置/视图、缓冲、封面匹配、seek 规划）；系统默认输出切换后的桥接热切换、30–60 分钟长测尚未验证。验收脚本、helper 与验证技能均已实际运行，但尚未覆盖恢复矩阵、延迟、A/V Sync 与托盘菜单。
- **Codec 信息**：Windows 的 A2DP Sink API 不直接暴露 codec；本机确认 Profile 是 A2DP Sink、编码 AAC 上限、无损不可能（用户已接受），不承诺 aptX/LDAC。听感三档只调整本机缓冲，不改变 A2DP 编码。

## 故障排查

| 现象 | 先检查什么 |
| --- | --- |
| 来源手机里没有 iPhone / 显示“未找到已配对手机” | iPhone 是否已与这台电脑配对、蓝牙是否打开、手机是否显示“已连接”。点击 **刷新**。PhoneAudio 只枚举已绑定且存在 A2DP Sink 的 iPhone。 |
| iPhone 控制中心看不到电脑名称 | 先确认 Windows 中 iPhone 处于已配对/连接状态，PhoneAudio 已点击“启用并接收”；电脑蓝牙名在测试机为 `YELLOW`。如果仍看不到，尝试在 Windows 设置中断开再重新连接 iPhone，或关闭手机蓝牙再打开。 |
| 一直显示“连接未打开（等待连接）” | 手机蓝牙未连接、距离太远或已关闭。默认开启自动重连，保持 PhoneAudio 运行并把手机恢复连接，界面会再次尝试 OpenAsync。 |
| 状态显示“已打开”，但“媒体流”一直无音频 | 在 iPhone 上开始播放，并在控制中心把输出切到电脑。等待采集启动。确认电脑默认输出是耳机、未静音、音量 > 0。查看日志 `capture-starting`、`capture-started` 与 `streaming-start`。 |
| 连接偶尔失败，错误里出现 `UnknownFailure` 或 `0x8007001F` | 多为手机不在线/蓝牙链路不可用；默认自动重试。把手机带回并恢复连接后应看到 `open-result` Success。持续失败时，重新在 Windows 蓝牙设置中连接 iPhone。 |
| 界面显示橙色的输出警告 | 默认输出缺失、被静音或音量接近 0。打开 Windows 声音设置或点击警告面板里的“声音设置”按钮调整；也可以在接收页输出设备卡里选择其他活动的播放设备。PhoneAudio 不自动改系统默认音频端点。 |
| 采集中但耳机没声音 | 检查第 2 步的默认输出、耳机音量、以及 Windows 音量合成器中 PhoneAudio 的会话是否被单独静音；确认 iPhone 播放内容和输出选择。 |
| 关闭窗口后不再接收 | 关闭按钮默认只隐藏到托盘，接收应继续；从托盘菜单确认应用仍存在。如果从托盘选择“退出”或点击“停止接收”，接收会停止。重新打开应用并点击“启用并接收”。 |
| 再次启动提示“PhoneAudio 已经在运行” | 单实例应用。请查看系统托盘的 PhoneAudio 图标或任务栏；从托盘退出旧实例后再启动。 |
| 勾选了“开机自启”但登录后没有启动 | 先检查 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `PhoneAudio` 值是否指向当前 exe 路径（路径变形或移动 exe 后需重新勾选）。实际注销/重新登录行为尚未在本项目验证；可在应用内关开一次复选框让注册表值刷新。 |
| 视频画面与声音不同步 | 这是当前已知限制。桥接缓冲与重采样会引入延迟，尚未测得 A/V Sync 阈值。 |

故障仍无法解决时，保留 `%LOCALAPPDATA%\Linked\logs\` 下的 JSONL 日志（尤其是最后一次会话），连同 Windows 版本、iPhone 型号/iOS 版本、蓝牙适配器型号和是否使用有线/蓝牙耳机一起反馈。PhoneAudio 不上传任何遥测。

## 验收脚本与验证技能

详细逐项结果见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)。

### 一键音频验收（需真实播放）

`scripts\acceptance-audio.ps1` 由验收工具录制默认输出端点的 WASAPI 回环，并在录音期间采 CPU/内存，最后判断音频结果：

```powershell
# 先启动 PhoneAudio，选 iPhone，点击“启用并接收”，并让 iPhone 正在播放、控制中心输出选电脑
pwsh -NoProfile -File .\scripts\acceptance-audio.ps1 -Seconds 300 -RunId my-run
```

它会：

1. 检查 PhoneAudio 正在运行且当前会话已经 `connection-opened`；若尚未检测到 `streaming-start`，会打印 iPhone 操作步骤并等待用户按 Enter；
2. 启动 `tools\LoopRec`，把默认媒体输出端点录成 16-bit PCM WAV，并每 5 秒记录 PhoneAudio 的 CPU/内存；
3. 用 `tools\analyze_loopback.py` 产出峰值/RMS/削波/声道相关/静音段等分析；
4. 把录音时间范围内的应用日志切片、将安静段与 `capture-gap` 日志对照；
5. 写 `runs\accept-<RunId>\result.json` 并打印技术判定。

注意：脚本不会替你启动 PhoneAudio，也不会替你按 Enter；手动操作用户仍必须在 iPhone 上保持播放。静音段是否由切歌/暂停/内容缓冲造成，需要用户确认；脚本只做技术证据，不替用户宣称“无断音”。

### 验收助手日志窗口回归

`tests\acceptance-log-window.ps1` 用 fixture 数据目录与真实 `scripts\acceptance-audio.ps1` 检查：录制进行中进入窗口的 `capture-gap` / `streaming-end` 日志事件必须进入验收结果。它需要已有运行中的 PhoneAudio（只采样其 PID，不启动、停止或改动应用），不是产品音频验收。

```powershell
pwsh -NoProfile -File .\tests\acceptance-log-window.ps1
```

修复前失败与修复后通过证据：`docs\evidence\acceptance-logwindow-failing-before.txt`、`acceptance-logwindow-passing-after.txt`。

### UI 验证 helper

`scripts\linked-ui.ps1` 使用 PowerShell 7 + UI Automation 启动隔离实例、读数、点击、截图、读取日志和清理：

```powershell
pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch
pwsh -NoProfile -File .\scripts\linked-ui.ps1 doctor
pwsh -NoProfile -File .\scripts\linked-ui.ps1 status
pwsh -NoProfile -File .\scripts\linked-ui.ps1 click -Id refreshButton
pwsh -NoProfile -File .\scripts\linked-ui.ps1 start
pwsh -NoProfile -File .\scripts\linked-ui.ps1 stop
pwsh -NoProfile -File .\scripts\linked-ui.ps1 cleanup
```

它只清理自己启动并按 PID/开始时间/路径记录的实例，不按进程名杀进程，也不删除证据。完整选择器、动作和证明标准见验证技能。

### 原始工具

```powershell
# 仅录制默认媒体输出端点（验收用，不是产品功能）
dotnet build .\tools\LoopRec\LoopRec.csproj -c Release
dotnet .\tools\LoopRec\bin\Release\net7.0-windows10.0.19041.0\LoopRec.dll 60 runs\manual-proof

# 对录好的 WAV 生成 JSON 分析
python .\tools\analyze_loopback.py .\runs\manual-proof\loopback-default.wav
```

### 验证技能

项目内验证技能位于 [`.dsh/skills/verify-phoneaudio/SKILL.md`](.dsh/skills/verify-phoneaudio/SKILL.md)（功能地图见 [`features/README.md`](.dsh/skills/verify-phoneaudio/features/README.md)）。它提供从空数据目录启动、Doctor 检查、UIA 驱动、证据采集与清理流程；helper 自证记录在 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`。旧的 `tests\ui-accessibility.ps1` 已随 WebView2 迁移删除，当前界面的验证证据见“当前验证结果”。该技能覆盖设备发现、接收器状态、真实音频、自动重连与托盘/后台（含开机自启）五条用户路径，其中托盘图标和实际登录步骤明确标注为需要真人的手动检查。后续维护建议使用 `/pstack-maintain-verification-skill`。

## 开发与目录结构

```text
src\Linked\                产品源码（.NET 7 WinForms + WebView2，x64，NAudio 2.2.1；项目名仍为 Linked）
  Program.cs               单实例、--data-dir、静态日志初始化、异常记录、app-start 状态
  MainForm.cs              WebView2 宿主窗口、web 消息路由、托盘、设备/输出设置刷新
  ReceiverEngine.cs        连接生命周期、打开/重试、采集守护、输出监视、缓冲目标
  BridgeSession.cs         隐藏端点采集 → rebuffer 门 → 漂移校正 → 重采样 → 当前默认输出（WasapiOut 50 ms）
  AudioBuffering.cs        rebuffer 门与时钟漂移校正（±0.1%）
  NativeA2dpSessionGuard.cs 关闭 Windows「监听此设备」+ 静音原生会话，防双声
  AmsClient.cs             AMS BLE 直连：播放信息/播放暂停/切歌/闭环 seek
  SeekPlanner.cs           闭环差值 seek 的跳距学习与步进规划
  ArtworkLookup.cs         联网封面：门控/打分/三段召回/缓存（iTunes）
  SimplifiedTraditional.cs OpenCC 简繁字表（封面查询与匹配归一）
  ReceiverStatus.cs        接收状态、错误/警告文案、按钮、托盘摘要与无障碍名称
  ReceiverFailure.cs       引擎类型化失败（kind + raw detail）
  ViewState.cs             宿主到 WebView2 的视图模型
  ViewModelBuilder.cs      由接收状态、引擎快照和设置构建视图
  A2dpEndpointLocator.cs   从活动的 WASAPI 会话反查隐藏 A2DP 采集端点
  AudioEndpointInfo.cs     默认媒体端点信息、静音/音量信息
  AudioProfile.cs          缓冲范围与连接质量三档映射
  OutputEndpointCatalog.cs 活动输出枚举与系统默认输出切换
  DeviceCatalog.cs         枚举已绑定 iPhone 的 A2DP Sink
  AppSettings.cs           settings.json 读写
  StartupRegistration.cs   HKCU Run 开机自启读写
  HostTheme.cs             WebView2 宿主窗口配色辅助
  UiTheme.cs / UiSurface.cs / UiControls.cs / UiIcons.cs  WinForms 控件、图标与主题辅助
  Web\                     WebView2 界面（index.html 内嵌脚本 + styles.css；旧 app.js 不再引用，仅保留文件）
  Assets\                  PhoneAudio.ico 与 PhoneAudioAttention.ico
  AppLog.cs                JSONL 日志与内存中的最近事件
  app.manifest             非打包、asInvoker、Windows 10/11 支持声明
scripts\                     验收与辅助脚本（linked-ui.ps1、acceptance-audio.ps1）
tools\LoopRec\              验收录制工具（非产品功能）
tools\AmsSpike\             AMS 只读探针（非产品功能，见 docs/EXPERIMENTS.md §8）
tools\analyze_loopback.py   WAV 分析（验收用）
docs\                       实验记录、逐项验收、证据、截图；当前状态见 docs\STATUS.md
.dsh\skills\verify-phoneaudio\  项目验证技能与功能地图
tests\acceptance-log-window.ps1 验收助手的日志窗口回归（需运行中的 PhoneAudio）
tests\Unit\                 无硬件的单元测试（状态、音频档位、设置、视图字段）
tests\Integration\          A2dpEndpointLocator 硬件集成测试（需真实 iPhone）
runs\                       本地运行产物（已 git 忽略；WAV 不提交）
```

### 关键实现约定

- 只有真实非静音 PCM（峰值 > 约 1e-5，持续约 2.5 秒内的最近数据）才把状态显示为“媒体流有音频”。
- 接收状态严格分层：已绑定、A2DP 枚举成功、`StartAsync` 成功、`OpenAsync` 成功、采集端点找到、采集已启动、近 2.5 秒内检测到音频。
- 隐藏采集端点不硬编码；每次连接后从活动渲染端点的 loopback 会话标识反查，并用 `ConnectedToDeviceId` 校验它确实对应所选 A2DP Sink。
- 输出端点默认跟随 Windows 默认媒体输出；默认端点变化或播放失败时会尝试重新绑定输出。接收页输出设备卡可切换系统默认输出（Console 与 Multimedia 角色），PhoneAudio 继续跟随系统默认设备（未完成完整实测）。
- 缓冲目标在 `BridgeSession` 创建时传入，也可在运行中更新。听感三档只映射到推荐缓冲（低延迟 60/均衡 120/更稳定 160 ms，手动 40–240 ms），不读写蓝牙 codec（AAC 上限）。欠载/暂停/切歌后 rebuffer 门重新蓄水，漂移校正 ±0.1% 保持水位居中。
- AMS 走 BLE 中央直连已配对 iPhone（正规征集广播被 Windows 禁、AVRCP 不通）；播放信息真数据 + 播放/暂停/切歌命令，封面靠可选联网查图（默认开、门控防错图）。seek 无绝对命令，闭环 skip 差值方案，播放器忽略 skip 时自动只读。
- 双声防护 guard 关闭「监听此设备」并静音原生会话且不自动恢复；需要时在声音控制面板/音量合成器手动恢复。
- 采集启动在后台任务中进行；失败或采集流停止会自动重试，最多等待约 30 秒（WASAPI 初始化的表现）。
- 应用内的 `capture-gap` 日志记录相邻数据回调间隔 ≥ 250 ms 的情况。它既可能来自手机暂停/切歌，也可能是链路或桥接问题，需要结合内容与用户确认判断。
- 开机自启只在用户切换复选框时写注册表；启动时只读，不因测试或自动重试写入。
- 应用显示名由 `AssemblyName` 改为 `PhoneAudio`；互斥锁、`%LOCALAPPDATA%\Linked`、日志文件名、源码工程名和 `.csproj` 路径保持内部兼容。

### 开发验证命令

```powershell
# 构建产品
dotnet build .\src\Linked\Linked.csproj -c Release --nologo

# 构建验收录制工具
dotnet build .\tools\LoopRec\LoopRec.csproj -c Release --nologo

# 单元测试（隔离输出；无需真实 iPhone、声卡或 WebView）
dotnet test .\tests\Unit\ReceiverStatus.UnitTests.csproj -c Release -o .dsh\runs\receiver-status-tests -a x64 --nologo

# Web UI 脚本已内嵌 index.html（系统拒写 .js）；旧 app.js 不再引用，
# node --check app.js 不再检查当前前端，不要用它当新版语法证据

# PowerShell 语法检查
$tokens=$null; $errors=$null
[System.Management.Automation.Language.Parser]::ParseFile(
  (Resolve-Path .\scripts\acceptance-audio.ps1), [ref]$tokens, [ref]$errors) | Out-Null
if ($errors) { $errors | ForEach-Object { $_.Message } } else { 'PARSE OK' }
```

## 第三方组件

- [NAudio](https://github.com/naudio/NAudio) 2.2.1 — MIT License。用于 WASAPI 采集/渲染与重采样。完整许可证文本见 NuGet 包或上游仓库；本项目不修改 NAudio。
- OpenCC 简繁字表 — Apache-2.0。用于封面查询词简转繁与候选名简繁归一比较（`SimplifiedTraditional.cs`）。封面图片来自 Apple iTunes Search API（免 key），仅在“联网获取封面”开启时查询，图片缓存在本机。
- .NET 7 / Windows Forms — Microsoft .NET Foundation 开源运行时/框架。

## 相关文档

- [docs/STATUS.md](docs/STATUS.md)：当前现场、最短阅读路径与未解决事项。
- [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)：为什么走桥接、WASAPI 证据、CPU 诊断与优化结果、设计决策。
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)：逐项 PASS/FAIL/PENDING 结果与证据。
- [docs/evidence/](docs/evidence/)：已提交的分析摘要、关键日志切片、启动项备份与验证产物。
- [GLOSSARY.md](GLOSSARY.md)：ReceiverStatus、ReceiverState、ReceiverFailure 等术语。
- [tests/Unit/README.md](tests/Unit/README.md) / [tests/Integration/README.md](tests/Integration/README.md)：单元测试与硬件集成测试说明。
- [tools/README.md](tools/README.md)：验收工具用法。
- [.dsh/skills/verify-phoneaudio/SKILL.md](.dsh/skills/verify-phoneaudio/SKILL.md)：验证技能。

## 还原与卸载

本项目不安装驱动、不创建服务、不会自动修改系统默认音频端点；但接收页输出设备卡会在用户主动选择时切换 Windows 默认输出（Console 与 Multimedia）。它写入的持久状态：

1. 日志、设置与封面缓存：`%LOCALAPPDATA%\Linked`（含 `artwork\`，或 `--data-dir` 指定的目录）。双声防护关闭的 Windows「监听此设备」不会自动恢复，移除应用后如需原生监听请在声音控制面板手动打开。
2. 仅当勾选“开机自启”时：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `PhoneAudio` 值。本机当前已勾选。改动前原状备份在 `docs\evidence\startup-backup-20261218-010217\`，可用其中的 `rollback-startup.ps1` 删除该值。
3. 系统默认音频输出：仅在你从接收页输出设备卡选择设备时改变；可在 Windows 声音设置或再次在本应用中选择其他设备恢复。应用不会记录旧默认设备，也不提供自动回滚。

完全移除：先退出 PhoneAudio；取消“开机自启”或运行上述回滚脚本；删除程序目录以及 `%LOCALAPPDATA%\Linked`；如需恢复系统默认输出，请在 Windows 声音设置中重新选择。以上不会卸载系统驱动或清除其他应用的音频设置。

## 2026-12-27 凌晨追加：电平曲线流畅度 + 联网封面（seek 待办）

- **电平曲线为何卡**：宿主 200 ms 轮询推送整份 view（签名去重），前端只在推送时重绘，且每帧把 90 点历史整体左移一格——实际约 5 fps、整条曲线一格一格跳；另有每帧新建渐变、`map` 分配点数组、固定 900×160 canvas 被缩放绘制等开销。
- **曲线修复（只改前端 `Web/index.html`，未动音频链路/延迟参数）**：电平样本带时间戳保存，`requestAnimationFrame` 按显示刷新率绘制，在 `now-220ms`（约一个宿主周期）处对相邻真实样本做 smoothstep 插值，18 s 窗口（原 90 点×200 ms）连续滚动；数值仍全部来自宿主真实电平，帧间只是插值、不造假。canvas/ctx/渐变缓存，backing store 按显示尺寸×DPR（上限 2）只在尺寸变化时调整，点坐标复用预分配数组，aria/DOM 只在变化时写。切到设置页、页面隐藏、静音且曲线已平后停 rAF；`prefers-reduced-motion` 时不跑动画、只随宿主推送静态更新。外观保持原蓝渐变（线宽按 DPR 微调）。
- **联网封面（新增 `ArtworkLookup.cs` + `SimplifiedTraditional.cs`）**：AMS/ANCS 不给封面。设置页新增开关「联网获取封面」（默认开，用户要求封面功能；说明藏 tooltip：切歌时把艺人、专辑和歌名发给 Apple iTunes 查询、图片缓存在本机，关闭后只显示占位图）。门控：艺人+专辑+歌名+时长齐全且曲目标识稳定 >1.2 s 才查（网易云标题轮换歌词、艺人空/时长 0 不查）；按艺人+专辑查 iTunes Search API（免 key，CN→TW→默认区，TW 查询词简转繁），候选打分要求艺人+专辑都匹配、时长/歌名佐证（阈值 75，错艺人/错专辑直接拒绝），简繁归一折叠比较（OpenCC 字表，Apache-2.0）；封面 URL 改 600×600，下载校验图片魔数后转 data URI 填 `view.nowPlaying.artworkDataUri`，按艺人+专辑缓存到 `%LOCALAPPDATA%\Linked\artwork\` 防重复查，未命中 15 分钟内不重试。查不到/不自信/开关关闭一律保留蓝色音符占位，宁可占位不显示错图；切到新专辑先清旧封面。实机发现网易云艺人字段也会轮换变体（`DJ OKAWARI/fox capture plan` → 再拼歌名段），封面身份改按艺人首段+专辑，避免已找到的封面被变体清掉重查成未命中。
- **seek 待办（最后做，本次未实现）**：拖动进度条 seek 调手机播放位置——用户明确说不着急、留到最最后。实现前需先验证 AMS 是否支持 seek/播放位置设置（RemoteCommand 是否有 seek 类命令、或 EntityAttribute 播放位置是否可写、iOS/网易云是否响应），验证通过再做前端拖动交互；未验证前进度条保持只读显示。
- **构建/测试**：Release 0 警告 0 错误；单元测试 108/108（新增 `tests/Unit/ArtworkMatcherTests.cs` 11 项：门控、错艺人/错专辑拒绝、简繁匹配、URL 放大、魔数校验等）；前端内嵌脚本 `node --check` 通过。备份：`Web/index-backup-before-curve-artwork-20261227.html`、`MainForm.cs.bak-before-curve-artwork-20261227`、`ViewModelBuilder.cs.bak-before-curve-artwork-20261227`、`ViewState.cs.bak-before-curve-artwork-20261227`、`AppSettings.cs.bak-before-curve-artwork-20261227`、`docs/STATUS.md.bak-before-curve-artwork-20261227`、`README.md.bak-before-curve-artwork-20261227`；日志在 `runs/curve-artwork-20261227/`。

## 2026-12-27 中午追加：拖动进度 seek（已验证：网易云不支持）

- **AMS 规范结论**：RemoteCommand ID 只有 0–13（Play/Pause/TogglePlayPause/NextTrack/PreviousTrack/VolumeUp/VolumeDown/AdvanceRepeatMode/AdvanceShuffleMode/SkipForward=9/SkipBackward=10/LikeTrack/DislikeTrack/BookmarkTrack），**没有绝对 seek / SetPlaybackPosition 命令**；SkipForward/SkipBackward 是单字节无参数命令，跳多少秒由 iPhone 上的播放器 App 决定。EntityAttribute 只能写 [entity, attribute] 再读值，播放位置不可写。RemoteCommand 特征是 write+notify，支持集只能靠通知得知（连接后主动读返回 ProtocolError，日志 `ams-supported-commands`）。
- **实现（闭环差值 seek）**：前端进度条可拖（pointer drag，拖动显示目标时间、手柄 hover/拖动可见、松手 post `{type:"seekTo", seconds}`、拖动期与松手后短暂不被宿主推送覆盖、未知时长不可拖、方向键 ±15 s）；宿主 `AmsClient.SeekToAsync` 反复发 SkipForward/SkipBackward，每跳后经 EntityAttribute 回读真实位置、学习该 App 的跳跃秒数（`SeekPlanner`，单测覆盖），直到剩余距离 ≤ 半个跳跃间隔——精度上限为跳跃间隔的一半（如 15 s 间隔 → ±7.5 s）。日志：`ui-seek` / `ams-seek` / `ams-seek-step` / `ams-seek-done`。
- **真机验证（2026-12-27 12:37–12:40，播放器为网易云音乐）**：网易云上报的支持集多次包含 9/10（如 `[13,9,5,1,10,6,2,11,0,3,12,4]`），但命令写入 Success 后位置纹丝不动——播放中拖到 65.4 s（当时 161.7 s）、154.7 s、113.2 s（当时 9.5 s）三次、暂停中拖到 135.8 s（当时 63.2 s）一次，每次两跳实测 jump 均为 0 s（暂停探针 63.2→63.2 精确不变）。结论：**网易云广告了 skip 却忽略它（或跳跃间隔为 0），AMS 通道下无法 seek**，不是发送格式问题（同一通道 play/pause/切歌正常）。
- **降级行为**：检测到连续两跳位置不动后判定该播放器不支持 seek（日志 `ams-seek-unsupported`），进度条恢复只读、手柄消失、tooltip 变为「当前播放器不支持拖动调整进度」，不再假装能拖；切换播放器或支持集变化时自动重置，换一个真正响应 skip 的 App（如播客类）拖动会自动可用。未改音频链路/延迟/缓冲/封面/曲线。
- **构建/测试**：Release 0 警告 0 错误；单元测试 120/120（新增 `tests/Unit/SeekPlannerTests.cs` 10 项）；前端内嵌脚本 `node --check` 通过；源码与 Release `Web/` 已同步。备份：`AmsClient.cs.bak-before-seek-20261227`、`MainForm.cs.bak-before-seek-20261227`、`ViewState.cs.bak-before-seek-20261227`、`Web/index-backup-before-seek-20261227.html`、`Web/styles-backup-before-seek-20261227.css`；日志在 `runs/seek-20261227/`。未验证：响应 skip 的其他播放器 App 上的实际落点精度、切歌按钮实测（避免打断听歌）。

## 2026-12-27 中午同步追加：定版前端 / 曲线平滑 / 封面召回 / AAC

- 本段与正文为同一次全量同步；凌晨追加中“seek 待办/未实现”已被中午 seek 追加 supersede，保留原文作过程记录。
- **定版前端**：顶栏合并胶囊（继续｜停止｜刷新）、“正在接收”蓝底胶囊 + 呼吸点、横向播放卡（封面左、歌名/进度/曲线右）、上一首/下一首小圆 + 播放/暂停大胶囊、品牌图标+名字左移、间距微调后用户确认“先这样”。两页一屏、详情页已删、删小字藏 tooltip、Audio 海蓝。
- **电平曲线**：rAF 插值之后继续 sqrt 显示映射 + 尖峰包络平滑（快攻慢释）+ [1,2,3,2,1] 空间平滑两遍 + 二次贝塞尔描边，均为显示层。
- **封面召回修复已部署**：三段扩宽搜索（song CN/TW/US → album 实体 CN/TW/IT/JP/HK/US → 艺人+真实标题段），用户确认封面准确；门控防错图、简繁匹配、缓存与占位策略不变。
- **AAC 决定与延迟估算**：AAC 为编码上限、无损不可能，用户接受；低延迟档 60 ms + WasapiOut 50 ms，总延迟约 260–360 ms 为估算、未实测。
- **构建/测试**：Release 0 警告 0 错误，单元测试 120/120。未验证：30–60 分钟长测、上一首/下一首实测切歌、其他播放器 seek 精度、深色/tooltip 截图、图标缓存、锁屏/休眠恢复、输出热切换。
