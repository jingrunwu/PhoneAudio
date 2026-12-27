using Linked;
using Xunit;

namespace PhoneAudio.UnitTests;

// AMS seek is a closed loop over SkipForward/SkipBackward (no absolute
// position command exists), so the planner must converge without
// oscillating and must respect the app's measured skip interval.
public sealed class SeekPlannerTests
{
    [Fact]
    public void FarAhead_SkipsForward()
    {
        Assert.Equal(SeekStep.Forward, SeekPlanner.Decide(60, 15, 15, true, true));
    }

    [Fact]
    public void FarBehind_SkipsBackward()
    {
        Assert.Equal(SeekStep.Backward, SeekPlanner.Decide(-60, 15, 15, true, true));
    }

    [Fact]
    public void WithinHalfStep_StaysPut()
    {
        // 15 s interval: landing within +/-7.5 s is the best possible.
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(7, 15, 15, true, true));
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(-7, 15, 15, true, true));
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(0, 15, 15, true, true));
    }

    [Fact]
    public void JustBeyondHalfStep_SkipsOnce()
    {
        Assert.Equal(SeekStep.Forward, SeekPlanner.Decide(8, 15, 15, true, true));
        Assert.Equal(SeekStep.Backward, SeekPlanner.Decide(-8, 15, 15, true, true));
    }

    [Fact]
    public void UnsupportedDirection_NeverSkips()
    {
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(120, 15, 15, canSkipForward: false, canSkipBackward: true));
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(-120, 15, 15, canSkipForward: true, canSkipBackward: false));
    }

    [Fact]
    public void SmallInterval_TightensTolerance()
    {
        // A 10 s interval should chase a 6 s remainder but not a 4 s one.
        Assert.Equal(SeekStep.Forward, SeekPlanner.Decide(6, 10, 10, true, true));
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(4, 10, 10, true, true));
    }

    [Fact]
    public void UnknownStep_UsesDefaultInterval()
    {
        Assert.Equal(SeekStep.None, SeekPlanner.Decide(7, 0, 0, true, true));
        Assert.Equal(SeekStep.Forward, SeekPlanner.Decide(30, 0, 0, true, true));
    }

    [Fact]
    public void ClampTarget_StaysInsideTrack()
    {
        Assert.Equal(0, SeekPlanner.ClampTarget(-5, 200));
        Assert.Equal(199, SeekPlanner.ClampTarget(200, 200));
        Assert.Equal(199, SeekPlanner.ClampTarget(500, 200));
        Assert.Equal(42, SeekPlanner.ClampTarget(42, 200));
        Assert.Equal(0, SeekPlanner.ClampTarget(double.NaN, 200));
    }

    [Fact]
    public void LearnStep_ConvergesToMeasuredInterval()
    {
        double step = SeekPlanner.LearnStep(0, 15);
        Assert.Equal(15, step);
        step = SeekPlanner.LearnStep(step, 15);
        Assert.Equal(15, step, precision: 6);
        // Implausible jumps (ignored skip / track change) are rejected.
        Assert.Equal(15, SeekPlanner.LearnStep(15, 0.2));
        Assert.Equal(15, SeekPlanner.LearnStep(15, 300));
    }

    [Fact]
    public void ClosedLoop_ConvergesWithinHalfStep()
    {
        // Simulate a 15 s-interval app: from 20 s to a 170 s target.
        double position = 20;
        double step = 0;
        for (int i = 0; i < 40; i++)
        {
            SeekStep next = SeekPlanner.Decide(170 - position, step, step, true, true);
            if (next == SeekStep.None) break;
            position += next == SeekStep.Forward ? 15 : -15;
            step = SeekPlanner.LearnStep(step, 15);
        }
        Assert.True(Math.Abs(170 - position) <= 7.5, $"landed at {position}");
    }
}
