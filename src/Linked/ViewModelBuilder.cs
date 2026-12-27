using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Linked;

/// <summary>Host-owned inputs that are not part of ReceiverStatus/UiLocalContext.</summary>
internal sealed class ViewModelContext
{
    public long Rev;
    public long ElapsedMs;
    public string Theme = "light";
    public string ThemePreference = "auto";
    public string IconDataUri = "";
    public bool Expanded;
    public string LogsText = "";
    public int LogCount;
    public bool StartupEnabled;
    public bool AutoConnectChecked;
    public bool AutoReconnectChecked = true;
    public bool OnlineArtworkChecked = true;
    public List<PhoneDevice> Devices { get; } = new();
    public string SelectedAddress = "";
    public bool LoadingDevices;
    public int BufferMs = AudioProfile.DefaultBufferMs;
    public string AudioQuality = AudioProfile.QualityAuto;
    public List<OutputEndpointInfo> OutputDevices { get; } = new();
    public string OutputDevicesError = "";
    public string OutputFeedback = "";
    public FooterFeedbackView FooterFeedback;
    public DetailFeedbackView DetailFeedback;
    public NowPlayingView NowPlaying;
}

/// <summary>
/// Translates the receiver status and host-owned chrome into the host -> JS view model.
/// State decisions and their copy come from <see cref="ReceiverStatusBuilder"/>; this class
/// only adapts that result to the web-view shape and adds layout/chrome strings. The web shell
/// has no state mapping of its own.
/// </summary>
internal static class ViewModelBuilder
{
    public const string AppTitle = "PhoneAudio — iPhone 音频接收";
    public const string BrandText = "PhoneAudio";
    public const string BrandSubtitle = "只接收 iPhone 的媒体声音";
    public const string OutputCaption = "电脑输出设备";
    public const string SourceCaption = "iPhone 来源";
    public const string DetailToggleText = "详情";
    public const string LogsHeading = "最近事件";
    public const string LogsButtonText = "打开日志目录";
    public const string LogsHint = "日志仅保存在本机";
    public const string LogsAccessibleDescription = "只读。可用方向键或 PageUp/PageDown 滚动，Ctrl+C 复制。完整日志在“打开日志目录”。";
    public const string LogsButtonDescription = "在文件资源管理器中打开日志目录。";
    public const string DeviceComboAccessibleName = "iPhone 音频来源，已选";
    public const string DeviceComboDescription = "在当前已配对的 iPhone 中选择一个作为音频来源。接收中不能切换。";
    public const string MeterCaption = "手机声音";
    public const string MeterAccessibleName = "手机音频电平";
    public const string HideText = "隐藏到托盘";
    public const string HideDescription = "隐藏窗口到通知区域，接收继续。退出请右键托盘图标选择“退出”。";
    public const string AutoReconnectLabel = "断线后自动重连";
    public const string AutoReconnectDescription = "连接断开后自动重新连接 iPhone；关闭后断开会停止并提示。";
    public const string AutoConnectLabel = "启动时自动连接";
    public const string AutoConnectDescription = "启动 PhoneAudio 时自动连接已配对的 iPhone。默认关闭。";
    public const string StartWithWindowsLabel = "开机自启";
    public const string StartWithWindowsDescription = "登录 Windows 后自动启动 PhoneAudio，不会自动接收。";
    public const string OnlineArtworkLabel = "联网获取封面";
    public const string OnlineArtworkDescription = "切歌时把艺人、专辑和歌名发给 Apple iTunes 查询封面图，图片缓存在本机；关闭后只显示默认占位图。";
    public const string DetailRegionAccessibleName = "详情内容";
    public const string EmptyLogsText = "暂无事件";
    public const string NoOutputName = "未找到输出";
    public const string NoSourceName = "未选择 iPhone";
    public const string NoBondedSourceName = "未找到 iPhone";
    public const string AudioHeading = "音频与连接";
    public const string AudioKicker = "AUDIO";
    public const string BufferLabel = "缓冲";
    public const string BufferDescription = "播放前预填充的音频量；更小延迟更低，更大更稳定。";
    public const string QualityLabel = "连接质量";
    public const string QualityAccessibleName = "连接质量";
    public const string AudioNote = "连接质量三档只调整本机缓冲；A2DP 编码由 Windows 与 iPhone 协商，应用不会更改编码。";
    public const string OutputDevicesHeading = "输出设备";
    public const string OutputDevicesDescription = "选择后会切换 Windows 默认输出，PhoneAudio 会自动跟随。";
    public const string OutputSearchLabel = "搜索输出设备";
    public const string OutputSearchPlaceholder = "搜索名称或状态";
    public const string OutputNoMatchText = "没有匹配的输出设备";
    public const string OutputEmptyText = "没有可用的输出设备";

