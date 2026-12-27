using Linked;
using Xunit;

namespace PhoneAudio.UnitTests;

public sealed class ReceiverStatusBuilderTests
{
    private const string DetailPrefix = "仅 A2DP Sink · 不接收通话 / 麦克风";

    private static ReceiverStatus From(
        EngineSnapshot snapshot,
        UiLocalContext context = null)
    {
        return ReceiverStatusBuilder.From(snapshot, context ?? TestFacts.Context());
    }

    [Fact]
    public void Scan_in_progress_maps_to_scanning_with_no_enabled_action()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(),
            TestFacts.Context(hasDevice: false, scanCompleted: false, loading: true));

        Assert.Equal(ReceiverState.Scanning, status.State);
        Assert.Equal("Scanning", status.StateKey);
        Assert.Equal("正在查找 iPhone", status.MainStatus);
        Assert.Equal("neutral", status.Tone);
        Assert.False(status.ButtonEnabled);
        Assert.Equal("当前状态：正在查找 iPhone", status.StatusAccessibleName);
        Assert.Null(status.Alert);
    }

    [Fact]
    public void Completed_scan_without_a_phone_maps_to_no_device()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(),
            TestFacts.Context(hasDevice: false));

        Assert.Equal(ReceiverState.NoDevice, status.State);
        Assert.Equal("NoDevice", status.StateKey);
        Assert.Equal("未找到已配对 iPhone", status.MainStatus);
        Assert.False(status.ButtonEnabled);
        Assert.False(status.CanChangeSource);
        Assert.Equal("PhoneAudio · 未找到已配对 iPhone", status.TrayText);
        Assert.Equal("未找到已配对 iPhone", status.TrayStatus);
        Assert.Equal(
            "启用并接收 iPhone 声音，当前不可用。连接已配对的 iPhone 并开始接收它的媒体声音。",
            status.ButtonDescription);
    }

    [Fact]
    public void Ready_with_a_phone_maps_to_idle_and_enables_start()
    {
        ReceiverStatus status = From(TestFacts.Snapshot());

        Assert.Equal(ReceiverState.Idle, status.State);
        Assert.Equal("Idle", status.StateKey);
        Assert.Equal("待启用", status.MainStatus);
        Assert.True(status.ButtonEnabled);
        Assert.True(status.CanChangeSource);
        Assert.False(status.Enabled);
        Assert.Equal("PhoneAudio · 待启用", status.TrayText);
        Assert.Equal("待启用", status.TrayStatus);
        Assert.Equal(
            "启用并接收 iPhone 声音。连接已配对的 iPhone 并开始接收它的媒体声音。",
            status.ButtonDescription);
    }

    [Fact]
    public void Starting_a_disabled_sink_maps_to_starting()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: false),
            TestFacts.Context());

        Assert.Equal(ReceiverState.Starting, status.State);
        Assert.Equal("Starting", status.StateKey);
        Assert.Equal("正在启动接收", status.MainStatus);
        Assert.True(status.ButtonIsStop);
        Assert.Equal("停止接收", status.ButtonText);
        Assert.Equal("停止接收。iPhone 的连接也会随之断开。", status.ButtonDescription);
        Assert.False(status.CanChangeSource);
    }

    [Fact]
    public void Enabled_sink_maps_to_connecting()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: true),
            TestFacts.Context());

        Assert.Equal(ReceiverState.Connecting, status.State);
        Assert.Equal("Connecting", status.StateKey);
        Assert.Equal("正在连接 iPhone", status.MainStatus);
    }

    [Fact]
    public void Previously_connected_link_maps_to_reconnecting()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: true, reconnectAttempts: 1),
            TestFacts.Context(connectedSinceStart: true));

        Assert.Equal(ReceiverState.Reconnecting, status.State);
        Assert.Equal("Reconnecting", status.StateKey);
        Assert.Equal("正在重新连接 iPhone", status.MainStatus);
    }

    [Fact]
    public void Opened_link_without_capture_maps_to_connected_preparing()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: true, opened: true));

        Assert.Equal(ReceiverState.ConnectedPreparing, status.State);
        Assert.Equal("ConnectedPreparing", status.StateKey);
        Assert.Equal("已连接，正在准备音频", status.MainStatus);
    }

    [Fact]
    public void Opened_link_with_capture_maps_to_waiting_audio()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: true, opened: true, captureActive: true));

        Assert.Equal(ReceiverState.WaitingAudio, status.State);
        Assert.Equal("WaitingAudio", status.StateKey);
        Assert.Equal("等待播放声音", status.MainStatus);
    }

    [Fact]
    public void Streaming_audio_maps_to_receiving()
    {
        ReceiverStatus status = From(TestFacts.Snapshot(
            enabled: true, sinkEnabled: true, opened: true, captureActive: true, streaming: true));

        Assert.Equal(ReceiverState.Receiving, status.State);
        Assert.Equal("Receiving", status.StateKey);
        Assert.Equal("正在接收手机声音", status.MainStatus);
        Assert.Equal("receiving", status.Tone);
    }

    [Fact]
    public void Stop_request_maps_to_stopping_with_busy_button()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(enabled: true, sinkEnabled: true, stopRequested: true));

        Assert.Equal(ReceiverState.Stopping, status.State);
        Assert.Equal("Stopping", status.StateKey);
        Assert.Equal("正在停止…", status.MainStatus);
        Assert.True(status.ButtonEnabled);
        Assert.True(status.ButtonBusy);
        Assert.False(status.ButtonIsStop);
        Assert.Equal("正在停止接收。正在处理，请稍候。", status.ButtonDescription);
        Assert.True(status.Enabled);
    }

    [Fact]
    public void User_stopped_after_start_maps_to_stopped()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(),
            TestFacts.Context(everStarted: true, userStopped: true));

        Assert.Equal(ReceiverState.Stopped, status.State);
        Assert.Equal("Stopped", status.StateKey);
        Assert.Equal("已停止接收", status.MainStatus);
        Assert.Null(status.Alert);
    }

    [Fact]
    public void Engine_failure_wins_over_idle_and_uses_typed_copy()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(failure: new ReceiverFailure(ReceiverFailureKind.OpenTimeout, "raw")),
            TestFacts.Context());

        Assert.Equal(ReceiverState.Error, status.State);
        Assert.Equal("Error", status.StateKey);
        Assert.Equal("无法连接 iPhone", status.MainStatus);
        Assert.Equal("error", status.Tone);
        Assert.NotNull(status.Alert);
        Assert.True(status.Alert.IsError);
        Assert.Equal("连接 iPhone 超时", status.Alert.Title);
    }

    [Fact]
    public void User_stop_suppresses_an_engine_failure()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(failure: new ReceiverFailure(ReceiverFailureKind.OpenTimeout, null)),
            TestFacts.Context(everStarted: true, userStopped: true));

        Assert.Equal(ReceiverState.Stopped, status.State);
        Assert.Null(status.Alert);
    }

    [Theory]
    [InlineData(
        ReceiverFailureKind.ConnectionCreateFailed,
        "无法启动接收服务",
        "接收服务没有启动",
        "请在“详情”里点“刷新”确认 iPhone 仍在已配对列表中；仍失败时重新配对 iPhone。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.SinkEnableFailed,
        "无法启动接收服务",
        "接收服务没有启动",
        "请先在“详情”里点“刷新”再重试。若仍失败，请在 Windows“设置 → 蓝牙和设备”中重新配对 iPhone，然后重新打开 PhoneAudio。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.StateReadFailed,
        "无法检查连接状态",
        "无法检查 iPhone 的连接状态",
        "请在“详情”里点“刷新”后重试；若反复出现，请退出并重新打开 PhoneAudio。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.Disconnected,
        "连接已断开",
        "与 iPhone 的连接已断开",
        "请点“启用并接收”重新连接；如果希望断开后自动重试，请勾选页脚的“断线后自动重连”。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.OpenTimeout,
        "无法连接 iPhone",
        "连接 iPhone 超时",
        "请确认 iPhone 在附近、蓝牙已开启并已解锁，然后重试。若 iPhone 正在播放到别的设备，请先断开那边。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.OpenFailedStatus,
        "无法连接 iPhone",
        "连接 iPhone 失败",
        "请确认 iPhone 在附近并已开启蓝牙，解锁后重试。若仍失败，在“详情”里点“刷新”重新选择 iPhone。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.OpenFailedException,
        "无法连接 iPhone",
        "连接 iPhone 失败",
        "请确认 iPhone 在附近并已开启蓝牙，解锁后重试。若仍失败，在“详情”里点“刷新”重新选择 iPhone。",
        null,
        "None")]
    [InlineData(
        ReceiverFailureKind.InternalError,
        "接收意外停止",
        "接收过程中出现异常",
        "请先重试；仍失败时打开“详情”并保存日志，再重新打开 PhoneAudio。",
        null,
        "None")]
    public void Engine_failure_kinds_keep_their_existing_user_copy(
        ReceiverFailureKind kind,
        string headline,
        string title,
        string body,
        string actionLabel,
        string actionName)
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(failure: new ReceiverFailure(kind, "raw detail")),
            TestFacts.Context());

        Assert.Equal(ReceiverState.Error, status.State);
        Assert.Equal(headline, status.MainStatus);
        Assert.Equal("error", status.Tone);
        Assert.NotNull(status.Alert);
        Assert.True(status.Alert.IsError);
        Assert.Equal(title, status.Alert.Title);
        Assert.Equal(body, status.Alert.Body);
        Assert.Equal(actionLabel, status.Alert.ActionLabel);
        Assert.Equal(actionName, status.Alert.Action.ToString());
    }

    [Fact]
    public void Scan_failure_keeps_its_existing_error_copy()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(),
            TestFacts.Context(
                hasDevice: false,
                scanFailure: new ReceiverFailure(ReceiverFailureKind.ScanFailed, "boom")));

        Assert.Equal(ReceiverState.Error, status.State);
        Assert.Equal("无法检查已配对设备", status.MainStatus);
        Assert.NotNull(status.Alert);
        Assert.True(status.Alert.IsError);
        Assert.Equal("无法检查已配对设备", status.Alert.Title);
        Assert.Equal(
            "请在“详情”里点“刷新”重试；若仍失败，请在 Windows“设置 → 蓝牙和设备”中重新配对 iPhone。",
            status.Alert.Body);
        Assert.Equal("刷新", status.Alert.ActionLabel);
        Assert.Equal(UiAction.Refresh, status.Alert.Action);
    }

    [Fact]
    public void Scan_failure_wins_over_an_engine_failure()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(failure: new ReceiverFailure(ReceiverFailureKind.OpenTimeout, null)),
            TestFacts.Context(
                hasDevice: false,
                scanFailure: new ReceiverFailure(ReceiverFailureKind.ScanFailed, "boom")));

        Assert.Equal(ReceiverState.Error, status.State);
        Assert.Equal("无法检查已配对设备", status.MainStatus);
        Assert.Equal("无法检查已配对设备", status.Alert.Title);
    }

    [Fact]
    public void Reconnecting_reports_the_last_failed_attempt_as_an_alert()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(
                enabled: true,
                sinkEnabled: true,
                reconnectAttempts: 1,
                failure: new ReceiverFailure(ReceiverFailureKind.OpenTimeout, null)),
            TestFacts.Context(connectedSinceStart: true));

        Assert.Equal(ReceiverState.Reconnecting, status.State);
        Assert.Equal("busy", status.Tone);
        Assert.NotNull(status.Alert);
        Assert.True(status.Alert.IsError);
        Assert.Equal("最近一次尝试没有成功：连接 iPhone 超时", status.Alert.Title);
        Assert.Equal(
            "请确认 iPhone 在附近、蓝牙已开启并已解锁，然后重试。若 iPhone 正在播放到别的设备，请先断开那边。",
            status.Alert.Body);
    }

    [Theory]
    [InlineData(ReceiverFailureKind.ConnectionCreateFailed, "ignored", "无法创建 A2DP 接收连接（设备接口可能已不存在）。")]
    [InlineData(ReceiverFailureKind.SinkEnableFailed, "boom", "启用接收服务失败：boom")]
    [InlineData(ReceiverFailureKind.StateReadFailed, "boom", "读取连接状态失败：boom")]
    [InlineData(ReceiverFailureKind.Disconnected, "ignored", "连接已断开（自动重连已关闭）。请重新点击“启用并接收”。")]
    [InlineData(ReceiverFailureKind.OpenTimeout, "ignored", "打开连接超时（30 秒）。")]
    [InlineData(ReceiverFailureKind.OpenFailedStatus, "Denied", "打开连接失败：Denied。")]
    [InlineData(ReceiverFailureKind.OpenFailedException, "boom", "打开连接失败：boom")]
    [InlineData(ReceiverFailureKind.InternalError, "boom", "内部错误：boom")]
    public void Detail_extra_keeps_the_existing_raw_diagnostic_text(
        ReceiverFailureKind kind,
        string detail,
        string diagnostic)
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(failure: new ReceiverFailure(kind, detail)),
            TestFacts.Context());

        Assert.Equal(DetailPrefix + "\n上次错误：" + diagnostic, status.DetailExtra);
    }

    [Fact]
    public void Scan_failure_does_not_add_a_last_error_line()
    {
        ReceiverStatus status = From(
            TestFacts.Snapshot(),
            TestFacts.Context(scanFailure: new ReceiverFailure(ReceiverFailureKind.ScanFailed, "boom")));

        Assert.Equal(DetailPrefix, status.DetailExtra);
    }

    [Fact]
    public void Missing_default_output_raises_the_existing_output_warning()
    {
        ReceiverStatus status = From(TestFacts.Snapshot(noOutput: true));

        Assert.Equal(ReceiverState.Idle, status.State);
        Assert.Equal("未找到默认播放设备", status.OutputLine);
        Assert.Equal("error", status.OutputTone);
        Assert.NotNull(status.Alert);
        Assert.False(status.Alert.IsError);
        Assert.Equal("没有找到默认播放设备", status.Alert.Title);
        Assert.Equal("打开声音设置", status.Alert.ActionLabel);
        Assert.Equal(UiAction.OpenSoundSettings, status.Alert.Action);
        Assert.True(status.NeedsAttention);
        Assert.Equal("PhoneAudio · 需要处理：没有找到默认播放设备", status.TrayText);
        Assert.Equal("需要处理：没有找到默认播放设备", status.TrayStatus);
    }

    [Fact]
    public void Muted_bridge_output_raises_the_existing_warning()
    {
        var muted = TestFacts.Headphones with { Muted = true };
        ReceiverStatus status = From(TestFacts.Snapshot(output: muted, outputIsBridge: true));

        Assert.Equal("耳机 · 系统默认 · 已静音", status.OutputLine);
        Assert.Equal("warn", status.OutputTone);
        Assert.NotNull(status.Alert);
        Assert.Equal("电脑输出已静音", status.Alert.Title);
        Assert.Equal(
            "电脑声音被静音，所以你听不到手机媒体声音。请取消静音或调高音量。",
            status.Alert.Body);
        Assert.True(status.NeedsAttention);
    }

    [Fact]
    public void Near_zero_bridge_volume_raises_the_existing_warning()
    {
        var quiet = TestFacts.Headphones with { Volume = 0.005f };
        ReceiverStatus status = From(TestFacts.Snapshot(output: quiet, outputIsBridge: true));

        Assert.Equal("耳机 · 系统默认 · 音量过低", status.OutputLine);
        Assert.NotNull(status.Alert);
        Assert.Equal("电脑输出音量接近 0", status.Alert.Title);
        Assert.True(status.NeedsAttention);
    }

    [Fact]
    public void Non_bridge_output_does_not_raise_a_mute_warning()
    {
        var muted = TestFacts.Headphones with { Muted = true };
        ReceiverStatus status = From(TestFacts.Snapshot(output: muted, outputIsBridge: false));

        Assert.Equal("将使用 耳机 · 系统默认", status.OutputLine);
        Assert.Null(status.Alert);
        Assert.False(status.NeedsAttention);
    }

    [Fact]
    public void Error_state_surfaces_its_title_in_the_tray()
    {
        ReceiverStatus status = From(TestFacts.Snapshot(
            failure: new ReceiverFailure(ReceiverFailureKind.ConnectionCreateFailed, null)));

        Assert.Equal("PhoneAudio · 需要处理：接收服务没有启动", status.TrayText);
        Assert.Equal("需要处理：接收服务没有启动", status.TrayStatus);
    }

    [Theory]
    [InlineData("Scanning", "Scanning")]
    [InlineData("NoDevice", "NoDevice")]
    [InlineData("Idle", "Idle")]
    [InlineData("Starting", "Starting")]
    [InlineData("Connecting", "Connecting")]
    [InlineData("ConnectedPreparing", "ConnectedPreparing")]
    [InlineData("WaitingAudio", "WaitingAudio")]
    [InlineData("Receiving", "Receiving")]
    [InlineData("Reconnecting", "Reconnecting")]
    [InlineData("Error", "Error")]
    [InlineData("Stopped", "Stopped")]
    [InlineData("Stopping", "Stopping")]
    public void State_key_is_derived_from_the_typed_state(string stateName, string expected)
    {
        ReceiverState state = Enum.Parse<ReceiverState>(stateName);
        Assert.Equal(expected, ReceiverStateKey.For(state));
    }
}
