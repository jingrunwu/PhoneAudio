# PhoneAudio — iPhone A2DP 音频接收

PhoneAudio（仓库目录、源码工程、内部命名空间仍保留 `Linked`，数据目录仍是 `%LOCALAPPDATA%\Linked`，日志仍是 `linked-YYYYMMDD.jsonl`）是一个只做一件事的 Windows 桌面小工具：把已绑定 iPhone 正在播放的音乐、视频或短视频媒体声音，通过蓝牙 A2DP 送到这台 Windows 电脑，再从电脑的默认耳机中播放出来。

> 当前版本：0.1.0.0（2026-12-18 交付构建）
>
> 实测环境：iPhone 17 / iOS 27.3 作为 A2DP Source；Windows 11 家庭版中文（build 26300）x64、Intel 无线蓝牙、电脑蓝牙名 `My-PC` 作为 A2DP Sink；默认媒体输出为 `耳机 (Realtek(R) Audio)`。
>
> 已确认的产品偏好：应用名 **PhoneAudio**、**深色主题**、**开机自启开启**、启动时**不自动连接**（每次由用户点击“启用并接收”）。
>
> PhoneAudio 不是通用蓝牙音频接收器。目前只验证了这一台 iPhone 与这一台 Windows 电脑的组合；30–60 分钟无人为干扰长测和最终构建的真实播放确认仍未完成，详见“当前验证结果”。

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
- 把手机音频送到 Windows 当前默认媒体输出端点（只跟随系统，不修改系统默认设备）。
- 断线后自动重试（默认开启），把连接/错误信息写入本地日志。
- 关闭窗口时隐藏到系统托盘，接收继续运行。
- 支持可选的开机自启（当前用户 Run 启动项，可在应用内开关并还原）。

**不做：**

- 不支持 HFP / 通话 / 微信语音 / 麦克风输入 / 多设备切换 / 跨平台。
- 不控制 iPhone 的播放内容、播放进度或音量，也不能按 App 抓取手机声音。
- 唯一的声音来源是手机当前发给电脑的 A2DP 媒体声。手机把输出切到其他蓝牙耳机、扬声器或 AirPlay 时，Windows 收不到声音。
- 不实现蓝牙协议、Codec Negotiation 或音频解码；不承诺 aptX、LDAC 等编码。
- 不支持 AirPlay。Wi-Fi 不是本工具的音频传输方式。
- 不添加硬件、不安装蓝牙/音频驱动、不创建 Windows 服务。
- 不会自动切换 Windows 的系统默认输出设备。是否值得做自动切换仍需实验后由用户决定。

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
   │  PhoneAudio：WASAPI Capture → 400 ms 缓冲 → 重采样到输出格式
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
- 一副接在电脑上的耳机；它需要在 **Windows 设置 → 系统 → 声音** 中设为默认输出。
- 可选：PowerShell 7 与 Python 3（带 `numpy`）仅用于验收脚本；日常使用不需要。

> 打包状态：目前是非打包（unpackaged）的 .NET 7 WinForms x64 程序，未签名、无安装器、无需管理员权限。把输出目录复制到其他目录即可移动；但可执行文件必须能在其依赖 DLL 旁边找到。应用内可勾选“开机自启”，它只写当前用户的 Run 启动项（见“开机自启与还原”）。

## 从源码构建

