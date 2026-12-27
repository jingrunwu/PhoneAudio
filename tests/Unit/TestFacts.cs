using Linked;

namespace PhoneAudio.UnitTests;

internal static class TestFacts
{
    public static readonly AudioEndpointInfo Headphones = new(
        "render-1",
        "耳机",
        "Realtek",
        "耳机",
        true,
        false,
        1f,
        "媒体默认（Multimedia）");

    public static EngineSnapshot Snapshot(
        bool enabled = false,
        bool stopRequested = false,
        bool sinkEnabled = false,
        bool opened = false,
        bool openAttempting = false,
        bool captureActive = false,
        bool captureAttempting = false,
        bool streaming = false,
        string deviceName = "",
        string deviceId = "",
        bool autoReconnect = true,
        ReceiverFailure failure = null,
        AudioEndpointInfo output = null,
        bool outputIsBridge = false,
        string captureName = "",
        float level = 0f,
        float bufferMs = 0f,
        long bytes = 0,
        int reconnectAttempts = 0,
        bool noOutput = false)
    {
        return new EngineSnapshot(
            Enabled: enabled,
            StopRequested: stopRequested,
            SinkEnabled: sinkEnabled,
            Opened: opened,
            OpenAttempting: openAttempting,
            CaptureActive: captureActive,
            CaptureAttempting: captureAttempting,
            Streaming: streaming,
            DeviceName: deviceName,
            DeviceId: deviceId,
            AutoReconnect: autoReconnect,
            Failure: failure,
            Output: noOutput ? null : (output ?? Headphones),
            OutputIsBridge: outputIsBridge,
            CaptureName: captureName,
            Level: level,
            BufferMs: bufferMs,
            Bytes: bytes,
            ReconnectAttempts: reconnectAttempts);
    }

    public static UiLocalContext Context(
        bool hasDevice = true,
        bool scanCompleted = true,
        bool loading = false,
        bool everStarted = false,
        bool connectedSinceStart = false,
        bool userStopped = false,
        ReceiverFailure scanFailure = null)
    {
        var context = new UiLocalContext
        {
            LoadingDevices = loading,
            ScanCompletedOnce = scanCompleted,
            EverStarted = everStarted,
            ConnectedSinceStart = connectedSinceStart,
            UserStopped = userStopped,
            ScanFailure = scanFailure,
        };
        if (hasDevice)
        {
            context.Selected = new PhoneDevice("iPhone", "a2dp-id", "001122334455", true);
        }
        return context;
    }
}
