# PhoneAudio 当前状态

> 更新：2026-12-27 中午（Asia/Shanghai）。本文是阅读入口，记录当前现场与未完成项；逐项验收结论以 [ACCEPTANCE.md](ACCEPTANCE.md) 为准，路线实验与决策见 [EXPERIMENTS.md](EXPERIMENTS.md)，产品说明见 [README.md](../README.md)。

## 一句话

PhoneAudio 是 Windows 上的单用户 A2DP 接收端：从已配对 iPhone 接收媒体声音，经本机桥接送到 Windows 默认输出；播放信息与播放控制走 AMS（BLE 直连），封面由可选联网查图补齐。它不控制 iPhone 的音频输出选择，不协商蓝牙编码（AAC 上限），不支持 AirPlay。当前版本已在真机上日常可用；30–60 分钟长测与若干恢复场景仍未验证。

## 现在（2026-12-27 中午）

- **前端定版**：左侧栏品牌图标 + `PhoneAudio`（Phone 黑/白 + Audio 海蓝 `#0066ff`），接收/设置两页点切换、一屏显示，详情页已删，无长滚动。浅色白卡浅灰底，深色纯黑底；思源黑体 / Noto Sans SC + Consolas 数字；删无意义小字，说明藏 hover tooltip。
  - 接收页：顶部合并胶囊（左：来源手机 + 状态，“正在接收”为蓝底呼吸点；右：继续｜停止｜刷新，继续与停止为独立按钮、状态互斥）；横向播放卡（左封面，右歌名/艺人/进度条/时间/电平曲线）；上一首小圆 + 播放/暂停大蓝胶囊 + 下一首小圆；输出设备在底部点展开单列可滑列表，选中自动收起、Esc 收起。
  - 设置页：来源手机、听感三档（低延迟 60 ms / 均衡 120 ms / 更稳定 160 ms）、自动开关（断线重连、启动自动连接、开机自启）、联网获取封面开关（默认开，tooltip 说明）。输出选择不在设置页重复。
  - 脚本内嵌 `Web/index.html`，旧 `Web/app.js` 不再引用。
