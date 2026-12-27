using System.Collections.Generic;

namespace Linked;

// Host -> JS view model for the production web shell. Every visible string is decided by the
// host (the ReceiverStatusBuilder output plus host-owned chrome text); app.js only renders these
// fields, it contains no state mapping of its own. Nullable members are serialized as null on purpose.

internal sealed class ViewState
{
    public long Rev { get; set; }
    public long ElapsedMs { get; set; }
    public string Theme { get; set; }                 // light | dark
    public string ThemePreference { get; set; }       // auto | light | dark
    public string Title { get; set; }                 // PhoneAudio — iPhone 音频接收
    public string Brand { get; set; }
    public string BrandSubtitle { get; set; }
    public string IconDataUri { get; set; }
    public string StateKey { get; set; }              // Scanning .. Stopping / Error
    public string MainStatus { get; set; }
    public string Tone { get; set; }                  // neutral | busy | receiving | error
    public bool DotPulse { get; set; }
    public string StatusAccessibleName { get; set; }  // 当前状态：…
    public string Explanation { get; set; }
    public string OutputCaption { get; set; }
    public ButtonView Button { get; set; }
    public AlertView Alert { get; set; }
    public OutputView Output { get; set; }
    public DeviceView Device { get; set; }
    public DetailView Detail { get; set; }
    public FooterView Footer { get; set; }
    public FooterFeedbackView FooterFeedback { get; set; }
    public DetailFeedbackView DetailFeedback { get; set; }
    public string StatusAnnouncement { get; set; }
    public BridgeView Bridge { get; set; }
    public AudioSettingsView Audio { get; set; }
    public OutputDevicesView OutputDevices { get; set; }
    public NowPlayingView NowPlaying { get; set; }
}

// AMS now-playing + transport capability. Null/absent means AMS is not
// connected; the page then shows the empty state and disables transport.
// AMS provides no artwork; ArtworkDataUri is filled by the optional
// online lookup (ArtworkLookup) or stays null for the placeholder.
internal sealed class NowPlayingView
{
    public string Title { get; set; }
    public string Artist { get; set; }
    public string Album { get; set; }
    public string ArtworkDataUri { get; set; }
    public double ElapsedSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public bool IsPlaying { get; set; }
    public bool CanPrevious { get; set; }
    public bool CanNext { get; set; }
    public bool CanPlayPause { get; set; }
    // True when the player advertises AMS SkipForward/SkipBackward and the
    // duration is known, so the progress bar can be dragged (closed-loop
    // seek in AmsClient; AMS itself has no absolute position command).
    public bool CanSeek { get; set; }
}

internal sealed class ButtonView
{
    public string Text { get; set; }
    public bool Enabled { get; set; }
    public bool Busy { get; set; }
    public bool IsStop { get; set; }
    public string Kind { get; set; }                  // primary | danger | busy
    public string AccessibleName { get; set; }        // visible text (contract UIA decision)
    public string Description { get; set; }           // old descriptive name + action description
}

internal sealed class AlertView
{
    public bool Visible { get; set; }
    public bool IsError { get; set; }
    public string Tone { get; set; }                  // warning | error
    public string Title { get; set; }
    public string Body { get; set; }
    public string ActionLabel { get; set; }
    public string Action { get; set; }                // refresh | soundSettings | bluetoothSettings | null
    public string AccessibleName { get; set; }
    public string Description { get; set; }
    public string ActionDescription { get; set; }
}

internal sealed class OutputView
{
    public string Caption { get; set; }
    public bool Visible { get; set; }
    public string Line { get; set; }
    public string Tone { get; set; }                  // primary | secondary | warn | error
    public string AccessibleName { get; set; }        // 电脑输出设备：…
}

internal sealed class DeviceOption
{
    public string Value { get; set; }
    public string Label { get; set; }
}

internal sealed class DeviceView
{
    public string Caption { get; set; }
    public bool ComboVisible { get; set; }
    public bool ComboEnabled { get; set; }
    public List<DeviceOption> Options { get; set; } = new();
    public string Selected { get; set; }
    public string ReadOnlyText { get; set; }
    public string ReadOnlyAccessibleName { get; set; }
    public string AccessibleName { get; set; }
    public string Description { get; set; }
    public bool RefreshEnabled { get; set; }
    public string RefreshText { get; set; }
    public string RefreshAccessibleName { get; set; }
    public string RefreshDescription { get; set; }
}

internal sealed class DetailRow
{
    public string Label { get; set; }
    public string Value { get; set; }
    public string Tone { get; set; }                  // normal | warn | error
}

internal sealed class MeterView
{
    public bool Visible { get; set; }
    public string Caption { get; set; }
    public double Value { get; set; }                 // 0..1
    public bool Signal { get; set; }
    public string LevelText { get; set; }
    public string Stats { get; set; }
    public string AccessibleName { get; set; }
}

