using System;
using System.Collections.Generic;
using Linked;
using NAudio.Wave;
using Xunit;

namespace PhoneAudio.UnitTests;

public sealed class AudioBufferingTests
{
    /// <summary>Mono 1000 Hz fake jitter buffer: 1 frame == 1 ms.</summary>
    private sealed class FakeBuffer : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(1000, 1);
        public int AvailableFrames { get; private set; }
        public int NextValue = 1000;
        public int ConsumedFrames { get; private set; }
        public int ClearCount { get; private set; }

        public void Add(int frames) => AvailableFrames += frames;

        public void Clear()
        {
            AvailableFrames = 0;
            ClearCount++;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = Math.Min(count, AvailableFrames);
            for (int i = 0; i < frames; i++)
                buffer[offset + i] = NextValue++ / 1000f;
            AvailableFrames -= frames;
            ConsumedFrames += frames;
            return frames;
        }
    }

    private sealed class GateHarness
    {
        public readonly FakeBuffer Buffer = new FakeBuffer();
        public readonly List<RebufferGateSampleProvider.ReleaseInfo> Releases =
            new List<RebufferGateSampleProvider.ReleaseInfo>();
        public readonly List<RebufferGateSampleProvider.UnderrunInfo> Underruns =
            new List<RebufferGateSampleProvider.UnderrunInfo>();
        public readonly List<RebufferGateSampleProvider.TrimInfo> Trims =
            new List<RebufferGateSampleProvider.TrimInfo>();
        public double Now;
        public readonly RebufferGateSampleProvider Gate;

        public GateHarness(double targetMs = 60)
        {
            Gate = new RebufferGateSampleProvider(
                Buffer,
                () => Buffer.AvailableFrames,
                () => Buffer.AvailableFrames,
                targetMs,
                Releases.Add,
                Underruns.Add,
                Trims.Add,
                Buffer.Clear,
                () => Now);
        }

        public float[] Read(int frames)
        {
            var buffer = new float[frames];
            int read = Gate.Read(buffer, 0, frames);
            Assert.Equal(frames, read);
            return buffer;
        }

        public void ReleaseInitial()
        {
            Buffer.Add(60);
            Read(10);
            Assert.True(Gate.IsPlaying);
        }
    }

    [Fact]
    public void Gate_holds_until_target_then_releases_with_fade_in()
    {
        var h = new GateHarness();
        h.Buffer.Add(59);

        float[] held = h.Read(10);
        Assert.False(h.Gate.IsPlaying);
        Assert.All(held, sample => Assert.Equal(0f, sample));
        Assert.Equal(0, h.Buffer.ConsumedFrames);

        h.Buffer.Add(1);
        float[] released = h.Read(10);
        Assert.True(h.Gate.IsPlaying);
        Assert.Single(h.Releases);
        Assert.Equal(60, h.Releases[0].RequiredMs);
        Assert.Equal("initial", h.Releases[0].Reason);
        // 5 ms fade-in, then bit-exact pass-through of the source sequence.
        Assert.True(released[0] > 0f && released[0] < 0.1f); // raised-cosine first step
        Assert.True(released[0] < released[1]);
        Assert.True(released[1] < released[2]);
        Assert.Equal(1.005f, released[5]);
        Assert.Equal(1.009f, released[9]);
    }

    [Fact]
    public void First_underrun_rebuffers_to_half_target_then_repeat_to_full()
    {
        var h = new GateHarness();
        h.ReleaseInitial();
        h.Buffer.Add(100);
        h.Now = 11; // stable playback: the next underrun is a first offence

        while (h.Buffer.AvailableFrames >= 10) h.Read(10);
        h.Read(10); // underrun: nothing left
        Assert.False(h.Gate.IsPlaying);
        Assert.Single(h.Underruns);
        Assert.Equal(30, h.Underruns[0].RequiredMs);
        Assert.Equal(1, h.Underruns[0].ConsecutiveRebuffers);

        h.Buffer.Add(29);
        Assert.All(h.Read(10), sample => Assert.Equal(0f, sample));
        Assert.False(h.Gate.IsPlaying);

        h.Buffer.Add(1);
        h.Read(10);
        Assert.True(h.Gate.IsPlaying);
        Assert.Equal(30, h.Releases[h.Releases.Count - 1].RequiredMs);
        Assert.Equal("underrun", h.Releases[h.Releases.Count - 1].Reason);

        // Drain again immediately: a repeat underrun demands the full target.
        while (h.Buffer.AvailableFrames >= 10) h.Read(10);
        h.Read(10);
        Assert.Equal(2, h.Underruns.Count);
        Assert.Equal(60, h.Underruns[1].RequiredMs);
        Assert.Equal(2, h.Underruns[1].ConsecutiveRebuffers);

        h.Buffer.Add(59);
        h.Read(10);
        Assert.False(h.Gate.IsPlaying);
        h.Buffer.Add(1);
        h.Read(10);
        Assert.True(h.Gate.IsPlaying);
    }

    [Fact]
    public void Long_hold_clears_stale_residue_and_requires_full_target()
    {
        var h = new GateHarness();
        h.ReleaseInitial();

        // Leave a 4-frame tail, then underrun on a 10-frame pull.
        h.Buffer.Add(4);
        while (h.Buffer.AvailableFrames > 14) h.Read(10);
        h.Read(10);
        Assert.Equal(4, h.Buffer.AvailableFrames);
        float[] tail = h.Read(10);
        Assert.False(h.Gate.IsPlaying);
        Assert.Equal(0f, tail[3]); // faded out, no click into silence
        Assert.All(tail.AsSpan(4).ToArray(), sample => Assert.Equal(0f, sample));

        // Residue from the previous track arrives, then a long pause.
        h.Buffer.Add(10);
        h.Now += 0.9;
        Assert.All(h.Read(10), sample => Assert.Equal(0f, sample));
        Assert.Equal(1, h.Buffer.ClearCount);
        Assert.Equal(0, h.Buffer.AvailableFrames);

        // Resume needs the full cushion, not the half-target rebuffer.
        h.Buffer.Add(59);
        h.Read(10);
        Assert.False(h.Gate.IsPlaying);
        h.Buffer.Add(1);
        h.Read(10);
        Assert.True(h.Gate.IsPlaying);
        Assert.Equal(60, h.Releases[h.Releases.Count - 1].RequiredMs);
        Assert.Equal("resume", h.Releases[h.Releases.Count - 1].Reason);
    }

    [Fact]
    public void Backlog_is_trimmed_toward_the_target()
    {
        var h = new GateHarness();
        h.Buffer.Add(1000); // 1000 ms at 1000 Hz

        h.Read(10);

        Assert.Single(h.Trims);
        Assert.Equal(880, h.Trims[0].DiscardedMs);
        Assert.Equal(120, h.Trims[0].KeepMs);
        Assert.True(h.Gate.IsPlaying);
        Assert.Equal(110, h.Buffer.AvailableFrames);
    }

    [Fact]
    public void Drift_controller_deadband_keeps_ratio_at_one()
    {
        var controller = new DriftController();
        for (int i = 0; i < 100; i++)
            controller.Update(65, 60, 0.1, playing: true);
        Assert.Equal(1.0, controller.Ratio);
    }

    [Fact]
    public void Drift_controller_speeds_up_above_target_and_caps_at_a_tenth_percent()
    {
        var controller = new DriftController();
        for (int i = 0; i < 200; i++)
            controller.Update(560, 60, 0.1, playing: true);
        Assert.True(controller.Ratio > 1.0009);
        Assert.True(controller.Ratio <= 1.001);
    }

    [Fact]
    public void Drift_controller_slows_down_below_target()
    {
        var controller = new DriftController();
        for (int i = 0; i < 200; i++)
            controller.Update(10, 60, 0.1, playing: true);
        Assert.True(controller.Ratio < 0.9997);
        Assert.True(controller.Ratio >= 0.999);
    }

    [Fact]
    public void Drift_controller_slews_and_relaxes_when_not_playing()
    {
        var controller = new DriftController();
        double ratio = controller.Update(560, 60, 0.01, playing: true);
        Assert.True(ratio > 1.0 && ratio <= 1.0000021);

        controller.SetRatio(1.001);
        for (int i = 0; i < 20; i++)
            controller.Update(60, 60, 0.5, playing: false);
        Assert.Equal(1.0, controller.Ratio, 6);
    }

    private sealed class SineSource : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);
        private long _frame;

        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                buffer[offset + i] = (float)Math.Sin(
                    2 * Math.PI * 1000 * _frame / 44100.0);
                _frame++;
            }
            return count;
        }
    }

    private static float[] ReadAll(ISampleProvider provider, int frames)
    {
        var output = new float[frames];
        int done = 0;
        while (done < frames)
        {
            int chunk = Math.Min(441, frames - done);
            int read = provider.Read(output, done, chunk);
            Assert.Equal(chunk, read);
            done += read;
        }
        return output;
    }

    [Fact]
    public void Drift_provider_is_bit_exact_at_ratio_one()
    {
        var provider = new DriftCorrectionSampleProvider(
            new SineSource(), () => 60, () => 60, () => true);

        float[] output = ReadAll(provider, 44100);

        for (int i = 0; i < output.Length; i++)
        {
            float expected = (float)Math.Sin(2 * Math.PI * 1000 * i / 44100.0);
            Assert.Equal(expected, output[i]);
        }
    }

    [Theory]
    [InlineData(1.001, 560, 60)]
    [InlineData(0.999, 0, 200)]
    public void Drift_provider_interpolates_transparently_at_correction_cap(
        double ratio, double bufferedMs, double targetMs)
    {
        var controller = new DriftController();
        controller.SetRatio(ratio);
        var provider = new DriftCorrectionSampleProvider(
            new SineSource(), () => bufferedMs, () => targetMs, () => true, controller);

        float[] output = ReadAll(provider, 44100);

        double errorSquares = 0;
        double maxDelta = 0;
        int measured = 0;
        for (int i = 100; i < output.Length; i++)
        {
            double expected = Math.Sin(2 * Math.PI * 1000 * (i * ratio) / 44100.0);
            double error = output[i] - expected;
            errorSquares += error * error;
            measured++;
            maxDelta = Math.Max(maxDelta, Math.Abs(output[i] - output[i - 1]));
        }

        double rmsError = Math.Sqrt(errorSquares / measured);
        Assert.True(rmsError < 0.001, $"RMS error {rmsError}");
        // No clicks: a 1 kHz sine's own steepest step is about 0.143.
        Assert.True(maxDelta < 0.16, $"max delta {maxDelta}");
    }
}