- **图标**：蓝 2 桥拱 + 三道水波，透明底、四角清理；桌面快捷方式、标题栏、任务栏、托盘、exe 嵌入、应用内品牌、注意状态琥珀角标版全部更换。Windows 图标缓存可能延迟刷新（注销/重启 Explorer 后更新，未擅自重启，PENDING）。
- **AMS 真机接通**：BLE 中央直连已配对 iPhone 读 Apple Media Service；真实歌名/艺人/专辑/时长/进度（本地插值）进前端，连接后主动读属性修复进度/总时长，未知时长 `--:--`。播放/暂停实测通过；上一首（命令 4）/下一首（命令 3）已启用、实测切歌 PENDING（避免打断听歌）。正规征集广播 `0x15` 被 Windows 禁、AVRCP 不通，直连方案实测成立。封面 AMS/ANCS 均不提供。
- **双声已修**：根因是 Windows「监听此设备」开启，原生路径与桥接同时出声。`NativeA2dpSessionGuard` 在桥接启动前关监听、静音原生会话、周期复查，不自动恢复；停止→继续恢复接收不双声已实测。亲耳单声的最终确认以用户听感为准。
- **音频与延迟**：AAC 上限已接受（约 256 kbps 量级，无损不可能，iPhone A2DP 无 aptX/LDAC）。采集 44.1 kHz float、20 ms 分块；rebuffer 门在欠载/暂停/切歌后重新蓄水（5 ms 淡入淡出）；漂移校正水位反馈、上限 ±0.1%、死区直通；`WasapiOut` 50 ms；低延迟档 60 ms（手动下限 40 ms，PENDING 未实测），60 ms 档约 30 s 零欠载实测。总延迟约 260–360 ms 为估算、非实测。
- **电平曲线**：rAF 逐帧插值滚动（原约 5 fps 跳格已修），sqrt 映射让安静段有起伏，包络 + 空间平滑 + 贝塞尔防尖峰闪；用户确认基本流畅。宿主 200 ms 推样本是细节瓶颈，可提至 50–100 ms 小消息，尚未做。
- **联网封面**：iTunes Search API 免 key；门控（艺人+专辑+歌名+时长齐全且稳定 >1.2 s）、打分防错图（宁占位不错图）、简繁折叠、600×600、缓存 `%LOCALAPPDATA%\Linked\artwork\`；召回修复已部署（多区 CN/TW/IT/JP/HK/US、专辑实体搜索、单曲兜底），用户确认封面准确。
- **拖动 seek**：AMS 无绝对 seek，只有无参数 SkipForward(9)/SkipBackward(10)。闭环差值 seek 已就位；网易云广告 skip 却不执行（真机多次拖动位置不变），自动降级只读、手柄消失、tooltip 说明；换响应 skip 的 App 自动可用，其精度 PENDING。
- **构建/测试**：Release 0 警告、0 错误；单元测试 120/120。数据目录 `%LOCALAPPDATA%\Linked`，日志 `linked-YYYYMMDD.jsonl`；`tools/AmsSpike` 探针保留（非产品功能）。
- **历史现场已闭环**：2026-12-25“现在听不到”已于 12-27 配对放歌闭环（真实出声 + 双声修复 + AMS/封面/seek 验证）；旧边界“不控制 iPhone 播放”、AMS 后端待验证等说法均已过时，以本文为准。

## 验证现状

- **已通过**：Release 构建与 120 项单元测试；真机出声与桥接回环证据（60 s / 300 s，见 EXPERIMENTS）；定版前端、输出展开/收起、tooltip、真实电平曲线、新图标全位置、双声修复与继续/停止、AMS 真数据与播放/暂停、60 ms 低延迟零欠载与暂停恢复蓄水、联网封面与召回、seek 实现与网易云降级。证据为实机操作、应用日志与 `docs/evidence/` 中已提交的摘要；过程日志与备份在本机 `runs/` 等 git 忽略目录，不在仓库内。
- **PARTIAL**：深色主题与 tooltip 浮层（实机所见、无截图留档）；总延迟估算（未实测）；封面命中率随元数据完整度而定；seek 精度上限为播放器跳距一半。
- **PENDING**：30–60 分钟长测；上一首/下一首实测切歌；其他播放器 seek 精度；40 ms 档；总延迟绝对值与 A/V Sync；锁屏/休眠唤醒/蓝牙关开/离开范围恢复矩阵与 AMS 地址轮换重连；输出长列表多设备与热切换出声；图标缓存刷新；托盘完整人工路径；注销/重登录自启；独立键盘与读屏路径；另一人按 README 复现。

## 仍未完成（下一步候选）

1. 干净的 30–60 分钟长测（回环录音 + 用户听感），不要用短时播放替代。
2. 上一首/下一首实测切歌；找一个响应 skip 的播放器验证 seek 落点精度。
3. 恢复矩阵：锁屏、休眠/唤醒、蓝牙关开、离开范围再回来、AMS 地址轮换。
4. 输出热切换与长列表、深色/tooltip 截图、图标缓存刷新、托盘与登录自启的人工验证。
5. 可选优化：电平样本推送从 200 ms 提至 50–100 ms 小消息。

自动切换 Windows 默认输出仍未实现（手动选择已实现）；AirPlay 不在范围内。

## 阅读路径（约 20 分钟）

1. 本页 + [README.md](../README.md) 的功能、限制、故障排查。
2. [ACCEPTANCE.md](ACCEPTANCE.md)：逐项 PASS / PARTIAL / PENDING。
3. [EXPERIMENTS.md](EXPERIMENTS.md)：为什么桥接、AMS 路线、双声与延迟决策。
4. [GLOSSARY.md](../GLOSSARY.md)：术语。
5. 代码主链路：`Program.cs` → `MainForm.cs` → `ReceiverEngine.cs` → `BridgeSession.cs` → `ReceiverStatus.cs` / `ViewModelBuilder.cs` → `Web/index.html`；AMS 看 `AmsClient.cs` + `SeekPlanner.cs`，缓冲看 `AudioBuffering.cs`，封面看 `ArtworkLookup.cs`，双声看 `NativeA2dpSessionGuard.cs`。

## 代码地图

| 文件 | 作用 |
| --- | --- |
| `src/Linked/Program.cs` | 单实例、`--data-dir`、日志初始化 |
| `src/Linked/MainForm.cs` | WebView2 宿主、消息路由、托盘、视图推送 |
| `src/Linked/ReceiverEngine.cs` | 连接生命周期、打开/重试、采集守护、输出监视 |
| `src/Linked/BridgeSession.cs` | 采集 → rebuffer → 漂移校正 → 重采样 → 默认输出 |
| `src/Linked/AudioBuffering.cs` | rebuffer 门与时钟漂移校正 |
| `src/Linked/NativeA2dpSessionGuard.cs` | 关「监听此设备」+ 静音原生会话，防双声 |
| `src/Linked/AmsClient.cs` / `SeekPlanner.cs` | AMS 直连、播放信息/控制、闭环 seek |
| `src/Linked/ArtworkLookup.cs` / `SimplifiedTraditional.cs` | 联网封面与简繁归一 |
| `src/Linked/ReceiverStatus.cs` / `ReceiverFailure.cs` | 状态、文案、托盘摘要；类型化失败 |
| `src/Linked/ViewState.cs` / `ViewModelBuilder.cs` | 视图模型构建 |
| `src/Linked/A2dpEndpointLocator.cs` / `AudioEndpointInfo.cs` / `OutputEndpointCatalog.cs` | 隐藏端点反查、默认输出、输出枚举与切换 |
| `src/Linked/AudioProfile.cs` / `AppSettings.cs` / `StartupRegistration.cs` | 听感档位、设置、开机自启 |
| `src/Linked/DeviceCatalog.cs` | 枚举已配对 iPhone 的 A2DP Sink |
| `src/Linked/Web/index.html` + `styles.css` | 前端（脚本内嵌；旧 app.js 不再引用） |
| `tests/Unit/` / `tests/Integration/` | 单元测试（120 项）/ 硬件集成测试 |
| `scripts/`、`tools/LoopRec`、`tools/AmsSpike` | 验收与探针（非产品功能） |

## 常用命令

```powershell
dotnet build .\src\Linked\Linked.csproj -c Release --nologo
dotnet test .\tests\Unit\ReceiverStatus.UnitTests.csproj -c Release -o .dsh\runs\receiver-status-tests -a x64 --nologo
pwsh -NoProfile -File .\scripts\linked-ui.ps1 launch        # 隔离实例；运行前须无其他 PhoneAudio 进程
pwsh -NoProfile -File .\tests\acceptance-log-window.ps1     # 需运行中的实例，只采样 PID
```

## 文档维护约定

- 文档反映当前状态：状态变化时直接改写对应章节，不在文末追加补丁段；过时说法删除或明确标为历史。
- PASS 只记实机验证或用户亲口确认；构建/单测单列，不冒充实机 PASS；未验证项保持 PENDING / PARTIAL。
- 本地证据、日志、备份与截图不进公开仓库（见 `.gitignore`）；文档只引用已提交的证据摘要与可复现命令。
- 若文档与代码/日志冲突，以代码与实测为准，并同步修正文档。