```powershell
cd C:\path\to\PhoneAudio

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
.\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe --data-dir C:\path\to\PhoneAudio\runs\my-test-data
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
2. 在 **设置 → 系统 → 声音** 中把耳机设为默认输出（媒体/音量图标的输出）。
3. 确认耳机没有静音、音量大于 0。

PhoneAudio 会显示当前实际输出端点；如果默认设备不是耳机、被静音或音量为 0，界面会显示橙色警告，并提供一个“声音设置”按钮。PhoneAudio 不会替用户修改系统默认设备，也不会自动切换默认输出。

### 3. 启动 PhoneAudio 并启用接收

1. 运行 `PhoneAudio.exe`。如果托盘里已经有一个 PhoneAudio，再次运行只会提示“PhoneAudio 已经在运行”。
2. 在“iPhone”下拉框中选择你的 iPhone。只有一个已绑定 iPhone 时会自动选中；连接后下拉框显示“iPhone（已绑定）· 蓝牙已连接”。
3. 点击 **启用并接收**。
4. 观察“接收状态”卡片：

   - “接收服务（StartAsync）”应显示已启用；
   - “连接（OpenAsync）”需要显示已打开；
   - 随后“采集端点”会从“正在定位…”变成 `麦克风 (iPhone A2DP SNK)`；
   - 实际输出端点应显示 `耳机 (Realtek(R) Audio)（媒体默认（Multimedia）） · 耳机` 一类的当前系统默认媒体设备。

   如果手机此刻不在附近或蓝牙未连接，OpenAsync 可能失败；默认会自动重试（界面会显示错误信息）。把手机拿回来、保持蓝牙配对连接，PhoneAudio 会自动再次尝试。

> 启动时自动连接默认未勾选（已确认的产品偏好）：每次打开应用后需要手动点击“启用并接收”。登录自启只负责启动应用，不会自动开始接收。断线后的自动重试是另一项，默认开启。

### 4. 在 iPhone 上把声音切到电脑

这一步必须在 iPhone 上手动完成，PhoneAudio 无法代替：

1. 先在 iPhone 上开始播放一段有声音的音乐、视频或短视频。
2. 从 iPhone 右上角下拉打开 **控制中心**，点击/长按媒体卡片里的音频输出按钮。
3. 在输出设备列表中选择电脑的蓝牙名称。本机在列表里显示为 **My-PC**。
4. 保持播放。如果列表里没有电脑，先确认 iPhone 的蓝牙已连接这台电脑、PhoneAudio 处于启用状态，再重新打开控制中心。

### 5. 等待采集开始并确认出声

1. 启动采集可能需要几秒钟；在某些状态下，首次打开隐藏采集端点可能要等待约 30 秒，期间日志会出现 `capture-starting`。如果启动失败，PhoneAudio 会自动重试。
2. 采集成功后，“媒体流（实际音频）”会显示正在接收的音频（有数据时出现“正在接收手机音频”），电平条会随音乐变化。
3. 声音会从第 2 步选定的默认媒体输出端点（耳机）播放。
4. 如果“接收服务/连接”已打开但界面仍显示“无音频流”，先确认 iPhone 确实在播放、控制中心输出选的是电脑，并检查电脑默认输出和音量。

### 6. 日常使用

- 关闭窗口（右上角 X）默认只是 **隐藏到托盘**，接收继续运行；从托盘菜单选择“退出”才会真正退出。
- 点击 **停止接收** 会结束当前接收会话并释放采集/播放。
- 保持 PhoneAudio 运行是出声的必要条件；它不是 Windows 服务。只有勾选“开机自启”后，登录 Windows 时才会启动应用（普通启动，不自动连接）。
- 手机每次把媒体输出切到别处后，都需要重新在控制中心选择电脑；iPhone 是否记住输出设备取决于系统行为。
- 单实例：同一 Windows 会话只能运行一个 PhoneAudio。

## 界面与状态

主窗口（中文，深色主题）包含：

- 顶部：`PhoneAudio — iPhone 音频接收`，只接收已绑定 iPhone 的 A2DP 媒体音频，右侧标记“iPhone → Windows”和“仅 A2DP Sink”。
- iPhone 下拉框与 **刷新**：重新扫描已绑定 iPhone 的 A2DP Sink。
- **启用并接收 / 停止接收**：启动或停止接收会话。
- 接收状态卡片：

  | 行 | 含义 |
  | --- | --- |
  | 绑定 | 选中 iPhone 及其蓝牙地址；仅显示已绑定 iPhone。 |
  | 接收服务（StartAsync） | A2DP Sink 是否已由本应用启用。成功不等于正在收音频。 |
  | 连接（OpenAsync） | A2DP 连接是否已经打开（或正在打开）。成功仍不等于正在播放。 |
  | 媒体流（实际音频） | 是否在最近约 2.5 秒内检测到非静音的手机 PCM 数据。只有这一行才代表“真的在接收声音”。 |
  | 实际输出端点（桥接） | 当前桥接把声音播放到哪个 Windows 媒体输出端点；未采集时显示“尚未桥接；系统默认…”。 |
  | 采集端点 | 找到的隐藏 A2DP 采集端点名称（通常为“麦克风 (iPhone A2DP SNK)”）。 |

- 错误标签与橙色警告面板：例如默认输出不是耳机、静音、音量为 0，或 OpenAsync 失败。
- 电平条与统计：手机音频信号、缓冲毫秒数、已接收字节数。
- 最近事件：最多最近 9 条事件（完整日志在磁盘上）。
- 复选框：
  - **断线后自动重连**（默认勾选）：连接关闭后持续重试打开；取消后关闭连接会停止该次接收。
  - **启动时自动连接**（默认未勾选，已确认的产品偏好）：下次启动时，如果已保存的 iPhone 仍存在，自动启用接收。
  - **开机自启**（当前已勾选）：登录 Windows 时启动 PhoneAudio。它只写当前用户 Run 启动项；复选框启动时读取注册表，切换时才写入。
- 按钮：**打开日志**（打开日志目录）、**隐藏到托盘**。
- 托盘菜单：显示主窗口、启用/停止接收、退出；双击托盘图标恢复窗口。窗口标题随接收状态显示“未启用 / 已启用，等待播放 / 正在接收手机音频”。

> 状态模型有意区分：**已绑定 ⇏ 已启用（StartAsync）⇏ 已打开（OpenAsync）⇏ 正在传输真实音频**。PhoneAudio 只在检测到真实非静音 PCM 时显示“正在接收手机音频”；调试日志中对应 `sink-enabled`、`connection-opened`、`capture-started`、`streaming-start` 等事件。

## 日志、设置与开机自启

### 日志

- 默认目录：`%LOCALAPPDATA%\Linked\logs\`
- 文件名：`linked-YYYYMMDD.jsonl`（JSON Lines，每行一条事件，UTF-8）
- 每条记录包含：`ts`、`seq`、`session`、`level`、`kind`、`message`，以及可选的 `data`。
- 系统区域设置/用户名不同时目录会相应变化；“打开日志”按钮直接打开当前实际日志目录。
- 使用 `--data-dir <dir>` 时，日志在 `<dir>\logs\`。
- 日志会包含蓝牙设备名称、MAC/A2DP 设备标识、音频端点 ID 等信息；请勿把日志当作公开材料随意分享。

常见事件（`kind`）包括：`app-start`、`device-scan`、`default-output`、`output-warning`、`ui-enable`、`sink-enabling`、`sink-enabled`、`open-result`、`connection-opened`、`connection-closed`、`capture-endpoint-found`、`capture-starting`、`capture-started`、`capture-ready`、`capture-stopped`、`capture-gap`、`streaming-start`、`streaming-end`、`engine-stopped`、`ui-auto-reconnect`、`ui-auto-connect`、`ui-hide-to-tray`、`ui-startup`。最新构建会在每次数据回调间隔 ≥ 250 ms 时记录 `capture-gap`（用于区分真正丢音和手机暂停/切歌）。

### 设置

- 默认文件：`%LOCALAPPDATA%\Linked\settings.json`
- 字段：`SelectedDeviceId`（上次选中的 A2DP 设备 ID）、`AutoReconnect`（默认 `true`）、`AutoConnectOnLaunch`（默认 `false`）。
- 设置保存为尽力而为；保存失败不会让应用崩溃。开机自启状态不在 `settings.json` 中，以注册表中的 Run 值是否可读/可写为准。

### 开机自启与还原

- 位置：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名 `PhoneAudio`，类型 REG_SZ，内容为带引号的 `PhoneAudio.exe` 完整路径。
- 作用域：仅当前 Windows 用户；不需要管理员权限，不创建服务或计划任务。
- 行为：应用启动时只读取该值来设置“开机自启”复选框；只有用户在界面上切换复选框时才写入/删除注册表。验证脚本使用隔离的数据目录，不会因为它们启动应用就改动这个启动项。
- 本机当前状态：复选框已开启，Run 值指向 `C:\path\to\PhoneAudio\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe`。移动 exe 后需要重新设置。
- 已备份的原状在 `docs\evidence\startup-backup-20261218-010217\`：`HKCU-Run.reg` 是改动前的整个 Run 键导出（原本没有 `PhoneAudio` 值），`ORIGINAL_RUN_VALUES.txt` 列出当时的值，`rollback-startup.ps1` 可一键删除本项目的 `PhoneAudio` 值并验证缺失。若要整体恢复改动前的 Run 键，可运行 `reg import docs\evidence\startup-backup-20261218-010217\HKCU-Run.reg`；注意这会覆盖之后新加的其他 Run 值，通常优先用回滚脚本。
- 已验证：开关往返、注册表存在/缺失、清理后启动项仍保留、回滚脚本路径。**未实际执行 Windows 注销/重新登录来观察登录时启动**，因此这是登记的机制验证而非登录端到端验证。

## 当前验证结果（如实）

本节只列已经由可复现记录证明的事实；更细的逐项结果见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)，实验记录见 [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)。

### 已经验证

- **最终 PhoneAudio 构建**：干净构建 0 警告/0 错误；深色主题、PhoneAudio 显示名、启动项复选框均已进入 exe。UI 无障碍回归测试通过（`docs\evidence\ui-accessibility-phoneaudio.txt`）。验证 helper 的 launch → doctor → status → refresh → screenshot → snapshot → cleanup 自证在 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`；接收器 StartAsync/OpenAsync/Opened/停止、启动项 Off/On 与清理在 `docs\evidence\final-build-20261218-01\`（`receiverOpened=True`、启动项开关及注册表验证）。
- **最终构建的真实媒体播放确认仍待用户**：以上最终构建测试覆盖了接收器状态和开机自启注册，**没有让真实 iPhone 音频从最终构建播放并由用户确认**。
- **音频桥接（优化版 Linked 构建，音频代码路径与最终构建相同）**：60 秒真实手机播放的 WASAPI 回环验收通过（`docs\evidence\accept-optimized-2-*`）：实际 60.78 秒、峰值 −23.6 dBFS、RMS −36.31 dBFS、削波 0、L/R 相关 0.9954；用户确认听到“连贯正常”，并确认 3 个安静段（15.3–15.6、44.0–46.0、47.2–47.8 秒）来自切歌/暂停/缓冲，对应应用 `capture-gap` 事件 0 个。技术判定 PASS。
- **CPU/内存**：优化版 60 秒验收 12 个样本，单核 CPU 中位 23.2%、最高 32.5%；工作集 `112.15 MB`。优化前旧构建 300 秒基线为单核中位约 76%（61.3%–90.0%）、工作集约 135–138 MB。两段内容/时长不同，属于同机对比而非严格受控实验。
- **较早证据**：旧构建的 60 秒回环录音（60.75 秒，峰值 −0.76 dBFS，RMS −21.99 dBFS，用户确认可听，唯一 0.9 秒静音来自切歌）与 300 秒录音（300.44 秒，23 段安静，用户确认发生切歌/暂停/缓冲）保留在 `docs\evidence\app-proof-1-*`、`listen-1-*`。这些不能替代 30 分钟以上无干扰长测。
- **原生路径对照**：Windows 原生 `AudioPlaybackConnection` 渲染路径在这台机器上只有提示音+数字静音；隐藏采集端点有真实手机 PCM。证据见 `docs\EXPERIMENTS.md`。
- **状态分层与设备范围**：仅枚举已绑定 iPhone（设备发现过滤修复后 `acceptedIphones=1`）；日志/界面区分 StartAsync、OpenAsync、采集启动与真实音频流；`AutoReconnect` 默认开启，`AutoConnectOnLaunch` 默认关闭。
- **连接恢复（部分）**：一次连接关闭后 `OpenAsync` 连续失败（`0x8007001F`），保持应用运行时于 2026-12-18 00:12:14 自动重开成功（`open-result` Success、`connection-opened`、`capture-started`）。
- **开机自启**：当前用户 Run 项登记与开关测试通过；原状备份和回滚脚本已保留。实际注销/重新登录启动未验证。
- **验证技能**：`.dsh\skills\verify-phoneaudio\` 已创建并实际跑通 launch → doctor → drive（device-discovery）→ evidence → cleanup；清理后证据仍在。该技能的 receiver-state 路径也由 `docs\evidence\verify-phoneaudio-receiver-20261218-01\` 和最终构建测试佐证；tray/后台与开机自启已写入功能地图，托盘图标与实际登录步骤仍标注为人工检查。

### 尚未证明 / 待完成

- 最终 PhoneAudio 构建的真实手机播放 + 用户听感确认。
- 30–60 分钟完全不受干扰的连续播放测试。优化版有一次约 17 分钟连续推流观察（00:30:48–00:47:50，用户随后手动停止，日志见 `docs\evidence\session-58010145-linked-20261218.jsonl`），但它没有回环录音，也不是 30–60 分钟；当前仍没有合格的 30 分钟长测结果。
- 端到端延迟、A/V Sync、Bluetooth Profile/Codec 数据。
- 锁屏、切换到已配对 WF-1000XM5 再切回、PC 休眠/唤醒、蓝牙关闭再开、离开范围再回来的完整恢复矩阵。
- 2.4 GHz Wi-Fi 与蓝牙共存；本机 Wi-Fi 当前软件关闭，未测。
- 切换系统默认输出端点时，桥接热切换是否出声；默认输出不是耳机/静音/音量 0 的告警 UI 实测。
- 托盘菜单、双击恢复窗口、退出与隐藏路径的完整正式测试（“隐藏到托盘”已有日志观察；托盘菜单仍为人工验证项）。
- Windows 注销后重新登录的自动启动实测。
- 另一名不看代码的人按本 README 从零复现。
- 剩余产品偏好：是否自动切换 Windows 默认输出设备（需先实验）、音质/延迟/A-V Sync 可接受阈值。

## 已知限制与待验证项

- **这台机器需要桥接才能出声**。如果你的电脑原生路径正常，也可以按 README 直接运行 PhoneAudio，但是否能脱离桥接不在本项目验证范围。
- **必须先配对 iPhone**。PhoneAudio 只接受已绑定的 iPhone；不是“装好就自动接收任何附近的手机”。
- **手机侧输出必须手动选电脑**。PhoneAudio 不能控制 iPhone 的音频输出；每次手机把输出改为其他设备后，通常需要在控制中心重新选择电脑。
- **产物必须保持运行**。关闭到托盘会继续；托盘退出或停止接收即停止。开机自启只负责启动应用，默认不自动开始接收。
- **默认输出设备不会被自动切换**。默认只跟随系统。是否应该自动切到耳机需要实验与用户偏好共同决定；当前未实现自动切换。
- **初始采集启动可能阻塞**。手机空闲时，启动 WASAPI 采集可能等待约 30 秒或失败，随后自动重试；界面可能长时间显示“正在启动采集”。理想的使用顺序是先在手机开始播放、控制中心选电脑，再等待采集就绪。
- **延迟未经测量**。桥接包含 400 ms 缓冲和 100 ms 的 WASAPI 共享模式延迟配置，另有重采样与系统延迟；A/V Sync 可能无法满足看视频唇形同步要求。这是有待测量的关键限制。
- **CPU**：优化版 60 秒推流测量已降到单核中位 23.2 %，但长时高负载、热稳定性和其它内容下的表现仍未测；旧构建曾经达到单核中位约 76 %。
- **自动重连**目前只在一次真实断连后恢复的场景中得到验证；长时间断连、反复断开、不同原因中断仍需测。
- **开机自启**依赖当前用户 Run 启动项和当前 exe 路径；移动程序目录后需要重新勾选；实际注销/重新登录行为未实测。注册表改动前的原状和回滚脚本见 `docs\evidence\startup-backup-20261218-010217\`。
- **打包与权限**：当前为非打包 x64 应用；未签名。PowerShell/防病毒软件可能对生成的 exe 给出警告。没有安装器或卸载器，也不提供自动更新。
- **单实例**：整个 Windows 会话只能运行一个 PhoneAudio。不能用两个数据目录并排运行两份（互斥锁按 Windows 会话生效）。
- **仅在本机实测**：未验证其他 iPhone 型号/iOS 版本、其他蓝牙适配器、其他声卡/耳机、其他系统语言或区域设置。隐藏采集端点名称来自 Windows 蓝牙音频组件，使用本地化名称。
- **NAudio 依赖**：应用使用 MIT 许可的 NAudio 2.2.1 库操作 WASAPI，不是 Windows 原生自带的代码，但它不需要安装驱动。详见 [第三方组件](#第三方组件)。
- **测试覆盖**：最终构建的 UI/接收器/启动项已测试；真实音频与 30 分钟长测未在最终构建上执行。验收脚本、helper 与验证技能均已实际运行，但尚未覆盖恢复矩阵、延迟、A/V Sync 与托盘菜单。
- **Codec 信息**：Windows 的 A2DP Sink API 不直接暴露 codec；本机只确认 Profile 是 A2DP Sink，不承诺 aptX/LDAC。

## 故障排查

| 现象 | 先检查什么 |
| --- | --- |
| 下拉框没有 iPhone | iPhone 是否已与这台电脑配对、蓝牙是否打开、手机是否显示“已连接”。点击 **刷新**。PhoneAudio 只枚举已绑定且存在 A2DP Sink 的 iPhone。 |
| iPhone 控制中心看不到电脑名称 | 先确认 Windows 中 iPhone 处于已配对/连接状态，PhoneAudio 已点击“启用并接收”；电脑蓝牙名在测试机为 `My-PC`。如果仍看不到，尝试在 Windows 设置中断开再重新连接 iPhone，或关闭手机蓝牙再打开。 |
| 一直显示“连接未打开（等待连接）” | 手机蓝牙未连接、距离太远或已关闭。默认开启自动重连，保持 PhoneAudio 运行并把手机恢复连接，界面会再次尝试 OpenAsync。 |
| 状态显示“已打开”，但“媒体流”一直无音频 | 在 iPhone 上开始播放，并在控制中心把输出切到电脑。等待采集启动。确认电脑默认输出是耳机、未静音、音量 > 0。查看日志 `capture-starting`、`capture-started` 与 `streaming-start`。 |
| 连接偶尔失败，错误里出现 `UnknownFailure` 或 `0x8007001F` | 多为手机不在线/蓝牙链路不可用；默认自动重试。把手机带回并恢复连接后应看到 `open-result` Success。持续失败时，重新在 Windows 蓝牙设置中连接 iPhone。 |
| 界面显示橙色的输出警告 | 默认输出不是耳机、被静音或音量为 0。打开 Windows 声音设置或点击警告面板里的“声音设置”按钮调整。PhoneAudio 不自动改系统默认音频端点。 |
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

# UI 无障碍回归检查
pwsh -NoProfile -File .\tests\ui-accessibility.ps1
```

