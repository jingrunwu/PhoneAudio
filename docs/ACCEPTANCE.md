# 验收结果（逐项）

本文档按用户的五个步骤与产品偏好逐项记录验收状态。它只把已有证据或用户亲口确认的事实记为 PASS；需要用户操作、硬件场景或最终构建验证的项目保持 PENDING / PARTIAL，不把代码“已实现”当成“已验证”。

> 更新时间：2026-12-18（Asia/Shanghai）清晨，最终 PhoneAudio 构建已验证 UI、接收器状态、自启动开关与验证技能；真实媒体播放与 30 分钟以上长测仍等待用户方便时完成。
> 图例：**PASS** 有证据或用户确认；**FAIL** 实测不满足；**PARTIAL** 部分场景有证据；**PENDING** 未测；**IN PROGRESS** 正在交付中。

## 被测构建与证据基线

- **最终交付构建**：`PhoneAudio` 0.1.0.0（组装文件名改了，内部工程/命名空间仍为 `Linked`）。最终 exe：`src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe`（SHA256 见 `docs\evidence\final-build-20261218-01\00-context.txt`）。源码、配置文件已无旧的可执行名输出，构建 **0 警告/0 错误**。包含：应用显示名 PhoneAudio、深色主题、深色滚动条、开机自启复选框（HKCU Run）、DWM 深色标题栏。
- **最终构建已做的验证**：
  - UI 无障碍/按钮状态回归 `docs\evidence\ui-accessibility-phoneaudio.txt`（PASS）。
  - 验证技能自证（device-discovery）`docs\evidence\verify-phoneaudio-selfproof-20261218-04\`。
  - 接收器 StartAsync/OpenAsync/Opened/停止、启动项 Off/On、清理：`docs\evidence\final-build-20261218-01\`（`receiverOpened=True`；注册表值切换正确；`processesAfter=0`；state 文件已删除）。
  - 开机自启第一次往返与视觉证据（上一版构建）：`docs\evidence\startup-20261218-01\`。
  - 启动项变更前备份：`docs\evidence\startup-backup-20261218-010217\`（`HKCU-Run.reg`、`ORIGINAL_RUN_VALUES.txt`、`rollback-startup.ps1`）。
  - 验证技能 receiver-state 证据：`docs\evidence\verify-phoneaudio-receiver-20261218-01\`。
- **最近一次真实媒体播放证据（音频桥接）**：上一版优化构建 `Linked` 0.1.0.0（PID 22952，session `58010145`；音频路径代码与最终构建相同，只有 UI/自启变化）。60 秒验收证据在 `docs\evidence\accept-optimized-2-*`，用户确认听到连贯声音并确认安静段来自切歌/暂停/缓冲。最终 PhoneAudio 构建自身尚未做真实播放/听感确认。
- 默认数据目录保持 `%LOCALAPPDATA%\Linked`，日志文件保持 `linked-YYYYMMDD.jsonl`，启动项只写当前用户 Run 键。
- 当前 git 初始提交为 `eeea809`；本轮改动（CPU 优化、UI、PhoneAudio、深色主题、开机自启、工具与文档）待最终提交。

## 1. 端到端“能听到”验收

| 项目 | 状态 | 证据 / 说明 |
| --- | --- | --- |
| iPhone 控制中心能看到并选中蓝牙名 `My-PC` | PASS | 用户历史确认；控制中心切到电脑后 Windows A2DP Sink 连接建立 |
| 仅 A2DP 媒体声；手机端不装 App、不按 App 抓取 | PASS | 场景与实现约束；只枚举已绑定 iPhone 的 A2DP Sink |
| Windows 实际渲染端点、角色、是否耳机 | PASS | 日志 `default-output`：`耳机 (Realtek(R) Audio)`、媒体默认（Multimedia）角色、FormFactor 耳机、未静音；UI“实际输出端点”显示该端点。注：这是“默认媒体输出设备”，不假设系统会自动把手机声送给耳机 |
| 原生 `AudioPlaybackConnection` 自动渲染路径能出声 | FAIL（已用桥接绕过） | 回环只录到约 0.65 s 提示音与数字静音；隐藏采集端点有真实手机 PCM；`docs/EXPERIMENTS.md` §1 |
| 用 WASAPI 回环录到电脑默认输出端点的手机音频 | PASS（优化版构建） | `runs\accept-optimized-2`：实际 60.78 s、峰值 −23.6 dBFS、RMS −36.31 dBFS、削波 0、L/R 相关 0.9954；`docs\evidence\accept-optimized-2-analysis.json`。最终 PhoneAudio 构建待复测 |
| 电脑耳机真的能听到连续手机声音 | PASS（优化版及更早构建） | 用户对 00:26:32–00:27:33 的 60 秒验收确认“连贯正常”；此前 60 s 与 300 s 录音用户也确认听到 |
| **最终 PhoneAudio 构建真实媒体播放/听感确认** | **PENDING** | 最终构建只验证了 UI、接收器状态与启动项，尚未让真实 iPhone 播放并经用户确认 |
| 断音次数（60 秒验收） | PASS | 3 个 ≥100 ms 安静段（15.3–15.6 s、44.0–46.0 s、47.2–47.8 s），应用 `capture-gap` 事件 0 个；用户确认它们来自切歌/暂停/缓冲，不是桥接掉音 |
| 30–60 分钟连续播放无断音 | PENDING（用户暂缓） | 只有 60 秒优化版验收和 300 秒旧版录音；300 秒中用户切歌/暂停过。30 分钟录制尝试（`runs\accept-long-1/-2/-3`）均因监控/测试操作中断，无完整结果；用户 00:44 选择“现在不方便，稍后再测”。优化版另有 00:30:48–00:47:50 约 17 分钟连续推流日志（用户随后手动停止，无回环录音），不能算 30 分钟验收。**不得把 60 秒、300 秒或 17 分钟写成 30–60 分钟证明** |
| 冷启动到出声时间 | PARTIAL / PENDING | 首次可听会话：`app-start` 23:40:34 → `ui-enable` 23:41:01 → `open-result Success` 23:41:03（1.76 s）→ 用户开始播放后 `capture-started` 23:43:12（4.9 s）→ `streaming-start` 23:43:12.679。手机开始播放的时刻不由程序记录；最终构建未正式复测 |
| Bluetooth Profile / Codec | PARTIAL | Profile：Windows 的 A2DP Sink（`AudioPlaybackConnection`）。Codec：Windows 不直接暴露，本机未取得 aptX/LDAC 等 codec 数据，不承诺 |
| 端到端延迟 | PENDING | 未测；桥接有 400 ms 缓冲 + 100 ms 共享模式渲染配置 + 重采样与系统延迟 |
| A/V Sync | PENDING | 未测；需要带已知音画标记的实际视频内容并请用户提供可接受阈值 |
| CPU / 内存（推流） | PASS（优化版） | 优化版 60 秒验收 12 个样本：单核 CPU 中位 23.2%、最高 32.5%；工作集中位 112.15 MB。旧版 300 秒基线：单核中位约 76%（61.3%–90.0%），工作集约 135–138 MB。两次内容/时长不同，非严格受控对照；最终构建真实播放时未复测 |
| 手机锁屏 | PENDING | 未测（锁屏后是否继续推流需用户配合） |
| 切到已配对 WF-1000XM5 再切回电脑 | PENDING | 未测；这是手机侧输出切换场景 |
| PC 休眠再唤醒 | PENDING | 未测；应用代码会继续等待/重试，但未验证 |
| 蓝牙关闭再打开 | PENDING | 未测 |
| 离开范围再回来 | PENDING | 自动重连机制有一次恢复成功的旁证（见第 2 节），但没有正式做该场景矩阵 |
| 2.4 GHz Wi-Fi / Bluetooth 共存；5 GHz 对照 | PENDING | 本机 Wi-Fi 此前软件关闭；未测。Wi-Fi 不是音频传输方式 |
| iPhone 操作步骤一次说清 | PASS（README 已更新） | README “从零到能听到”与故障排查已写，并按 PhoneAudio/深色主题/开机自启/默认不自动连接更新 |
| 另一名不看代码的人按 README 复现 | PENDING | 未做 |

### 端到端结果说明

- `docs\evidence\accept-optimized-2-result.json` 的 `technicalVerdict=PASS` 只表示录音时长、峰值、缺失错误、连接状态等技术判定；静音段是否来自源内容与“人耳是否听到”由用户确认。此次两侧均已确认（技术 PASS + 用户“连贯正常”）。
- 此处没有把 `OpenAsync`/`StartAsync` 成功当作出声证明；出声证明是默认输出端点的 WASAPI 回环录音加用户听感，二者相互印证。
- 最终构建只改了 UI、显示名、启动项与滚动条样式；没有改音频采集/重采样/输出代码。这个工程判断用于说明风险较低，但不代替最终构建的真实播放确认。
- 此前 60 秒证据 `docs\evidence\app-proof-1-analysis.json`（旧构建）与 300 秒证据 `docs\evidence\listen-1-analysis.json` 保留；300 秒录音有 23 个安静段，用户确认来自切歌/暂停/缓冲。

## 2. 状态模型、设备范围与连接恢复

| 项目 | 状态 | 证据 / 说明 |
| --- | --- | --- |
| 区分已绑定/配对、sink enabled（StartAsync）、连接打开（OpenAsync/Opened）、真正 streaming | PASS | 日志与 UI 分别显示 `sink-enabled`、`connection-opened`、`streaming-start`；媒体流只在最近约 2.5 s 有非静音数据时为“正在接收手机音频” |
| 只对已绑定 iPhone 开放，不默认接收附近所有设备 | PASS | 设备发现只枚举已绑定 iPhone 的 A2DP Sink；初始过滤正则修复后 `acceptedIphones=1`；没有广播式接收器 |
| 处理连接失败、断开、自动重连 | PARTIAL | 一次真实会话关闭（00:08:18）后，`OpenAsync` 连续 `UnknownFailure`（扩展错误 0x8007001F），自动重试在 00:12:14 成功（`open-result Success`、`connection-opened`、`capture-started`）；完整恢复矩阵仍 PENDING（见第 1 节） |
| 设置自动重连默认值 | PASS | `AutoReconnect` 默认 `true`；UI 可取消。用户没有要求关闭 |
| 默认启动不自动连接 | PASS | `AutoConnectOnLaunch` 默认 `false`；启动日志 `app-start` 记录；用户选择“不自动，手动点启用并接收” |
| 默认输出设备不属于本应用；应用会显示并告警 | PASS（显示）/ PENDING（告警实测） | 输出端点跟随 Windows 默认媒体端点；代码在耳机/静音/音量 0 时显示警告；当前会话的默认端点确为耳机。未专门在“默认端点不是耳机/被静音”的情况下截图取证 |
| 输出端点变化时热切换 | PENDING | 已实现跟随默认端点与重试，未在真实切换默认端点时验证出声 |
| 开机自启复选框（当前用户 Run 项） | PASS（登记/开关）/ PENDING（实际登录） | 最终构建测试中复选框 On→Off→On 且注册表值缺失/存在正确；启动项在 helper 清理后仍保留；原状与回滚脚本见 `docs\evidence\startup-backup-20261218-010217\`。未实际注销/重新登录验证登录启动 |

## 3. 技术选择与原型（实验决定的部分）

| 决策 | 状态 | 实验/理由 |
| --- | --- | --- |
| 路线：默认 A2DP Sink | PASS | `AudioPlaybackConnection` 可用；原生渲染路径在本机不出媒体声，因此采用 Windows A2DP Sink + 隐藏采集端点桥接到默认输出的路线 |
| 是否改用 AirPlay 接收端实验 | 未进行（无需） | 桥接后的 A2DP 路线已满足“能听到”；按用户条件，只有实测不达标且用户接受换路线才投入有限时间。未实现 AirPlay |
| 为什么产品内有 NAudio | PASS（披露） | 用 WASAPI 采集隐藏端点、WDL 重采样、`WasapiOut` 共享模式输出；NAudio 2.2.1（MIT）是第三方 .NET 库，不是驱动。Windows 原生 API 负责 A2DP Sink；产品不实现蓝牙协议/codec/解码 |
| C# .NET 7 WinForms、非打包、托盘/后台常驻的 API 可用性 | PASS（选定实现） | 非打包 WinForms x64 原型与成品均成功使用 WinRT `AudioPlaybackConnection`；不需要管理员；单实例与托盘已实现。WPF、C++/WinRT、打包/MSIX 未单独做对照实验，属于未覆盖的比较项 |
| 自动重连是否可行 | PASS | 一次断开后自动重试成功；完整多场景待验证（见第 2 节） |
| 默认输出设备能否自动切换、是否要做 | PENDING | 尚未实验自动切换默认输出；当前产品只跟随系统默认。需要先实验，再把偏好问用户 |
| AudioPlaybackConnector 便携版基线 | 未运行 | 只参考了其 issue 与看门狗方案；尝试的 mute/unmute workaround 在本机无效。便携基线程序未作为交付，也不作为正式对照数据 |
| 原生路径的静音 workaround | FAIL | 对 A2DP loopback 会话执行 mute/unmute 确实作用到目标会话，但回环峰值仍为 0；见 `docs/EXPERIMENTS.md` |
| 应用显示名与深色主题 | PASS（实现与视觉） | 最终构建 `PhoneAudio`、深色 UI、深色滚动条；截图 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\09-device-discovery.png`、`docs\evidence\final-build-20261218-01\20-final-ui.png`。验证过程中发现并修复大标题裁切、信号标签截断和路由标签隐藏，最终截图已复核 |
| 开机自启方式 | PASS（注册表/UI） | 当前用户 `HKCU\...\Run\PhoneAudio`；启动时只读，用户切换才写；未写服务/计划任务，无需管理员；备份与验证见上 |

