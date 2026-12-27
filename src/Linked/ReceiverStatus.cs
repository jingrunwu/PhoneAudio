namespace Linked;

internal enum ReceiverState
{
    Scanning,
    NoDevice,
    Idle,
    Starting,
    Connecting,
    ConnectedPreparing,
    WaitingAudio,
    Receiving,
    Reconnecting,
    Error,
    Stopped,
    Stopping
}

internal enum UiAction
{
    None,
    Refresh,
    OpenSoundSettings,
    OpenBluetoothSettings
}

internal sealed record UiAlert(
    bool IsError,
    string Title,
    string Body,
    string ActionLabel,
    UiAction Action);

internal sealed record ReceiverStatus(
    ReceiverState State,
    string MainStatus,
    string Tone,                    // neutral | busy | receiving | error
    string ButtonText,
    bool ButtonEnabled,
    bool ButtonBusy,
    bool ButtonIsStop,
    string ButtonDescription,
    bool Enabled,                   // engine running or stopping: source locked
    bool CanChangeSource,
    string Explanation,
    string OutputLine,
    string OutputTone,              // primary | secondary | warn | error
    UiAlert Alert,
    bool NeedsAttention,
    string TrayText,
    string TrayStatus,
    string StatusAccessibleName,
    string DetailPairing,
    string DetailSink,
    string DetailConnection,
    string DetailStreaming,
    string DetailOutput,
    string DetailCapture,
    string DetailExtra)
{
    public string StateKey => ReceiverStateKey.For(State);
}

internal static class ReceiverStateKey
{
    public static string For(ReceiverState state)
    {
        return state switch
        {
            ReceiverState.Scanning => "Scanning",
            ReceiverState.NoDevice => "NoDevice",
            ReceiverState.Idle => "Idle",
            ReceiverState.Starting => "Starting",
            ReceiverState.Connecting => "Connecting",
            ReceiverState.ConnectedPreparing => "ConnectedPreparing",
            ReceiverState.WaitingAudio => "WaitingAudio",
            ReceiverState.Receiving => "Receiving",
            ReceiverState.Reconnecting => "Reconnecting",
            ReceiverState.Stopping => "Stopping",
            ReceiverState.Stopped => "Stopped",
            ReceiverState.Error => "Error",
            _ => "Idle"
        };
    }
}

internal sealed class UiLocalContext
{
    public bool LoadingDevices;
    public PhoneDevice Selected;
    public ReceiverFailure ScanFailure;
    public bool ScanCompletedOnce;
    public bool EverStarted;
    public bool ConnectedSinceStart;
    public bool UserStopped;
}

internal static class ReceiverStatusBuilder
{
    private readonly record struct FailureCopy(
        string Headline,
        string Title,
        string Body,
        string ActionLabel,
        UiAction Action);

