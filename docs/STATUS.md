# PhoneAudio 当前状态与阅读路径

> 更新：2026-12-27 中午（Asia/Shanghai），整合 12-26 深夜至 12-27 中午全部改动（新前端定版、图标、AMS 真接、双声修复、延迟/缓冲优化、电平曲线、联网封面与召回修复、拖动进度 seek 验证）。文末三段凌晨/中午追加为过程记录，与本页正文冲突时以正文为准。历史验收记录见 [ACCEPTANCE.md](ACCEPTANCE.md)；本文档是阅读入口，不替代证据或验收结论。

## 一句话

PhoneAudio 是一个 Windows 11 上的单用户 A2DP 接收端：从已绑定的 iPhone 接收媒体声音，经本机桥接送到 Windows 默认输出设备。它不控制 iPhone 的音频输出，不协商蓝牙编码，也不支持 AirPlay。当前工作树（2026-12-27 中午）为定版两页 Web 前端（接收/设置）+ 蓝 2 新图标；AMS 已真机接通（歌名/艺人/专辑/时长/进度真数据，播放/暂停实测，上一首/下一首已启用未实测切歌），封面由可选联网查图补齐（召回修复已部署、用户确认封面准确），拖动进度 seek 已实现闭环差值方案并真机验证网易云忽略 skip、自动降级只读。音频链路已做 rebuffer + 时钟漂移校正，低延迟档 60 ms。尚未完成 30–60 分钟长测、上一首/下一首实测切歌、其他播放器 seek 精度和完整的输出热切换验收（见“仍未完成”）。

## 现在（2026-12-27 中午）

- **前端定版（12-26 深夜重做 + 12-27 凌晨多轮微调，均实机验证）**：左侧栏品牌图标 + `PhoneAudio` 一行（Phone 黑/白字 + Audio 海蓝 `#0066ff`，品牌整体左移，副标题已删）+ 接收/设置两页，详情页已删；点切换不下滑、两页一屏。浅色白卡浅灰底海蓝，深色纯黑底海蓝；思源黑体 + Consolas 数字。删无意义小字：只显示功能/状态/值，说明藏 hover tooltip（如刷新、听感档位、开关说明）；状态只留“未找到已配对手机”。
  - 接收页右上角合并胶囊（继续/启用接收｜停止｜刷新，宿主 `action:start` 只启动、`action:stop` 只停止，不再共用 toggle）；来源 + 状态在左，“正在接收”为蓝底胶囊 + 呼吸点（`prefers-reduced-motion` 时不呼吸）。
  - 播放卡横向：封面在左，歌名/艺人/进度条/电平曲线在右；上一首小圆 + 播放/暂停大胶囊 + 下一首小圆。进度本地插值推进、总时长显示，未知时长 `--:--`；可拖动 seek（见下，网易云下自动只读）。
  - 输出设备在接收页：默认当前设备卡，点展开单列列表（限高可滑），选中切换系统默认输出并自动收起，Esc 收起。设置页只剩来源手机、听感三档（低延迟/均衡/更稳定）、自动开关（断线自动重连、启动时自动连接、开机自启）与“联网获取封面”开关（默认开）；来源手机与听感间距 78px→28px。脚本内嵌 `Web/index.html`（系统拒写 `.js`），旧 `Web/app.js` 仍在但不再引用。
