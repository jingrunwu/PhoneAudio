using System;
using System.IO;
using Linked;
using Xunit;

namespace PhoneAudio.UnitTests;

public sealed class AudioControlsTests
{
    [Theory]
    [InlineData(null, "auto")]
    [InlineData("", "auto")]
    [InlineData("auto", "auto")]
    [InlineData("STABLE", "stable")]
    [InlineData("Low", "low")]
    [InlineData("unknown", "auto")]
    public void Quality_normalizes_to_the_three_supported_presets(string value, string expected)
    {
        Assert.Equal(expected, AudioProfile.NormalizeQuality(value));
    }

    [Theory]
    [InlineData(0, 120)]
    [InlineData(-20, 120)]
    [InlineData(1, 40)]
    [InlineData(39, 40)]
    [InlineData(40, 40)]
    [InlineData(49, 40)]
    [InlineData(50, 60)]
    [InlineData(59, 60)]
    [InlineData(60, 60)]
    [InlineData(70, 80)]
    [InlineData(120, 120)]
    [InlineData(137, 140)]
    [InlineData(239, 240)]
    [InlineData(240, 240)]
    [InlineData(999, 240)]
    public void Buffer_normalizes_to_twenty_millisecond_steps_within_forty_to_two_hundred_forty(
        int value, int expected)
    {
        Assert.Equal(expected, AudioProfile.NormalizeBuffer(value));
    }

    [Theory]
    [InlineData("auto", 120)]
    [InlineData("stable", 160)]
    [InlineData("low", 60)]
    [InlineData("unknown", 120)]
    public void Quality_recommends_its_preset_buffer(string quality, int expected)
    {
        Assert.Equal(expected, AudioProfile.RecommendedBufferMs(quality));
    }