    public static ReceiverStatus From(EngineSnapshot snap, UiLocalContext ctx)
    {
        bool hasDevice = ctx.Selected != null || !string.IsNullOrEmpty(snap.DeviceName);

        var output = snap.Output;
        bool bridge = snap.OutputIsBridge;
        bool noOutput = output == null;
        bool muted = bridge && output != null && output.Muted;
        bool lowVolume = bridge && output != null && !output.Muted && output.Volume < 0.01f;

        // ---- output texts
        string outputLine;
        string outputTone;
        if (noOutput)
        {
            outputLine = "未找到默认播放设备";
            outputTone = "error";
        }
        else
        {
            string suffix = muted ? " · 已静音" : lowVolume ? " · 音量过低" : "";
            if (!bridge)
            {
                outputLine = $"将使用 {output.Name} · 系统默认";
                outputTone = "primary";
            }
            else
            {
                outputLine = $"{output.Name} · 系统默认{suffix}";
                outputTone = muted || lowVolume ? "warn" : "primary";
            }
        }

        // ---- main state decision (priority order)
        ReceiverState state;
        string errorTitle = null;
        string errorBody = null;
        string errorActionLabel = null;
        UiAction errorAction = UiAction.None;
        string mainStatus;
        string tone;
        string explanation;
        UiAlert alert = null;

        if (ctx.ScanFailure != null && !snap.Enabled)
        {
            state = ReceiverState.Error;
            FailureCopy copy = MapFailure(ctx.ScanFailure);
            mainStatus = copy.Headline;
            errorTitle = copy.Title;
            errorBody = copy.Body;
            errorActionLabel = copy.ActionLabel;
            errorAction = copy.Action;
            tone = "error";
        }
        else if (!snap.Enabled && snap.Failure != null && !ctx.UserStopped)
        {
            state = ReceiverState.Error;
            FailureCopy copy = MapFailure(snap.Failure);
            mainStatus = copy.Headline;
            errorTitle = copy.Title;
            errorBody = copy.Body;
            errorActionLabel = copy.ActionLabel;
            errorAction = copy.Action;
            tone = "error";
        }
        else if (snap.StopRequested)
        {
            state = ReceiverState.Stopping;
            mainStatus = "正在停止…";
            tone = "busy";
        }
        else if (snap.Enabled)
        {
            if (snap.Streaming) { state = ReceiverState.Receiving; mainStatus = "正在接收手机声音"; tone = "receiving"; }
            else if (snap.Opened)
            {
                if (snap.CaptureActive) { state = ReceiverState.WaitingAudio; mainStatus = "等待播放声音"; tone = "busy"; }
                else { state = ReceiverState.ConnectedPreparing; mainStatus = "已连接，正在准备音频"; tone = "busy"; }
            }
            else if (ctx.ConnectedSinceStart && (snap.ReconnectAttempts > 0 || snap.SinkEnabled))
            {
                state = ReceiverState.Reconnecting; mainStatus = "正在重新连接 iPhone"; tone = "busy";
            }
            else if (!snap.SinkEnabled)
            {
                state = ReceiverState.Starting; mainStatus = "正在启动接收"; tone = "busy";
            }
            else
            {
                state = ReceiverState.Connecting; mainStatus = "正在连接 iPhone"; tone = "busy";
            }
        }
        else if (ctx.LoadingDevices || !ctx.ScanCompletedOnce)
        {
            state = ReceiverState.Scanning; mainStatus = "正在查找 iPhone"; tone = "neutral";
        }
        else if (!hasDevice)
        {
            state = ReceiverState.NoDevice; mainStatus = "未找到已配对 iPhone"; tone = "neutral";
        }
        else if (ctx.EverStarted && ctx.UserStopped)
        {
            state = ReceiverState.Stopped; mainStatus = "已停止接收"; tone = "neutral";
        }
        else
        {
            state = ReceiverState.Idle; mainStatus = "待启用"; tone = "neutral";
        }

        // ---- busy/disabled alerts that apply to several states
        if (alert == null && noOutput && state != ReceiverState.NoDevice && state != ReceiverState.Scanning)
        {
            alert = new UiAlert(false, "没有找到默认播放设备",
                "请连接耳机或扬声器，并在 Windows 声音设置中选择默认输出。", "打开声音设置", UiAction.OpenSoundSettings);
        }
        else if (alert == null && (muted || lowVolume))
        {
            alert = new UiAlert(false, muted ? "电脑输出已静音" : "电脑输出音量接近 0",
                muted ? "电脑声音被静音，所以你听不到手机媒体声音。请取消静音或调高音量。" : "请调高电脑输出音量，否则你可能听不到手机媒体声音。",
                "打开声音设置", UiAction.OpenSoundSettings);
        }

        bool engineRunning = snap.Enabled;
        if (errorTitle != null)
        {
            alert = new UiAlert(true, errorTitle, errorBody, errorActionLabel, errorAction);
        }
        else if (state == ReceiverState.Reconnecting && snap.Failure != null && !ctx.UserStopped)
        {
            FailureCopy copy = MapFailure(snap.Failure);
            alert = new UiAlert(true, "最近一次尝试没有成功：" + ShortReason(copy.Title), copy.Body, copy.ActionLabel, copy.Action);
        }

        // ---- button
        string buttonText;
        bool buttonEnabled;
        bool buttonBusy = false;
        bool buttonIsStop = false;
        if (state == ReceiverState.Stopping)
        {
            buttonText = "正在停止…"; buttonEnabled = true; buttonBusy = true;
        }
        else if (engineRunning)
        {
            buttonText = "停止接收"; buttonEnabled = true; buttonIsStop = true;
        }
        else
        {
            buttonText = "启用并接收"; buttonEnabled = hasDevice && !ctx.LoadingDevices;
        }

        // ---- explanation / next step
        explanation = state switch
        {
            ReceiverState.Scanning => "正在查找已配对的 iPhone…",
            ReceiverState.NoDevice => "还没有已配对的 iPhone。请先在 Windows“蓝牙和设备”中配对 iPhone，然后在“详情”里点“刷新”。",
            ReceiverState.Idle => "点击“启用并接收”开始接收 iPhone 的声音。",
            ReceiverState.Starting => "正在启动电脑端的接收服务。",
            ReceiverState.Connecting => snap.ReconnectAttempts > 0 ? "接收服务已启动，正在重试连接 iPhone。" : "接收服务已启动，正在连接 iPhone。",
            ReceiverState.ConnectedPreparing => "连接已打开，正在准备接收声音。",
            ReceiverState.WaitingAudio => "请在 iPhone 上播放音乐或视频；电脑会使用当前默认播放设备。",
            ReceiverState.Receiving => noOutput ? "声音来自 iPhone，但当前没有可用的默认播放设备。" : $"声音来自 iPhone，正在通过“{(output != null ? output.Name : "")}”播放。",
            ReceiverState.Reconnecting => "连接暂时中断，正在重新连接 iPhone。请确认 iPhone 在附近并已开启蓝牙。",
            ReceiverState.Error => "请按上方提示处理后重试。",
            ReceiverState.Stopped => "接收已停止。需要时点击“启用并接收”。",
            ReceiverState.Stopping => "正在结束接收，请稍候。",
            _ => ""
        };

        // ---- local detail facts
        string detailPairing = ctx.Selected != null
            ? $"{ctx.Selected.Name} · 已配对 · {(ctx.Selected.BluetoothConnected ? "扫描时蓝牙在线" : "扫描时未在线")}"
            : string.IsNullOrEmpty(snap.DeviceName) ? "未发现已配对的 iPhone" : $"{snap.DeviceName} · 已配对";
        string detailSink = snap.SinkEnabled ? "已启动（SinkEnabled=True）" : snap.Enabled ? "未启动" : "未启动";
        string detailConnection = snap.Opened ? "已打开（Opened=True）" : snap.OpenAttempting ? "正在打开…" : snap.Enabled ? "未打开（等待连接）" : "未打开";
        string detailStreaming = snap.Streaming ? "正在接收（Streaming=True）" : snap.CaptureAttempting ? "正在启动音频采集" : snap.CaptureActive ? "等待手机播放" : snap.Opened ? "正在准备音频" : "无音频流";
        string detailOutput = output == null
            ? "未找到默认播放设备"
            : $"{output.DisplayName} · {output.FormFactorLabel} · {(snap.OutputIsBridge ? "已桥接" : "尚未桥接")}";
        string detailCapture = !string.IsNullOrEmpty(snap.CaptureName) ? snap.CaptureName
            : snap.CaptureAttempting ? "正在打开采集端点…" : snap.Enabled && snap.Opened ? "查找中…" : "—";
        string failureDiagnostic = DiagnosticText(snap.Failure);
        string detailExtra = "仅 A2DP Sink · 不接收通话 / 麦克风" + (!string.IsNullOrEmpty(failureDiagnostic) ? "\n上次错误：" + failureDiagnostic : "");

        bool outputWarningActive = (muted || lowVolume || noOutput) && state != ReceiverState.NoDevice && state != ReceiverState.Scanning;
        bool needsAttention = (state == ReceiverState.Error) || (outputWarningActive && (engineRunning || state == ReceiverState.Idle || state == ReceiverState.Stopped));

        string trayText = "PhoneAudio · " + (needsAttention ? "需要处理：" + ShortTrayNeed(state, alert) : mainStatus);
        if (trayText.Length > 63) trayText = trayText.Substring(0, 63);
        string trayStatus;
        if (needsAttention)
        {
            const string prefix = "PhoneAudio · ";
            string text = trayText ?? "";
            if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text.Substring(prefix.Length);
            trayStatus = !string.IsNullOrWhiteSpace(text) ? text : (mainStatus ?? "");
        }
        else
        {
            trayStatus = mainStatus ?? "";
        }

        string buttonAccessibleName;
        if (state == ReceiverState.Stopping) buttonAccessibleName = "正在停止接收";
        else if (engineRunning) buttonAccessibleName = "停止接收";
        else if (buttonEnabled) buttonAccessibleName = "启用并接收 iPhone 声音";
        else buttonAccessibleName = "启用并接收 iPhone 声音，当前不可用";

        string buttonAction = buttonBusy
            ? "正在处理，请稍候。"
            : buttonIsStop
                ? "停止接收。iPhone 的连接也会随之断开。"
                : "连接已配对的 iPhone 并开始接收它的媒体声音。";
        string buttonDescription = buttonIsStop && !buttonBusy
            ? buttonAction
            : (buttonAccessibleName ?? buttonText ?? "") + "。" + buttonAction;

        string statusAccessibleName = "当前状态：" + mainStatus;

        return new ReceiverStatus(
            State: state,
            MainStatus: mainStatus,
            Tone: tone,
            ButtonText: buttonText,
            ButtonEnabled: buttonEnabled,
            ButtonBusy: buttonBusy,
            ButtonIsStop: buttonIsStop,
            ButtonDescription: buttonDescription,
            Enabled: engineRunning || state == ReceiverState.Stopping,
            CanChangeSource: !engineRunning && state != ReceiverState.Stopping && !ctx.LoadingDevices && hasDevice,
            Explanation: explanation,
            OutputLine: outputLine,
            OutputTone: outputTone,
            Alert: alert,
            NeedsAttention: needsAttention,
            TrayText: trayText,
            TrayStatus: trayStatus,
            StatusAccessibleName: statusAccessibleName,
            DetailPairing: detailPairing,
            DetailSink: detailSink,
            DetailConnection: detailConnection,
            DetailStreaming: detailStreaming,
            DetailOutput: detailOutput,
            DetailCapture: detailCapture,
            DetailExtra: detailExtra);
    }