### 验证技能

项目内验证技能位于 [`.dsh/skills/verify-phoneaudio/SKILL.md`](.dsh/skills/verify-phoneaudio/SKILL.md)（功能地图见 [`features/README.md`](.dsh/skills/verify-phoneaudio/features/README.md)）。它提供从空数据目录启动、Doctor 检查、UIA 驱动、证据采集与清理流程；当前自证记录在 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`。该技能覆盖设备发现、接收器状态、真实音频、自动重连与托盘/后台（含开机自启）五条用户路径，其中托盘图标和实际登录步骤明确标注为需要真人的手动检查。后续维护建议使用 `/pstack-maintain-verification-skill`。

## 开发与目录结构

```text
src\Linked\                产品源码（.NET 7 WinForms，x64，NAudio 2.2.1；项目名仍为 Linked）
  Program.cs               单实例、--data-dir、静态日志初始化、异常记录、app-start 状态
  MainForm.cs              深色主题窗口、状态卡片、托盘、自动重连/自动连接/开机自启选项
  ReceiverEngine.cs        连接生命周期、打开/重试、采集守护、输出监视
  BridgeSession.cs         隐藏端点采集 → 缓冲 → 重采样 → 默认输出
  A2dpEndpointLocator.cs   从活动的 WASAPI 会话反查隐藏 A2DP 采集端点
  AudioEndpointInfo.cs     默认媒体端点信息、耳机/静音/音量告警
  DeviceCatalog.cs         枚举已绑定 iPhone 的 A2DP Sink
  AppSettings.cs           settings.json 读写
  StartupRegistration.cs   HKCU Run 开机自启读写
  UiTheme.cs               深色配色与 draw 辅助
  AppLog.cs                JSONL 日志与内存中的最近事件
  app.manifest             非打包、asInvoker、Windows 10/11 支持声明