## 4. 最小可用应用与交付

| 项目 | 状态 | 证据 / 说明 |
| --- | --- | --- |
| 发现并选中已绑定 iPhone | PASS | UI `iPhone（已绑定 · 64:BD:6D:BD:AB:F6）`；最终构建 helper 自证中 `device-scan` accepted=1, 多次刷新；UIA `statusValue0` 可见 |
| 一键启用并打开接收 | PASS | 最终构建 `final-build-20261218-01` 中 `receiverOpened=True`；优化版构建有 `open-result` Success（2358 ms）；详见 session 58010145 |
| 显示连接/断开/错误状态 | PASS | 状态卡、错误标签、日志；UIA 无障碍回归检查 `docs\evidence\ui-accessibility-phoneaudio.txt` |
| 断线重连与输出端点变化处理 | PARTIAL | 重连有成功证据；输出变化未实测 |
| 托盘/后台常驻 | PARTIAL | 关闭按钮隐藏到托盘与托盘菜单已实现；日志中实际出现过 `ui-hide-to-tray`（用户操作）；托盘菜单/双击恢复/退出的完整 UIA 或人工步骤仍为 PENDING（见 `tray-background.md`） |
| 仅面向已绑定 iPhone | PASS | 设备枚举与过滤；不做通用接收器 |
| 不实现蓝牙协议、Codec Negotiation、解码 | PASS | 源码只调用 Windows A2DP Sink API 与 WASAPI/NAudio；不承诺 aptX/LDAC |
| 不管理耳机、不替用户改系统默认音频端点 | PASS | 产品只读取默认端点并显示；未修改系统默认音频端点 |
| 实际输出端点显示与提示方式 | PASS（显示）/ PENDING（错误场景） | UI“实际输出端点（桥接）”显示 `耳机 (Realtek(R) Audio)（媒体默认（Multimedia）） · 耳机`；错误警告面板的行为未专项验收 |
| 开机自启（产品内） | PASS（登记/开关）/ PENDING（真实登录） | 参见第 2 节 |
| 交付 git 源码 | PASS | 初始提交 `eeea809`；当前完整改动已提交至 `main`（提交记录见 `git log`）；后续验证补充会继续提交 |
| README 从零到能听 | PASS（已按最终状态更新） | README 已更新 PhoneAudio/深色主题/开机自启/最终结果/链接与命令；另一人复现仍 PENDING |
| 可重复验收脚本 | PASS | `scripts\acceptance-audio.ps1` 在优化版上完成 60 秒验收；`tools\LoopRec`、`tools\analyze_loopback.py` 可用；`tests\ui-accessibility.ps1` 在最终构建 PASS；`scripts\linked-ui.ps1` 的 launch/doctor/status/click/start/stop/toggle/cleanup 已在最终构建及自证中实际运行 |
| 日志 | PASS | JSONL 事件写入与最近事件 UI；`--data-dir` 可隔离；实际日志见 `%LOCALAPPDATA%\Linked\logs` 或临时数据目录 |
| 逐项 PASS/FAIL 结果 | PASS（持续更新） | 本文件 |
| 单实例 | PASS | `Local\Linked.SingleInstance`；测试拒绝在已有实例时验证 |
| 验证技能 `.dsh\skills\verify-phoneaudio` | PASS（已创建并自证一次） | 技能位于 `.dsh\skills\verify-phoneaudio\`，按 pstack 规范有 SKILL.md 与 5 个 feature 文件；launch→doctor→drive（device-discovery）→evidence→cleanup 已实际跑通，证据 `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`；receiver-state 另有自证和最终构建证据；托盘/后台（含开机自启复选框）已写入功能地图，托盘图标与实际登录保持人工检查标注 |
| TDD / 回归证据 | PASS（关键项） | UI 无障碍：修复前 5 项失败、修复后通过并重复 3 次（`ui-accessibility-*`、`ui-accessibility-repeat-1..3.txt`）；LoopRec WEXT 格式 bug：先失败（`looprec-helper-format-failing-before.txt`）后成功验收；设备发现正则修复有 `acceptedIphones=0→1` 日志前/后对比；最终构建 UI 回归通过。开机自启没有独立回归测试文件，由 helper 往返测试覆盖；长测/延迟等尚无测试（见第 7 节） |

## 5. 产品偏好

| 偏好 | 用户答复 | 当前落实状态 |
| --- | --- | --- |
| 应用名 | **PhoneAudio**（显示名 + exe/托盘/启动项；内部命名空间与 `%LOCALAPPDATA%\Linked` 保持） | 已实现并通过最终构建 UI 自证/截图验证 |
| 界面风格 | **深色主题** | 已实现：深色窗口/控件/自绘下拉项、托盘菜单、DWM 深色标题栏、深色滚动条；最终构建截图验证 |
| 开机自启 | **开启** | 已实现并登记：HKCU Run `PhoneAudio` 指向最终 exe；复选框、开关往返、注册表值及清理后保留均已验证；备份与回滚脚本在 `docs\evidence\startup-backup-20261218-010217\`。实际注销/重新登录未验证 |
| 默认启动时自动连接 | **不自动，手动点启用并接收** | 默认 `AutoConnectOnLaunch=false` 在 app-start 日志验证；最终构建 UI 复选框默认未勾选 |
| 每次在 iPhone 控制中心手动切输出 | 已接受（无法由 PC 代替） | 产品不控制手机输出 |
| 是否自动切换 Windows 默认输出设备 | 尚未询问 | 需先做可行性实验，再将结果与偏好一起问用户；当前只跟随系统默认 |
| 音质 / 延迟 / A/V Sync 阈值 | 尚未询问 | 延迟与 A/V Sync 尚未测；将以实测数据问用户 |
| 断线自动重连 | 未单独询问；应用默认 `true`，UI 可取消 | 用户未要求改动 |
| 长测安排 | “现在不方便，稍后再测”（30 分钟连续测试） | PENDING，已停止录制；等用户方便时重做 |
| 实际注销/重新登录自启 | 未验证（不是偏好问题，是测试缺口） | PENDING |

## 6. TDD 与回归记录

- **UI 无障碍（已修）**：`tests\ui-accessibility.ps1`。修复前：`statusValue1/2/3/5` 与 `outputValue` 的 UIA Name 是标题而非值，共 5 项失败；证据 `docs\evidence\ui-accessibility-failing-before.txt`。修复后：全部通过，start 按钮 Name 随状态在“启用并接收/停止接收”之间切换；证据 `docs\evidence\ui-accessibility-passing-after.txt`、`ui-accessibility-repeat-1..3.txt`（3 次独立 PASS）、最终构建 `ui-accessibility-phoneaudio.txt`。
- **LoopRec 验收工具（已修）**：`tools\LoopRec\Program.cs` 对 WAVE_FORMAT_EXTENSIBLE 的 32-bit float 端点误判为不支持；失败证据 `docs\evidence\looprec-helper-format-failing-before.txt`，修复后 `runs\accept-optimized-2` 全流程成功。不是产品故障。
- **设备发现正则（已修）**：早期 `acceptedIphones=0`、`excludedNotBonded=1`；真实 A2DP 接口 ID 中间是 `&..._C00000000` 而非 `_<mac>_`。改为 `[&_]([0-9A-Fa-f]{12})_C00000000` 后 `acceptedIphones=1`、`excludedNotBonded=0`。属可执行日志检查，不是单元测试。
- **启动崩溃（已修）**：首个 WinForms 版本的 `LevelMeter` 设置透明背景导致 `System.ArgumentException`；改为有效背景色后重新构建并启动成功。
- **深色主题布局（发现并修，靠截图/元素核对而非先写测试）**：第一轮改版出现大标题底部裁切、`手机音频信号` 标签截断和右上“iPhone → Windows”不可见；调整标题/副标题位置、信号标签宽度与电平条位置，最终把路由标签改为右侧停靠。最终构建截图和 UIA 快照复核通过。记录在 `docs\evidence\verify-phoneaudio-selfproof-20261218-03/`、`-04/`。
- **PhoneAudio 命名回归**：`tests\ui-accessibility.ps1` 在最终构建重新通过；验证 helper 默认 exe 与进程守卫改为 `PhoneAudio.exe`/`PhoneAudio`，并保留对旧 `Linked` 实例的拒绝/标题兼容；无旧名进程。
- **开机自启**：没有写成自动回归文件；由 helper `toggle` 与注册表查询的往返测试覆盖，证据在 `docs\evidence\startup-20261218-01` 与 `final-build-20261218-01`；原状与回滚脚本在 `startup-backup-20261218-010217`。
- **待补**：最终构建真实音频确认、30 分钟长测、恢复矩阵、延迟/A-V Sync、解码/Codec 数据、输出切换、托盘完整流程、真实登录自启。

## 7. 尚未完成的验收项（不能宣称已交付）

1. 最终 PhoneAudio 构建的真实手机播放 + 用户听感确认。
2. 干净 30–60 分钟连续播放测试（用户暂缓；不要用 60 秒、300 秒或 17 分钟替代）。
3. 冷启动到出声、延迟、A/V Sync 的正式测量；Codec 数据（Windows 暴露限制需说明）。
4. 恢复矩阵：锁屏、切 WF-1000XM5 再切回、PC 休眠/唤醒、蓝牙关/开、离开范围再回来。
5. 2.4 GHz Wi-Fi / Bluetooth 共存与 5 GHz 对照（Wi-Fi 目前未启用）。
6. 输出端点热切换与“默认端点不是耳机/静音/音量 0”告警的实际 UI 验收。
7. 托盘菜单、关闭到托盘、托盘恢复窗口的正式验证。
8. 实际 Windows 注销/重新登录时 PhoneAudio 是否自动启动。
9. 默认输出自动切换的可行性实验与用户偏好；音质/延迟/A-V Sync 阈值的用户偏好。
10. 给用户的最终交付报告（测到了什么、每次选择为什么、已知限制、待用户决定）；源码/文档/证据已提交，后续补充验证将再提交。

## 8. 证据索引

- `docs\evidence\final-build-20261218-01\`：最终 PhoneAudio 构建的 OpenAsync/Opened、启动/停止、开机自启 Off/On、注册表、截图、清理结果；`00-context.txt` 记录 exe 路径与 SHA256。
- `docs\evidence\verify-phoneaudio-selfproof-20261218-04\`：验证技能最终自证（device-discovery；15 个文件，清理后保留）。
- `docs\evidence\verify-phoneaudio-receiver-20261218-01\`、`docs\evidence\verify-phoneaudio-selfproof-20261218-03\`：接收器状态与较早的最终界面自证。
- `docs\evidence\startup-20261218-01\`、`startup-backup-20261218-010217\`：开机自启首次往返与备份/回滚。
- `docs\evidence\accept-optimized-2-*`：优化版 60 秒验收结果、分析、LoopRec 摘要、CPU/内存采样。
- `docs\evidence\app-proof-1-*`、`listen-1-*`：旧构建 60 秒与 300 秒录音摘要/分析。
- `docs\evidence\proc-sample-1.csv`：旧构建 300 秒 CPU/内存原始采样。
- `docs\evidence\session-58010145-linked-20261218.jsonl`：优化版 00:23–00:47 会话（包含 00:30:48–00:47:50 的 17 分钟推流与用户停止/隐藏命令），完整日志在 `%LOCALAPPDATA%\Linked\logs` 或临时目录。
- `docs\evidence\session-6534b20c-working.jsonl`、`session-7f26c16b-optimized.jsonl`：早期工作会话与自动重连会话日志切片。
- `docs\evidence\ui-accessibility-*`、`ui-accessibility-repeat-1..3.txt`：UI 无障碍 TDD 前后与重复检查；`ui-accessibility-phoneaudio.txt` 为最终构建检查。
- `docs\evidence\looprec-helper-format-failing-before.txt`：LoopRec 验收工具 bug 的失败记录。
- 运行目录 `runs\accept-long-1`、`-2`、`-3`：被中断的长测原始文件，不是最终验收结果。
- `.dsh\skills\verify-phoneaudio\`：验证技能与功能地图。