internal sealed class LogsView
{
    public string Heading { get; set; }
    public string ButtonText { get; set; }
    public string ButtonAccessibleName { get; set; }
    public string ButtonDescription { get; set; }
    public string Text { get; set; }
    public string EmptyText { get; set; }
    public string AccessibleName { get; set; }
    public string Description { get; set; }
    public string Hint { get; set; }
    public int Count { get; set; }
    public bool HasEntries { get; set; }
}

internal sealed class CheckView
{
    public bool Checked { get; set; }
    public string Label { get; set; }
    public string Description { get; set; }
    public bool Enabled { get; set; } = true;
}

internal sealed class HideView
{
    public string Text { get; set; }
    public string AccessibleName { get; set; }
    public string Description { get; set; }
}

internal sealed class DetailView
{
    public bool Expanded { get; set; }
    public string HeaderText { get; set; }
    public string HeaderRight { get; set; }           // 最近事件 N 条 (always shown while count is known)
    public string HeaderAccessibleName { get; set; }
    public string HeaderDescription { get; set; }
    public string RegionAccessibleName { get; set; }
    public string SourceCaption { get; set; }
    public List<DetailRow> Rows { get; set; } = new();
    public string Extra { get; set; }
    public MeterView Meter { get; set; }
    public LogsView Logs { get; set; }
}

internal sealed class FooterView
{
    public CheckView AutoReconnect { get; set; }
    public CheckView AutoConnect { get; set; }
    public CheckView StartWithWindows { get; set; }
    public CheckView OnlineArtwork { get; set; }
    public HideView Hide { get; set; }
}

internal sealed class FooterFeedbackView
{
    public bool Visible { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
}

internal sealed class DetailFeedbackView
{
    public bool Visible { get; set; }
    public string Text { get; set; }
}

/// <summary>Hero / bridge summary card fields: iPhone source, output device and live meter stats.</summary>
internal sealed class BridgeView
{
    public string SourceName { get; set; }            // selected iPhone name, else 未选择 iPhone / 未找到 iPhone
    public string SourceMeta { get; set; }            // iPhone 音源 · 蓝牙已连接 | 蓝牙未连接 | 等待选择
    public string OutputName { get; set; }            // short output name, else 未找到输出
    public string OutputMeta { get; set; }            // 系统默认输出 | 未找到默认播放设备
    public double Level { get; set; }                 // same 0..1 value as the meter
    public bool Signal { get; set; }
    public string LevelText { get; set; }             // 有信号 | 信号很弱 | 无信号
    public string BufferText { get; set; }            // e.g. 36 ms, or — while not streaming
    public string BytesText { get; set; }             // e.g. 1.5 MB
    public string ReconnectText { get; set; }         // e.g. 0 次
    public string StatusAccessibleName { get; set; }  // same as ViewState.StatusAccessibleName
    public string MeterAccessibleName { get; set; }   // 手机音频电平
}

internal sealed class AudioSettingsView
{
    public string Heading { get; set; }
    public string Kicker { get; set; }
    public BufferStepperView Buffer { get; set; }
    public QualitySelectView Quality { get; set; }
    public string Note { get; set; }
}

internal sealed class BufferStepperView
{
    public string Label { get; set; }
    public string Description { get; set; }
    public string ValueText { get; set; }
    public string ValueAccessibleName { get; set; }
    public string DecreaseLabel { get; set; }
    public string IncreaseLabel { get; set; }
    public bool Enabled { get; set; } = true;
    public bool CanDecrease { get; set; }
    public bool CanIncrease { get; set; }
}

internal sealed class QualitySelectView
{
    public string Label { get; set; }
    public string Description { get; set; }
    public string AccessibleName { get; set; }
    public string Value { get; set; }
    public List<QualityOption> Options { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

internal sealed class QualityOption
{
    public string Value { get; set; }
    public string Label { get; set; }
}

internal sealed class OutputDevicesView
{
    public string Heading { get; set; }
    public string Description { get; set; }
    public string SearchLabel { get; set; }
    public string SearchPlaceholder { get; set; }
    public string SearchAccessibleName { get; set; }
    public string CountText { get; set; }
    public string FilteredCountFormat { get; set; }
    public string EmptyText { get; set; }
    public string NoMatchText { get; set; }
    public string ErrorText { get; set; }
    public string Feedback { get; set; }
    public bool HasError { get; set; }
    public bool Enabled { get; set; }
    public List<OutputDeviceOption> Devices { get; set; } = new();
}

internal sealed class OutputDeviceOption
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Meta { get; set; }
    public bool IsDefault { get; set; }
    public bool IsHeadphones { get; set; }
    public string AccessibleName { get; set; }
}

internal sealed class ViewMessage
{
    public string Type { get; set; } = "view";
    public ViewState State { get; set; }
}

internal sealed class FocusMessage
{
    public string Type { get; set; } = "focus";
    public string Target { get; set; }
}