    [Fact]
    public void Settings_load_normalizes_audio_controls()
    {
        string directory = Path.Combine(Path.GetTempPath(), "phoneaudio-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, "{\"BufferMs\":137,\"AudioQuality\":\"STABLE\"}");

            AppSettings settings = AppSettings.Load(path);

            Assert.Equal(140, settings.BufferMs);
            Assert.Equal("stable", settings.AudioQuality);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Settings_load_defaults_missing_audio_controls_and_recovers_from_invalid_json()
    {
        string directory = Path.Combine(Path.GetTempPath(), "phoneaudio-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string missingFields = Path.Combine(directory, "missing.json");
            File.WriteAllText(missingFields, "{}");
            AppSettings defaults = AppSettings.Load(missingFields);
            Assert.Equal(120, defaults.BufferMs);
            Assert.Equal("auto", defaults.AudioQuality);

            string invalid = Path.Combine(directory, "invalid.json");
            File.WriteAllText(invalid, "{not json");
            AppSettings recovered = AppSettings.Load(invalid);
            Assert.Equal(120, recovered.BufferMs);
            Assert.Equal("auto", recovered.AudioQuality);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Settings_save_normalizes_and_round_trips_audio_controls()
    {
        string directory = Path.Combine(Path.GetTempPath(), "phoneaudio-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "settings.json");
            var settings = new AppSettings
            {
                BufferMs = 333,
                AudioQuality = "LOW",
            };

            settings.Save(path);
            AppSettings loaded = AppSettings.Load(path);

            Assert.Equal(240, loaded.BufferMs);
            Assert.Equal("low", loaded.AudioQuality);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Build_maps_audio_controls_and_output_device_rows()
    {
        EngineSnapshot snapshot = TestFacts.Snapshot();
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);
        var viewContext = new ViewModelContext
        {
            BufferMs = 160,
            AudioQuality = "stable",
            OutputFeedback = "已切换到扬声器",
        };
        viewContext.OutputDevices.Add(new OutputEndpointInfo(
            "render-1", "耳机 (Realtek(R) Audio)", "耳机", true, 48000, true));
        viewContext.OutputDevices.Add(new OutputEndpointInfo(
            "render-2", "扬声器 (Realtek(R) Audio)", "扬声器", false, 44100, false));

        ViewState view = ViewModelBuilder.Build(status, snapshot, context, viewContext);

        Assert.Equal("音频与连接", view.Audio.Heading);
        Assert.Equal("160 ms", view.Audio.Buffer.ValueText);
        Assert.Equal("缓冲：160 毫秒", view.Audio.Buffer.ValueAccessibleName);
        Assert.True(view.Audio.Buffer.Enabled);
        Assert.True(view.Audio.Buffer.CanDecrease);
        Assert.True(view.Audio.Buffer.CanIncrease);
        Assert.Equal("减少缓冲", view.Audio.Buffer.DecreaseLabel);
        Assert.Equal("增加缓冲", view.Audio.Buffer.IncreaseLabel);
        Assert.Equal("stable", view.Audio.Quality.Value);
        Assert.Equal("推荐 160 ms 缓冲，优先减少断音。", view.Audio.Quality.Description);
        Assert.Equal(3, view.Audio.Quality.Options.Count);
        Assert.Equal("自动（推荐）", view.Audio.Quality.Options[0].Label);
        Assert.Equal("稳定优先", view.Audio.Quality.Options[1].Label);
        Assert.Equal("低延迟", view.Audio.Quality.Options[2].Label);

        Assert.Equal("输出设备", view.OutputDevices.Heading);
        Assert.Equal("2 台可用", view.OutputDevices.CountText);
        Assert.True(view.OutputDevices.Enabled);
        Assert.False(view.OutputDevices.HasError);
        Assert.Equal("已切换到扬声器", view.OutputDevices.Feedback);
        Assert.Equal(2, view.OutputDevices.Devices.Count);
        Assert.Equal("系统默认输出 · 48 kHz", view.OutputDevices.Devices[0].Meta);
        Assert.Equal("系统默认输出：耳机 (Realtek(R) Audio)", view.OutputDevices.Devices[0].AccessibleName);
        Assert.True(view.OutputDevices.Devices[0].IsDefault);
        Assert.True(view.OutputDevices.Devices[0].IsHeadphones);
        Assert.Equal("已连接 · 44.1 kHz", view.OutputDevices.Devices[1].Meta);
        Assert.Equal("设为系统默认输出：扬声器 (Realtek(R) Audio)", view.OutputDevices.Devices[1].AccessibleName);
        Assert.False(view.OutputDevices.Devices[1].IsDefault);
        Assert.False(view.OutputDevices.Devices[1].IsHeadphones);
    }

    [Theory]
    [InlineData(40, false, true)]
    [InlineData(240, true, false)]
    public void Build_disables_buffer_steppers_at_their_bounds(
        int bufferMs, bool canDecrease, bool canIncrease)
    {
        EngineSnapshot snapshot = TestFacts.Snapshot();
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);
        var viewContext = new ViewModelContext { BufferMs = bufferMs };

        ViewState view = ViewModelBuilder.Build(status, snapshot, context, viewContext);

        Assert.Equal(canDecrease, view.Audio.Buffer.CanDecrease);
        Assert.Equal(canIncrease, view.Audio.Buffer.CanIncrease);
    }

    [Fact]
    public void Build_reports_output_device_errors_and_disables_switching()
    {
        EngineSnapshot snapshot = TestFacts.Snapshot();
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);
        var viewContext = new ViewModelContext
        {
            OutputDevicesError = "device enumeration failed",
        };

        ViewState view = ViewModelBuilder.Build(status, snapshot, context, viewContext);

        Assert.True(view.OutputDevices.HasError);
        Assert.False(view.OutputDevices.Enabled);
        Assert.Equal("0 台可用", view.OutputDevices.CountText);
        Assert.Equal("读取输出设备失败：device enumeration failed", view.OutputDevices.ErrorText);
        Assert.Empty(view.OutputDevices.Devices);
    }

    [Fact]
    public void Default_output_switch_rejects_an_empty_device_id_without_touching_windows()
    {
        Assert.False(OutputEndpointCatalog.TrySetDefault(" ", out string error));
        Assert.Contains("为空", error);
    }
}
