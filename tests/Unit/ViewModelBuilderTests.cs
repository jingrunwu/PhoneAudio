using Linked;
using Xunit;

namespace PhoneAudio.UnitTests;

public sealed class ViewModelBuilderTests
{
    [Fact]
    public void Build_uses_the_state_key_and_copy_from_the_receiver_status()
    {
        EngineSnapshot snapshot = TestFacts.Snapshot(
            failure: new ReceiverFailure(ReceiverFailureKind.OpenTimeout, null));
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);

        ViewState view = ViewModelBuilder.Build(status, snapshot, context, new ViewModelContext());

        Assert.Equal(status.StateKey, view.StateKey);
        Assert.Equal("Error", view.StateKey);
        Assert.Equal(status.MainStatus, view.MainStatus);
        Assert.Equal(status.StatusAccessibleName, view.StatusAccessibleName);
        Assert.Equal(status.ButtonDescription, view.Button.Description);
        Assert.Equal(status.Alert.Title, view.Alert.Title);
        Assert.True(view.Alert.Visible);
        Assert.True(view.Alert.IsError);
    }

    [Fact]
    public void State_key_does_not_depend_on_the_chinese_status_text()
    {
        EngineSnapshot snapshot = TestFacts.Snapshot();
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);
        ReceiverStatus inconsistent = status with
        {
            State = ReceiverState.Receiving,
            MainStatus = "完全不同的状态文案",
        };

        ViewState view = ViewModelBuilder.Build(inconsistent, snapshot, context, new ViewModelContext());

        Assert.Equal("Receiving", view.StateKey);
        Assert.Equal("完全不同的状态文案", view.MainStatus);
    }

    [Fact]
    public void Build_keeps_the_stopping_state_key_and_busy_button_copy()
    {
        EngineSnapshot snapshot = TestFacts.Snapshot(
            enabled: true, sinkEnabled: true, stopRequested: true);
        UiLocalContext context = TestFacts.Context();
        ReceiverStatus status = ReceiverStatusBuilder.From(snapshot, context);

        ViewState view = ViewModelBuilder.Build(status, snapshot, context, new ViewModelContext());

        Assert.Equal("Stopping", view.StateKey);
        Assert.Equal("正在停止…", view.Button.Text);
        Assert.Equal("正在停止接收。正在处理，请稍候。", view.Button.Description);
        Assert.True(view.Button.Busy);
        Assert.False(view.Button.IsStop);
        Assert.True(view.Button.Enabled);
    }
}