- **图标**：蓝 2 桥拱 + 水波，海蓝 `#0066ff` 系，透明底、四角白边/圆角边框整圈清理；`Assets\PhoneAudio.ico`（9 帧 16–256）、`PhoneAudioAttention.ico`（新图标 + 琥珀感叹角标）、Release 副本、桌面快捷方式、exe 嵌入/托盘/标题栏/任务栏/应用内品牌全部更换。Windows 图标缓存可能延迟刷新（Explorer 重启/注销后刷新，未擅自重启，刷新结果未验证）。
- **AMS 真接（BLE 中央直连已配对 iPhone）**：歌名/艺人/专辑/时长/进度/播放状态真数据进前端，进度按 playbackRate 本地插值；连接后经 EntityAttribute 主动读一遍属性（AMS 订阅不回放当前值）。播放/暂停实测通过；上一首/下一首按钮已启用、未实测切歌（避免打断听歌）。网易云标题字段会轮换歌词/制作信息行、艺人字段也会轮换变体，不是稳定歌名/艺人。
- **双声修复**：根因为 Windows「监听此设备」开启使原生路径与桥接同时出声。`NativeA2dpSessionGuard` 桥接启动时关闭监听并静音原生会话、周期复查，不自动恢复；停止→继续恢复接收且不双声已实测，用户耳确认单声（见 README）。
- **音质与延迟**：A2DP 编码为 AAC 上限、无损不可能，用户已接受，不再追无损。链路：采集 20 ms 分块 → rebuffer 门（欠载/暂停/切歌后重新蓄水）→ 时钟漂移校正 ±0.1% → WDL 重采样 → WasapiOut 50 ms。低延迟档 60 ms（均衡 120、更稳定 160，手动 40–240，40 ms 档未实测）；60 ms 档连续播放零欠载实测。总延迟约 260–360 ms 为估算、未实测（蓝牙编码/传输占大头）。
- **电平曲线**：时间戳采样 + `requestAnimationFrame` 插值连续滚动（原约 5 fps 跳格）；显示映射 sqrt（安静段抬升、aria 保留真实线性电平）+ 尖峰平滑包络（快攻慢释）+ 空间平滑（[1,2,3,2,1] 两遍）+ 二次贝塞尔描边，均为显示层平滑、不改宿主真实电平。
- **联网封面**：AMS/ANCS 不给封面。设置开关“联网获取封面”默认开；门控（艺人+专辑+歌名+时长齐全且稳定 >1.2 s）、iTunes 查图、艺人+专辑双匹配打分（阈值 75，错艺人/错专辑拒绝）、简繁归一、600×600、魔数校验、按艺人首段+专辑缓存到 `%LOCALAPPDATA%\Linked\artwork\`、未命中 15 分钟不重试，查不到保留蓝色音符占位、宁可占位不显示错图。召回修复已部署：三段扩宽搜索（song CN/TW/US → album 实体 CN/TW/IT/JP/HK/US → 艺人+真实标题段），用户确认封面准确。
- **拖动进度 seek**：AMS 无绝对 seek（RemoteCommand 只有 0–13，SkipForward=9/SkipBackward=10 无参数、跳距由播放器决定）。已实现闭环差值 seek（反复 skip + 回读位置学习跳距，精度上限为跳距一半）；真机验证网易云广告 9/10 却忽略（四次拖动 jump 均为 0 s），检测后进度条自动恢复只读、tooltip 提示“当前播放器不支持拖动调整进度”；换响应 skip 的 App 自动可用（其落点精度未验证）。
- **构建/测试**：Release 0 警告 0 错误；单元测试 120/120（`runs/seek-20261227/test2.log`、`build3.log`）。备份为各 `*.bak-before-*-20261227` / `Web/*-backup-before-*-20261227.*` 文件；过程日志在 `runs/audio-opt-20261227/`、`runs/curve-artwork-20261227/`、`runs/artwork-recall-20261227/`、`runs/seek-20261227/`。未提交 git（工作树多路并行改动中）。

## 此前现场（2026-12-26 整理时，已被 12-27 实机结果 supersede，保留作历史）

- ~~应用没有运行（2026-12-26 14:16）~~：2026-12-27 中午同步时 `PhoneAudio` 正在运行（有窗口）。
- ~~2026-12-25“现在听不到”未闭环~~：12-27 凌晨配对放歌已真实出声并完成双声修复、AMS、封面与 seek 验证，该现场已闭环；当时诊断（手机音源未到达 PC、非 PC 静音）保留在 git 历史与旧日志中。
- 用户当前 `settings.json`：`AudioQuality=low`、`BufferMs=60`、`AutoReconnect=true`、`AutoConnectOnLaunch=true`、`ThemePreference=light`；应用启动日志对应 `prefillTargetMs=60`。此文件位于 `%LOCALAPPDATA%\Linked\`，不在仓库内。
- 此前在应用内通过“输出设备”列表**切换系统默认输出从未实际执行**（按用户要求不切换）；独立 `OutputProbe` 只对当前默认值做过同值写入验证（Console/Multimedia 均返回 `0x00000000`）。
- 当前源码在本地 `main`；本次整理提交见 `git log`。仓库没有配置远端。

## 最短阅读路径（约 20–30 分钟）

1. **先看现状与边界**：本页；然后 [README.md](../README.md) 的“能做什么、不做什么”“当前验证结果”“已知限制”“故障排查”。README 描述产品用途、体验和已知问题。
2. **看完成度与证据**：[ACCEPTANCE.md](ACCEPTANCE.md)。第 1–8 节是 0.1.0.0 构建的历史验收；第 7 节列出未完成项；文末附录是 2026-12-20 工作树新增控件、2026-12-27 凌晨新前端/图标与 2026-12-27 中午全量同步的验证状态（PARTIAL/PENDING 不等于 PASS；后附录 supersede 先附录的 PENDING 项）。
3. **对齐术语**：[GLOSSARY.md](../GLOSSARY.md)：ReceiverStatus、ReceiverState、ReceiverFailure、Phone source、Output warning。
4. **跑一次小型验证**：[tests/Unit/README.md](../tests/Unit/README.md)（120 个单元测试，不需要 iPhone）；测试说明见 [tests/Integration/README.md](../tests/Integration/README.md) 与 [tests/acceptance-log-window.ps1](../tests/acceptance-log-window.ps1)。
5. **读主链路代码**：`Program.cs` → `MainForm.cs` → `ReceiverEngine.cs` → `BridgeSession.cs` → `ReceiverStatus.cs` / `ViewModelBuilder.cs` / `ViewState.cs` → `Web/`（见下节）。
6. **按需看证据**：真实设备验收、隔离 WebView2 验证、构建与测试日志在 [docs/evidence/](evidence/) 和 `.dsh\runs\`（后者位于本机忽略目录，不在 git 中）。

## 代码怎么读

| 先读 | 文件 | 作用 |
| --- | --- | --- |
| 1 | [Program.cs](../src/Linked/Program.cs) | 进程入口：单实例、加载设置、启动引擎与窗口 |
| 2 | [MainForm.cs](../src/Linked/MainForm.cs) | WinForms 宿主：WebView2 创建、消息协议、托盘、主题、设置与 `UpdateUi` |
| 3 | [ReceiverEngine.cs](../src/Linked/ReceiverEngine.cs) | 连接、绑定、重连与状态快照；`--data-dir` 和启动选项 |
| 4 | [BridgeSession.cs](../src/Linked/BridgeSession.cs) | 采集 → 预填充门 → 重采样 → WASAPI 默认输出；输出变化跟随 |
| 5 | [A2dpEndpointLocator.cs](../src/Linked/A2dpEndpointLocator.cs)、[AudioEndpointInfo.cs](../src/Linked/AudioEndpointInfo.cs) | 查找 iPhone A2DP 采集端点、读取系统默认输出 |
| 6 | [ReceiverStatus.cs](../src/Linked/ReceiverStatus.cs)、[ReceiverFailure.cs](../src/Linked/ReceiverFailure.cs) | 状态优先级、按钮/错误文案、托盘摘要；画面不能绕过这些规则 |
| 7 | [ViewModelBuilder.cs](../src/Linked/ViewModelBuilder.cs)、[ViewState.cs](../src/Linked/ViewState.cs) | 把引擎快照与设置拼成 `ViewState` JSON；所有可见文案由宿主生成 |
| 8 | [Web/index.html](../src/Linked/Web/index.html)（内嵌脚本）、[styles.css](../src/Linked/Web/styles.css) | WebView2 壳：两页渲染 view 与发送用户动作/设置消息；旧 `app.js` 不再引用 |
| 9 | [AudioProfile.cs](../src/Linked/AudioProfile.cs)、[AppSettings.cs](../src/Linked/AppSettings.cs)、[OutputEndpointCatalog.cs](../src/Linked/OutputEndpointCatalog.cs) | 缓冲/质量档位与归一化（低延迟 60/均衡 120/更稳定 160，手动 40–240）、设置持久化（含 `OnlineArtwork`）、活动输出枚举与默认输出切换 |
| 10 | [AmsClient.cs](../src/Linked/AmsClient.cs)、[SeekPlanner.cs](../src/Linked/SeekPlanner.cs) | AMS BLE 直连：播放信息/播放暂停/切歌、属性主动读、闭环差值 seek 与不支持降级 |
| 11 | [AudioBuffering.cs](../src/Linked/AudioBuffering.cs)、[NativeA2dpSessionGuard.cs](../src/Linked/NativeA2dpSessionGuard.cs) | rebuffer 门 + 时钟漂移校正 ±0.1%；关闭 Windows「监听此设备」防双声 |
| 12 | [ArtworkLookup.cs](../src/Linked/ArtworkLookup.cs)、[SimplifiedTraditional.cs](../src/Linked/SimplifiedTraditional.cs) | 联网封面：门控/打分/简繁归一/三段召回/缓存；OpenCC 简繁字表 |
| 13 | [tests/Unit/](../tests/Unit/)、[tests/Integration/](../tests/Integration/) | 纯状态/设置/视图测试；真实端点集成测试（需硬件与运行中的实例） |

辅助入口：[scripts/linked-ui.ps1](../scripts/linked-ui.ps1)（隔离启动、UIA、doctor、证据与清理）、[scripts/acceptance-audio.ps1](../scripts/acceptance-audio.ps1)（60 秒真实音频验收）、[.dsh/skills/verify-phoneaudio/SKILL.md](../.dsh/skills/verify-phoneaudio/SKILL.md)（验证与五条用户路径地图）。

## 验证现状

- **已通过（2026-12-27 中午）**：Release 构建 0 警告/0 错误；单元测试 120/120（状态/设置/视图、AudioBuffering、ArtworkMatcher、SeekPlanner）。2026-12-20 的隔离 WebView2 记录是旧前端证据，不覆盖定版前端。
- **实机验证（12-26 深夜至 12-27 中午）**：两页一屏与定版布局（顶栏合并胶囊、呼吸点、横向播放卡、大小按钮）、输出展开/选中收起/Esc、tooltip、真实电平曲线（rAF + sqrt + 平滑）、新图标全位置更换、双声修复与继续/停止、AMS 真数据与播放/暂停、60 ms 低延迟零欠载与暂停恢复蓄水、联网封面（用户确认准确）、seek 闭环实现与网易云忽略 skip 的降级。证据为当晚/中午实机操作与 `runs/*-20261227/` 日志；深色与 tooltip 浮层未留截图。
- **部分验证**：输出列表只列出**活动的** Render 端点；听感档位只改变本机缓冲、不改变 A2DP 编码（AAC 上限）；封面命中率随曲目元数据完整度而定；seek 精度上限为播放器跳距一半。
- **未验证**：30–60 分钟长测；上一首/下一首实测切歌；响应 skip 的其他播放器 seek 落点；40 ms 手动档；总延迟绝对值与 A/V Sync；输出长列表多设备滚动、切换后桥接热切换出声与还原；深色/tooltip 截图、图标缓存刷新；锁屏/休眠/蓝牙关开恢复矩阵；AMS 地址轮换后重连；实际注销/重登录自启；托盘完整人工路径；独立键盘与读屏路径。此列表与 [ACCEPTANCE.md](ACCEPTANCE.md) 中午附录一致。

## 仍未完成

- 干净 30–60 分钟音频验收（回环录音 + 用户听感）、验收矩阵、真实输出热切换与最终听感确认。
- 上一首/下一首实测切歌（避免打断听歌而暂缓）；响应 skip 的其他播放器 App 上 seek 实际落点精度；AMS BLE 地址轮换后的自动重连。
- 锁屏、PC 休眠/唤醒、蓝牙关开、离开范围再回来的恢复矩阵；实际注销/重登录自启；托盘完整人工路径。
- AirPlay 接收不在当前范围；只支持 Windows 的 A2DP Sink 路径。自动切换 Windows 默认输出仍未实现（手动选择已实现）。

## 常用命令

```powershell
dotnet build .\src\Linked\Linked.csproj -c Release --nologo
dotnet test .\tests\Unit\ReceiverStatus.UnitTests.csproj -c Release -o .dsh\runs\receiver-status-tests -a x64
# 前端脚本内嵌 Web/index.html；旧 app.js 不再引用，勿用 node --check app.js 当新版证据
pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch
pwsh -NoProfile -File .\tests\acceptance-log-window.ps1
```

`linked-ui.ps1 launch` 会等待窗口并隔离数据目录；运行前必须没有其他 `PhoneAudio`/`Linked` 进程。`acceptance-log-window.ps1` 需要一个运行中的实例，只采样 PID，不启动/停止应用。

## 文档整理说明

- 旧 WinForms 界面的 UIA 脚本与证据（`tests/ui-accessibility.ps1`、`ui-accessibility-*`、旧最终界面截图）已从当前工作树删除；历史可在 git 中查看。README、ACCEPTANCE、EXPERIMENTS 与验证技能中的失效引用已同步清理或标明历史。
- `docs/evidence/` 中随本次整理提交的是被文档引用的证据；`.dsh\runs\` 下的构建/测试/界面验证记录是本机忽略目录，不作为已提交证据。
- 若发现文档与现场冲突，以当前日志、`settings.json` 和代码为准，并在提交前更新本页或 [ACCEPTANCE.md](ACCEPTANCE.md) 的附录。

## 2026-12-27 凌晨追加：音频延迟/缓冲 + 进度条

- **Rebuffer 门**（新增 `src/Linked/AudioBuffering.cs`，`BridgeSession` 链路：采集抖动缓冲 → rebuffer 门 → 漂移校正 → 既有 WDL 重采样 → WasapiOut）：欠载/暂停恢复/切歌后重新蓄水再出声，不再硬补静音；首次欠载蓄至目标 50%（最低 30 ms），短时重复欠载蓄满目标，长 hold >0.8 s（暂停/切歌）清陈旧残留并蓄满；释放/欠载尾部 5 ms 升余弦淡入淡出防爆音；积压超 max(600 ms, 目标+400 ms) 修剪至目标+60 ms，不再涨满 1200 ms 后 overflow 丢样本。日志：`bridge-prefill` / `bridge-underrun` / `bridge-trim` / 每 30 s `bridge-stats`。
- **时钟漂移校正**：缓冲水位 EMA（3 s）反馈微调消费速率，死区 ±8 ms 内 ratio=1 直通，上限 ±0.1%（1000 ppm）、斜率上限 200 ppm/s，32-tap Hann 窗 sinc 插值；不改蓝牙编码/采集格式/下游重采样路径，音质路径不变（AAC 与封面按用户要求未动）。
- **延迟下探**：WasapiOut latency 100→50 ms；WasapiCapture 延迟默认约 100→20 ms（关键：默认 100 ms 采集突发使水位锯齿摆动 >100 ms，低缓冲必在波谷欠载；改 20 ms 后回调约 10 ms/次小块交付）；低延迟档 80→60 ms，手动下限 60→40 ms（40 ms 档未实测，低档预设保守定 60 ms；用户设置已由 80 迁移至 60 ms，备份 `runs/audio-opt-20261227/settings-before.json`）。
- **实机**：60 ms 档连续播放约 30 s 零欠载（01:58，smoothed 约 93 ms 回落中）；暂停 32 s 后恢复重新蓄水 60 ms 出声；02:02 重启后 smoothed 约 70 ms、drift +21 ppm、零欠载；自然切歌过渡正常。02:00 前后曾有 4 次短 rebuffer（各约 40 ms，疑似拖动进度/蓝牙抖动），门按设计蓄水恢复。未验证：40 ms 档、30–60 分钟长测、真实听感主观确认、蓝牙总延迟绝对值、输出切换下新链路、锁屏/休眠恢复。
- **进度条/总时长修复**：根因是 AMS 订阅不回放当前值（iOS 只在属性变化时通知），重连后 artist/duration 一直为空/0，前端进度恒 0、右侧显示 0:00。`AmsClient` 连接后经 EntityAttribute（`C6B2F38C-…`）主动读一遍 Player/Track 属性（日志 `ams-attribute-read`），elapsed 按 playbackRate 在 Snapshot 内插值；前端进度本地 500 ms 插值推进、跳变时 rebase，未知总时长显示 `--:--`。实机验证：重启后即显示 3:23/3:38 与艺人/专辑，播放后自然切歌 0:03→0:15/4:45 正常走动。
- **前端小调整**：播放卡/按钮下移约 20–40 px（`Web/styles.css` 末尾追加规则，截图验证）；用户随后说居中先不管、目前可以，先这样——不再继续居中调整。
- **后续优化（用户反馈）**：下方电平曲线图很卡——已于同日稍后优化（时间戳采样 + rAF 插值），见文末「电平曲线流畅度 + 联网封面」追加；拖动进度 seek 记为最后待办、未实现。
- **构建/测试**：Release 0 警告 0 错误；单元测试 97/97（新增 `tests/Unit/AudioBufferingTests.cs`）。部署共重启应用 3 次、每次短暂中断播放；未重启 Explorer；未提交 git（工作树多路并行改动中）。备份：`BridgeSession.cs.bak-before-audioopt-20261227`、`AudioProfile.cs.bak-before-audioopt-20261227`、`AmsClient.cs.bak-before-progress-20261227`、`Web/styles-backup-before-centernudge-20261227.css`、`Web/index-backup-before-progress-20261227.html`；日志在 `runs/audio-opt-20261227/`。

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

## 2026-12-27 中午同步追加：定版前端 / 曲线平滑 / 封面召回 / AAC 决定

- 本段与正文“现在（2026-12-27 中午）”为同一次全量同步；此前凌晨追加中“seek 待办/未实现”“封面查不到”等过程状态已被中午 seek 追加与本段 supersede，保留原文作过程记录。
- **定版前端细节**（代码核对 `Web/index.html` + `Web/styles.css`）：顶栏合并胶囊（继续｜停止｜刷新）、“正在接收”蓝底胶囊 + 1.6 s 呼吸点、横向播放卡（封面 148 px 在左、歌名/进度/曲线在右）、上一首/下一首 58 px 小圆 + 播放/暂停大胶囊（min-width 196 px）、品牌图标+名字一行左移、播放卡/按钮下移居中微调后用户确认“先这样”。
- **电平曲线平滑**（凌晨 rAF 修复之后继续）：sqrt 显示映射（安静段可见、峰值封顶 1、静音 0.02 地板，aria 保留真实线性值）；样本包络平滑（攻击 k=0.62、释放 k=0.42）；显示点 [1,2,3,2,1] 空间平滑两遍；二次贝塞尔过中点描边。均为显示层，不改宿主电平与音频链路。备份 `Web/index-backup-before-sqrt-20261227.html`、`index-backup-before-smooth-peaks-20261227.html`。
- **封面召回修复已部署**：原 CN/TW/US song 搜索漏掉意大利专辑/单曲发行等；改为三段扩宽（song 艺人+专辑 CN/TW/US → album 实体 CN/TW/IT/JP/HK/US → song 艺人+真实标题段 CN/TW/US/JP），首个自信匹配即停，album 实体门槛 70（满分 80）+ 精确性规则，song 门槛 75；最佳被拒候选也记日志。测试 110/110（`runs/artwork-recall-20261227/test.log`），用户确认封面准确。
- **AAC 决定**：A2DP 编码 AAC 为上限、无损不可能，用户接受；后续优化只做延迟/缓冲，不追无损。总延迟约 260–360 ms 为估算（蓝牙 + 60 ms 缓冲 + 50 ms WasapiOut + 采集/重采样），未实测，不作验收结论。
