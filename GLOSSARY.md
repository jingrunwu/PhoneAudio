# Glossary

PhoneAudio 代码与文档中的术语。当前状态见 [docs/STATUS.md](docs/STATUS.md)。

**A2DP Sink** — Windows 作为蓝牙音频接收端的角色。iPhone 是 A2DP Source，经 Bluetooth Classic 把媒体音频（AAC 编码）送到电脑；PhoneAudio 通过 `AudioPlaybackConnection` 启用并打开接收会话。

**隐藏采集端点** — Windows 蓝牙音频组件暴露的采集端点（本机名为“麦克风 (iPhone A2DP SNK)”，本地化名称）。iPhone 媒体 PCM 到达这里，但不会自动渲染到默认输出；PhoneAudio 从这里采集并桥接播放。端点不硬编码，每次连接后从活动 WASAPI 会话反查。

**桥接（BridgeSession）** — 隐藏端点采集 → rebuffer 门 → 时钟漂移校正 → WDL 重采样 → `WasapiOut` 输出到 Windows 默认媒体端点的链路。出声依赖 PhoneAudio 保持运行。

**rebuffer 门** — 缓冲控制：欠载、暂停恢复、切歌后先重新蓄水到目标水位再出声，释放/欠载尾部 5 ms 淡入淡出防爆音，积压过高时修剪。听感三档（低延迟 60 / 均衡 120 / 更稳定 160 ms）就是它的目标水位。

**时钟漂移校正** — 用缓冲水位反馈微调消费速率（上限 ±0.1%，死区内直通），抵消手机与电脑时钟的微小差异，防止水位长期漂移导致欠载或积压。

**双声 / 原生监听** — Windows「监听此设备」开启时，原生路径与桥接同时出声形成回声。`NativeA2dpSessionGuard` 在桥接启动前关闭监听并静音原生会话、周期复查，且不自动恢复。

**AMS（Apple Media Service）** — iPhone 通过 BLE 暴露的媒体服务：播放信息（歌名/艺人/专辑/时长/进度/状态）与 Remote Command（播放/暂停/切歌/skip 等）。正规征集广播（AD type `0x15`）被 Windows 禁止，PhoneAudio 以 BLE 中央身份直连已配对 iPhone 读取。AMS 不提供封面图，也没有绝对 seek 命令。

**闭环差值 seek** — AMS 只有无参数的 SkipForward/SkipBackward，跳距由播放器决定。拖动进度时反复发 skip 并回读真实位置、学习跳距，逼近目标；播放器忽略 skip（如网易云）时自动降级为只读进度条。

**联网封面** — 可选功能（默认开）：曲目元数据齐全且稳定后，用艺人/专辑/歌名查询 iTunes Search API，按打分防错图（宁占位不错图），图片缓存在 `%LOCALAPPDATA%\Linked\artwork\`。

**ReceiverStatus** — 接收状态的唯一权威描述：状态判定、用户文案、主按钮、告警、输出警告、托盘摘要与无障碍文本都由它决定，调用方不自行解释引擎事实。

**ReceiverState** — 接收生命周期的固定位置（扫描、无设备、空闲、启动中、连接中、已连接/准备中、等待音频、接收中、重连中、错误、已停止、停止中等）。显示样式由状态驱动，不从本地化文案反推。注意分层：已配对 ⇏ 已启用（StartAsync）⇏ 已打开（OpenAsync）⇏ 正在传输真实音频。

**ReceiverFailure** — 接收无法扫描、启动或保持运行的类型化原因（kind + 原始诊断细节）。用户文案由 kind 派生，原始细节只进诊断与日志。

**Phone source（来源手机）** — 被选为媒体音频来源的已配对 iPhone。接收空闲、连接中或接收中时都可存在；PhoneAudio 只接受已配对的 iPhone。

**Output warning（输出警告）** — 关于电脑当前默认播放设备的非错误告警，如设备缺失、被静音、音量接近 0。与接收失败分开显示。

**听感档位** — 低延迟 / 均衡 / 更稳定三档，只调整本机 rebuffer 目标水位，不改变蓝牙编码（AAC 上限）。

**PENDING / PARTIAL** — 验收标记：PENDING 未测，PARTIAL 部分场景有证据。代码已实现不等于已验证，见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)。