    private static readonly (string Label, Func<ReceiverStatus, string> Value)[] DetailRowDefs =
    {
        ("配对（绑定）", m => m.DetailPairing),
        ("接收服务", m => m.DetailSink),
        ("连接", m => m.DetailConnection),
        ("媒体流（实际音频）", m => m.DetailStreaming),
        ("输出端点", m => m.DetailOutput),
        ("采集端点", m => m.DetailCapture),
    };

    /// <summary>Same string rules as the old MainForm.MakeDeviceItem().DisplayName.</summary>
    public static string DeviceLabel(PhoneDevice d)
    {
        return DeviceLabel(d, d != null && d.BluetoothConnected);
    }

    public static string DeviceLabel(PhoneDevice d, bool connected)
    {
        if (d == null) return "";
        string name = string.IsNullOrWhiteSpace(d.Name) ? "iPhone" : d.Name;
        return name + "（已绑定）" + (connected ? " · 蓝牙已连接" : " · 蓝牙未连接");
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return kb.ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        double gb = mb / 1024.0;
        return gb.ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }

    /// <summary>Formats AppLog.Recent(9) output the way the old LogView did (newest first, HH:mm:ss level message).</summary>
    public static string BuildLogsText(IReadOnlyList<LogEntry> recentOldestFirst, out int count)
    {
        count = recentOldestFirst?.Count ?? 0;
        if (recentOldestFirst == null || recentOldestFirst.Count == 0) return "";
        var sb = new StringBuilder();
        for (int i = recentOldestFirst.Count - 1; i >= 0; i--)
        {
            LogEntry e = recentOldestFirst[i];
            string msg = e.Message ?? "";
            if (string.IsNullOrEmpty(msg)) msg = e.Kind ?? "";
            string time = e.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            string level = string.IsNullOrEmpty(e.Level) ? "info" : e.Level;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(time).Append(' ').Append(level).Append(' ').Append(msg);
        }
        return sb.ToString();
    }