scripts\                     验收与辅助脚本（linked-ui.ps1、acceptance-audio.ps1）
tools\LoopRec\              验收录制工具（非产品功能）
tools\analyze_loopback.py   WAV 分析（验收用）
docs\                       实验记录、逐项验收、证据、截图
.dsh\skills\verify-phoneaudio\  项目验证技能与功能地图
tests\ui-accessibility.ps1  UI 无障碍/按钮状态回归检查
runs\                       本地运行产物（已 git 忽略；WAV 不提交）
```

### 关键实现约定

- 只有真实非静音 PCM（峰值 > 约 1e-5，持续约 2.5 秒内的最近数据）才把状态显示为“媒体流有音频”。
- 接收状态严格分层：已绑定、A2DP 枚举成功、`StartAsync` 成功、`OpenAsync` 成功、采集端点找到、采集已启动、近 2.5 秒内检测到音频。
- 隐藏采集端点不硬编码；每次连接后从活动渲染端点的 loopback 会话标识反查，并用 `ConnectedToDeviceId` 校验它确实对应所选 A2DP Sink。
- 输出端点跟随 Windows 默认媒体输出；默认端点变化或播放失败时会尝试重新绑定输出（未完成完整实测）。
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

# UI 无障碍/按钮状态检查
pwsh -NoProfile -File .\tests\ui-accessibility.ps1

# PowerShell 语法检查
$tokens=$null; $errors=$null
[System.Management.Automation.Language.Parser]::ParseFile(
  (Resolve-Path .\scripts\acceptance-audio.ps1), [ref]$tokens, [ref]$errors) | Out-Null
if ($errors) { $errors | ForEach-Object { $_.Message } } else { 'PARSE OK' }
```

