namespace Linked;

/// <summary>
/// Buffer and quality presets for the A2DP audio bridge. The quality choice is a prefill
/// preset only: it does not change the Bluetooth codec or ask Windows to negotiate one.
/// </summary>
internal static class AudioProfile
{
    // With rebuffering after underruns and clock-drift correction keeping the
    // level centred on the target, the low-latency preset can sit at 60 ms
    // and the manual floor at 40 ms without the old start/track-change
    // stutter. The preset only sizes the local jitter buffer; it does not
    // change the Bluetooth codec or the resample path.
    public const int MinBufferMs = 40;
    public const int MaxBufferMs = 240;
    public const int BufferStepMs = 20;
    public const int DefaultBufferMs = 120;
    public const int StableBufferMs = 160;
    public const int LowLatencyBufferMs = 60;

    public const string QualityAuto = "auto";
    public const string QualityStable = "stable";
    public const string QualityLowLatency = "low";

    public static string NormalizeQuality(string value)
    {
        if (string.Equals(value, QualityStable, StringComparison.OrdinalIgnoreCase)) return QualityStable;
        if (string.Equals(value, QualityLowLatency, StringComparison.OrdinalIgnoreCase)) return QualityLowLatency;
        return QualityAuto;
    }

    public static int NormalizeBuffer(int value)
    {
        if (value <= 0) return DefaultBufferMs;
        int clamped = Math.Clamp(value, MinBufferMs, MaxBufferMs);
        int steps = (int)Math.Round(clamped / (double)BufferStepMs, MidpointRounding.AwayFromZero);
        return Math.Clamp(steps * BufferStepMs, MinBufferMs, MaxBufferMs);
    }

    public static int RecommendedBufferMs(string quality) => NormalizeQuality(quality) switch
    {
        QualityStable => StableBufferMs,
        QualityLowLatency => LowLatencyBufferMs,
        _ => DefaultBufferMs,
    };
}