    public static ViewState Build(ReceiverStatus model, EngineSnapshot snap, UiLocalContext ctx, ViewModelContext c)
    {
        string stateKey = model.StateKey;
        string statusAcc = model.StatusAccessibleName;

        // Meter: always part of the expanded details; only real streaming audio lights it up.
        bool signalNow = snap.Streaming && snap.Level > 0.01f;
        float level = signalNow ? Math.Clamp(snap.Level * 4f, 0.02f, 1f) : 0f;
        double roundedLevel = Math.Round(level, 4);
        string levelText = snap.Streaming ? (signalNow ? "有信号" : "信号很弱") : "无信号";
        string stats = "缓冲 " + snap.BufferMs.ToString("0", CultureInfo.InvariantCulture) + " ms · 已接收 " + FormatBytes(snap.Bytes);

        // ---- primary button: UIA name is the visible text; the status module owns the
        //      descriptive name plus the action explanation.
        var button = new ButtonView
        {
            Text = model.ButtonText,
            Enabled = model.ButtonEnabled,
            Busy = model.ButtonBusy,
            IsStop = model.ButtonIsStop,
            Kind = model.ButtonBusy ? "busy" : model.ButtonIsStop ? "danger" : "primary",
            AccessibleName = model.ButtonText,
            Description = model.ButtonDescription,
        };

        // ---- alert bar (hidden unless the real model raised one)
        AlertView alert;
        if (model.Alert != null)
        {
            UiAlert a = model.Alert;
            string action = a.Action switch
            {
                UiAction.Refresh => "refresh",
                UiAction.OpenSoundSettings => "soundSettings",
                UiAction.OpenBluetoothSettings => "bluetoothSettings",
                _ => null,
            };
            alert = new AlertView
            {
                Visible = true,
                IsError = a.IsError,
                Tone = a.IsError ? "error" : "warning",
                Title = a.Title,
                Body = a.Body,
                ActionLabel = a.Action != UiAction.None ? (a.ActionLabel ?? "") : "",
                Action = action,
                AccessibleName = (a.IsError ? "错误：" : "警告：") + a.Title,
                Description = a.Body,
                ActionDescription = null,
            };
        }
        else
        {
            alert = new AlertView
            {
                Visible = false,
                IsError = false,
                Tone = "warning",
                Title = "",
                Body = "",
                ActionLabel = "",
                Action = null,
                AccessibleName = "",
                Description = "",
                ActionDescription = null,
            };
        }

        // ---- output row
        bool hasOutput = !string.IsNullOrEmpty(model.OutputLine);
        var output = new OutputView
        {
            Caption = OutputCaption,
            Visible = hasOutput,
            Line = model.OutputLine ?? "",
            Tone = string.IsNullOrEmpty(model.OutputTone) ? "secondary" : model.OutputTone,
            AccessibleName = "电脑输出设备：" + (model.OutputLine ?? ""),
        };

        // ---- device / source row
        var device = new DeviceView
        {
            Caption = SourceCaption,
            ComboVisible = model.CanChangeSource && c.Devices.Count > 0,
            ComboEnabled = !c.LoadingDevices && !model.ButtonBusy && !model.Enabled,
            Selected = c.SelectedAddress ?? "",
            AccessibleName = DeviceComboAccessibleName,
            Description = DeviceComboDescription,
            RefreshEnabled = !c.LoadingDevices && !model.ButtonBusy && !model.Enabled,
            RefreshText = c.LoadingDevices ? "正在刷新…" : "刷新",
        };
        foreach (PhoneDevice d in c.Devices)
        {
            device.Options.Add(new DeviceOption { Value = d.Address ?? "", Label = DeviceLabel(d) });
        }
        PhoneDevice selected = c.Devices.FirstOrDefault(d => d.Address == c.SelectedAddress) ?? ctx.Selected;
        string readOnlyText = selected != null
            ? DeviceLabel(selected, selected.BluetoothConnected || snap.Opened)
            : (c.Devices.Count == 0 ? "未发现已绑定的 iPhone" : "未选择");
        if (!device.ComboVisible && (snap.Enabled || snap.StopRequested))
        {
            readOnlyText += " · 停止接收后可切换";
        }
        device.ReadOnlyText = readOnlyText;
        device.ReadOnlyAccessibleName = "iPhone 来源：" + readOnlyText;
        device.RefreshAccessibleName = device.RefreshText;
        device.RefreshDescription = null;

        // ---- details (always carries the log count; details default expanded on the host side)
        bool expanded = c.Expanded;
        var rows = new List<DetailRow>();
        foreach (var def in DetailRowDefs)
        {
            string tone = "normal";
            if (def.Label == "输出端点")
            {
                tone = model.OutputTone == "warn" ? "warn" : model.OutputTone == "error" ? "error" : "normal";
            }
            rows.Add(new DetailRow { Label = def.Label, Value = def.Value(model) ?? "", Tone = tone });
        }

        var meter = new MeterView
        {
            Visible = expanded,
            Caption = MeterCaption,
            Value = roundedLevel,
            Signal = signalNow,
            LevelText = levelText,
            Stats = stats,
            AccessibleName = MeterAccessibleName,
        };

        var logs = new LogsView
        {
            Heading = LogsHeading,
            ButtonText = LogsButtonText,
            ButtonAccessibleName = LogsButtonText,
            ButtonDescription = LogsButtonDescription,
            Text = c.LogsText ?? "",
            EmptyText = EmptyLogsText,
            AccessibleName = "最近事件日志，只读，共 " + c.LogCount + " 条",
            Description = LogsAccessibleDescription,
            Hint = LogsHint,
            Count = c.LogCount,
            HasEntries = c.LogCount > 0 && !string.IsNullOrEmpty(c.LogsText),
        };

        var detail = new DetailView
        {
            Expanded = expanded,
            HeaderText = DetailToggleText,
            HeaderRight = "最近事件 " + c.LogCount + " 条",
            HeaderAccessibleName = "详情，" + (expanded ? "已展开" : "已折叠") + "。查看 iPhone 来源、技术信息、声音电平和最近事件。",
            HeaderDescription = expanded
                ? "按 Enter 折叠，隐藏原始状态和最近事件。"
                : "按 Enter 展开，查看原始状态和最近事件。",
            RegionAccessibleName = DetailRegionAccessibleName,
            SourceCaption = SourceCaption,
            Rows = rows,
            Extra = model.DetailExtra ?? "",
            Meter = meter,
            Logs = logs,
        };

        // ---- footer
        var footer = new FooterView
        {
            AutoReconnect = new CheckView
            {
                Checked = c.AutoReconnectChecked,
                Label = AutoReconnectLabel,
                Description = AutoReconnectDescription,
                Enabled = true,
            },
            AutoConnect = new CheckView
            {
                Checked = c.AutoConnectChecked,
                Label = AutoConnectLabel,
                Description = AutoConnectDescription,
                Enabled = true,
            },
            StartWithWindows = new CheckView
            {
                Checked = c.StartupEnabled,
                Label = StartWithWindowsLabel,
                Description = StartWithWindowsDescription,
                Enabled = true,
            },
            OnlineArtwork = new CheckView
            {
                Checked = c.OnlineArtworkChecked,
                Label = OnlineArtworkLabel,
                Description = OnlineArtworkDescription,
                Enabled = true,
            },
            Hide = new HideView
            {
                Text = HideText,
                AccessibleName = HideText,
                Description = HideDescription,
            },
        };

        // ---- hero / bridge summary card
        string sourceName;
        string sourceMeta;
        if (selected != null)
        {
            sourceName = string.IsNullOrWhiteSpace(selected.Name) ? "iPhone" : selected.Name;
            // The pairing scan can be stale while the A2DP link is already open (e.g. the phone
            // connected after launch), so an opened receiver link wins over the scan snapshot.
            bool sourceConnected = selected.BluetoothConnected || snap.Opened;
            sourceMeta = "iPhone 音源 · " + (sourceConnected ? "蓝牙已连接" : "蓝牙未连接");
        }
        else
        {
            sourceName = ctx.ScanCompletedOnce && c.Devices.Count == 0 ? NoBondedSourceName : NoSourceName;
            sourceMeta = "iPhone 音源 · 等待选择";
        }
        bool hasRealOutput = snap.Output != null && !string.IsNullOrWhiteSpace(snap.Output.Name);
        var bridge = new BridgeView
        {
            SourceName = sourceName,
            SourceMeta = sourceMeta,
            OutputName = hasRealOutput ? snap.Output.Name : NoOutputName,
            OutputMeta = snap.Output != null ? "系统默认输出" : "未找到默认播放设备",
            Level = roundedLevel,
            Signal = signalNow,
            LevelText = levelText,
            BufferText = snap.Streaming ? snap.BufferMs.ToString("0", CultureInfo.InvariantCulture) + " ms" : "—",
            BytesText = FormatBytes(snap.Bytes),
            ReconnectText = snap.ReconnectAttempts.ToString(CultureInfo.InvariantCulture) + " 次",
            StatusAccessibleName = statusAcc,
            MeterAccessibleName = MeterAccessibleName,
        };

        int bufferMs = AudioProfile.NormalizeBuffer(c.BufferMs);
        string quality = AudioProfile.NormalizeQuality(c.AudioQuality);
        var audio = new AudioSettingsView
        {
            Heading = AudioHeading,
            Kicker = AudioKicker,
            Buffer = new BufferStepperView
            {
                Label = BufferLabel,
                Description = BufferDescription,
                ValueText = bufferMs.ToString(CultureInfo.InvariantCulture) + " ms",
                ValueAccessibleName = "缓冲：" + bufferMs.ToString(CultureInfo.InvariantCulture) + " 毫秒",
                DecreaseLabel = "减少缓冲",
                IncreaseLabel = "增加缓冲",
                Enabled = true,
                CanDecrease = bufferMs > AudioProfile.MinBufferMs,
                CanIncrease = bufferMs < AudioProfile.MaxBufferMs,
            },
            Quality = new QualitySelectView
            {
                Label = QualityLabel,
                Description = QualityDescription(quality),
                AccessibleName = QualityAccessibleName,
                Value = quality,
                Options = new List<QualityOption>
                {
                    new QualityOption { Value = AudioProfile.QualityAuto, Label = "自动（推荐）" },
                    new QualityOption { Value = AudioProfile.QualityStable, Label = "稳定优先" },
                    new QualityOption { Value = AudioProfile.QualityLowLatency, Label = "低延迟" },
                },
                Enabled = true,
            },
            Note = AudioNote,
        };

        var outputDevices = new OutputDevicesView
        {
            Heading = OutputDevicesHeading,
            Description = OutputDevicesDescription,
            SearchLabel = OutputSearchLabel,
            SearchPlaceholder = OutputSearchPlaceholder,
            SearchAccessibleName = OutputSearchLabel,
            CountText = c.OutputDevices.Count.ToString(CultureInfo.InvariantCulture) + " 台可用",
            FilteredCountFormat = "{0} / {1} 台可用",
            EmptyText = OutputEmptyText,
            NoMatchText = OutputNoMatchText,
            ErrorText = string.IsNullOrEmpty(c.OutputDevicesError) ? "" : "读取输出设备失败：" + c.OutputDevicesError,
            Feedback = c.OutputFeedback ?? "",
            HasError = !string.IsNullOrEmpty(c.OutputDevicesError),
            Enabled = string.IsNullOrEmpty(c.OutputDevicesError) && c.OutputDevices.Count > 0,
        };
        foreach (OutputEndpointInfo candidate in c.OutputDevices)
        {
            string name = candidate.Name ?? "";
            string rate = candidate.SampleRate > 0
                ? " · " + (candidate.SampleRate / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kHz"
                : "";
            string meta = (candidate.IsDefault ? "系统默认输出" : "已连接") + rate;
            outputDevices.Devices.Add(new OutputDeviceOption
            {
                Id = candidate.Id ?? "",
                Name = name,
                Meta = meta,
                IsDefault = candidate.IsDefault,
                IsHeadphones = candidate.IsHeadphones,
                AccessibleName = (candidate.IsDefault ? "系统默认输出：" : "设为系统默认输出：") + name,
            });
        }

        return new ViewState
        {
            Rev = c.Rev,
            ElapsedMs = c.ElapsedMs,
            Theme = c.Theme,
            ThemePreference = c.ThemePreference,
            Title = AppTitle,
            Brand = BrandText,
            BrandSubtitle = BrandSubtitle,
            IconDataUri = c.IconDataUri ?? "",
            StateKey = stateKey,
            MainStatus = model.MainStatus,
            Tone = string.IsNullOrEmpty(model.Tone) ? "neutral" : model.Tone,
            DotPulse = model.Tone == "busy" && stateKey != "Stopping",
            StatusAccessibleName = statusAcc,
            Explanation = model.Explanation ?? "",
            OutputCaption = OutputCaption,
            Button = button,
            Alert = alert,
            Output = output,
            Device = device,
            Detail = detail,
            Footer = footer,
            FooterFeedback = c.FooterFeedback ?? new FooterFeedbackView { Visible = false, Title = "", Detail = "" },
            DetailFeedback = c.DetailFeedback ?? new DetailFeedbackView { Visible = false, Text = "" },
            StatusAnnouncement = model.MainStatus,
            Bridge = bridge,
            Audio = audio,
            OutputDevices = outputDevices,
            NowPlaying = c.NowPlaying,
        }; 
    }

    private static string QualityDescription(string quality)
    {
        return AudioProfile.NormalizeQuality(quality) switch
        {
            AudioProfile.QualityStable => "推荐 160 ms 缓冲，优先减少断音。",
            AudioProfile.QualityLowLatency => "推荐 60 ms 缓冲，优先降低延迟。",
            _ => "默认方案：推荐 120 ms 缓冲，仍可手动调整。",
        };
    }
}