    private static string ShortTrayNeed(ReceiverState state, UiAlert alert)
    {
        if (alert != null) return alert.IsError ? ShortReason(alert.Title) : alert.Title;
        return state == ReceiverState.Error ? "接收出错" : "需要注意";
    }

    private static string ShortReason(string title)
    {
        if (string.IsNullOrEmpty(title)) return "需要处理";
        if (title.StartsWith("最近一次尝试没有成功：", StringComparison.Ordinal)) return title.Substring("最近一次尝试没有成功：".Length);
        return title;
    }

    private static FailureCopy MapFailure(ReceiverFailure failure)
    {
        switch (failure.Kind)
        {
            case ReceiverFailureKind.ScanFailed:
                return new FailureCopy(
                    "无法检查已配对设备",
                    "无法检查已配对设备",
                    "请在“详情”里点“刷新”重试；若仍失败，请在 Windows“设置 → 蓝牙和设备”中重新配对 iPhone。",
                    "刷新", UiAction.Refresh);
            case ReceiverFailureKind.OpenTimeout:
                return new FailureCopy(
                    "无法连接 iPhone", "连接 iPhone 超时",
                    "请确认 iPhone 在附近、蓝牙已开启并已解锁，然后重试。若 iPhone 正在播放到别的设备，请先断开那边。",
                    null, UiAction.None);
            case ReceiverFailureKind.OpenFailedStatus:
            case ReceiverFailureKind.OpenFailedException:
                return new FailureCopy(
                    "无法连接 iPhone", "连接 iPhone 失败",
                    "请确认 iPhone 在附近并已开启蓝牙，解锁后重试。若仍失败，在“详情”里点“刷新”重新选择 iPhone。",
                    null, UiAction.None);
            case ReceiverFailureKind.SinkEnableFailed:
                return new FailureCopy(
                    "无法启动接收服务", "接收服务没有启动",
                    "请先在“详情”里点“刷新”再重试。若仍失败，请在 Windows“设置 → 蓝牙和设备”中重新配对 iPhone，然后重新打开 PhoneAudio。",
                    null, UiAction.None);
            case ReceiverFailureKind.ConnectionCreateFailed:
                return new FailureCopy(
                    "无法启动接收服务", "接收服务没有启动",
                    "请在“详情”里点“刷新”确认 iPhone 仍在已配对列表中；仍失败时重新配对 iPhone。",
                    null, UiAction.None);
            case ReceiverFailureKind.StateReadFailed:
                return new FailureCopy(
                    "无法检查连接状态", "无法检查 iPhone 的连接状态",
                    "请在“详情”里点“刷新”后重试；若反复出现，请退出并重新打开 PhoneAudio。",
                    null, UiAction.None);
            case ReceiverFailureKind.Disconnected:
                return new FailureCopy(
                    "连接已断开", "与 iPhone 的连接已断开",
                    "请点“启用并接收”重新连接；如果希望断开后自动重试，请勾选页脚的“断线后自动重连”。",
                    null, UiAction.None);
            case ReceiverFailureKind.InternalError:
                return new FailureCopy(
                    "接收意外停止", "接收过程中出现异常",
                    "请先重试；仍失败时打开“详情”并保存日志，再重新打开 PhoneAudio。",
                    null, UiAction.None);
            default:
                return new FailureCopy(
                    "接收意外停止", "接收过程中出现错误",
                    "请先重试；仍失败时打开“详情”查看原文，并保存日志。",
                    null, UiAction.None);
        }
    }

    private static string DiagnosticText(ReceiverFailure failure)
    {
        if (failure == null) return null;
        string detail = failure.Detail ?? "";
        return failure.Kind switch
        {
            ReceiverFailureKind.ConnectionCreateFailed => "无法创建 A2DP 接收连接（设备接口可能已不存在）。",
            ReceiverFailureKind.SinkEnableFailed => "启用接收服务失败：" + detail,
            ReceiverFailureKind.StateReadFailed => "读取连接状态失败：" + detail,
            ReceiverFailureKind.Disconnected => "连接已断开（自动重连已关闭）。请重新点击“启用并接收”。",
            ReceiverFailureKind.OpenTimeout => "打开连接超时（30 秒）。",
            ReceiverFailureKind.OpenFailedStatus => "打开连接失败：" + detail + "。",
            ReceiverFailureKind.OpenFailedException => "打开连接失败：" + detail,
            ReceiverFailureKind.InternalError => "内部错误：" + detail,
            _ => null
        };
    }
}
