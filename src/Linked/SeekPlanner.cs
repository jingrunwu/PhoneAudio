namespace Linked;

// AMS has no absolute seek: RemoteCommand IDs 0-13 end at BookmarkTrack,
// and SkipForward (9) / SkipBackward (10) are single-byte commands with no
// parameter - how far one skip jumps is decided by the media app on the
// iPhone (verified against the AMS reference and the supported-command set
// this phone reports, which includes 9 and 10). Dragging the progress bar
// is therefore a closed loop: send one skip, measure how far playback
// actually moved, repeat until the remaining distance is within half a
// skip step. Best achievable precision is half the app's skip interval
// (for example +/-7.5 s when the app skips 15 s at a time).
internal enum SeekStep
{
    None,
    Forward,
    Backward,
}

internal static class SeekPlanner
{
    // Assumed skip interval before the first real jump is measured.
    public const double DefaultStepSeconds = 15;

    // Never chase a remainder smaller than this, even for tiny intervals.
    public const double MinToleranceSeconds = 1.5;

    public static double ClampTarget(double targetSeconds, double durationSeconds)
    {
        if (double.IsNaN(targetSeconds) || targetSeconds < 0) return 0;
        if (durationSeconds > 2 && targetSeconds > durationSeconds - 1)
        {
            // Stay inside the track: skipping past the end would roll into
            // the next song instead of landing at the end of this one.
            return durationSeconds - 1;
        }
        return targetSeconds;
    }

    public static double Tolerance(double stepSeconds)
    {
        double step = stepSeconds > 0 ? stepSeconds : DefaultStepSeconds;
        return Math.Max(MinToleranceSeconds, step / 2);
    }

    // One decision of the closed loop. deltaSeconds is target - current.
    // A skip is only sent when it is expected to land closer to the target
    // than staying put, which also prevents forward/backward oscillation
    // around the target.
    public static SeekStep Decide(
        double deltaSeconds,
        double stepForwardSeconds,
        double stepBackwardSeconds,
        bool canSkipForward,
        bool canSkipBackward)
    {
        if (deltaSeconds > Tolerance(stepForwardSeconds))
        {
            return canSkipForward ? SeekStep.Forward : SeekStep.None;
        }
        if (deltaSeconds < -Tolerance(stepBackwardSeconds))
        {
            return canSkipBackward ? SeekStep.Backward : SeekStep.None;
        }
        return SeekStep.None;
    }

    // Folds one measured jump into the running step estimate. Implausible
    // measurements (track change, app ignoring the skip, stale reads) keep
    // the previous estimate.
    public static double LearnStep(double previousStepSeconds, double measuredJumpSeconds)
    {
        double jump = Math.Abs(measuredJumpSeconds);
        if (jump < 1 || jump > 90) return previousStepSeconds;
        if (previousStepSeconds <= 0) return jump;
        // Trust the newest measurement most; apps use a fixed interval, so
        // this converges after one or two skips and then stays put.
        return previousStepSeconds * 0.35 + jump * 0.65;
    }
}