## 第三方组件

- [NAudio](https://github.com/naudio/NAudio) 2.2.1 — MIT License。用于 WASAPI 采集/渲染与重采样。完整许可证文本见 NuGet 包或上游仓库；本项目不修改 NAudio。
- .NET 7 / Windows Forms — Microsoft .NET Foundation 开源运行时/框架。

## 相关文档

- [docs/EXPERIMENTS.md](docs/EXPERIMENTS.md)：为什么走桥接、WASAPI 证据、CPU 诊断与优化结果、设计决策。
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)：逐项 PASS/FAIL/PENDING 结果与证据。
- [docs/evidence/](docs/evidence/)：已提交的分析摘要、关键日志切片、启动项备份与验证产物。
- [tools/README.md](tools/README.md)：验收工具用法。
- [.dsh/skills/verify-phoneaudio/SKILL.md](.dsh/skills/verify-phoneaudio/SKILL.md)：验证技能。

## 还原与卸载

本项目没有修改系统默认音频端点、没有安装驱动、没有创建服务。它写入的持久状态：

1. 日志与设置：`%LOCALAPPDATA%\Linked`（或 `--data-dir` 指定的目录）。
2. 仅当勾选“开机自启”时：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `PhoneAudio` 值。本机当前已勾选。改动前原状备份在 `docs\evidence\startup-backup-20261218-010217\`，可用其中的 `rollback-startup.ps1` 删除该值。

完全移除：先退出 PhoneAudio；取消“开机自启”或运行上述回滚脚本；删除程序目录以及 `%LOCALAPPDATA%\Linked`。以上只涉及本工具自己的文件和这个可选 Run 值，不涉及系统音频设置。
