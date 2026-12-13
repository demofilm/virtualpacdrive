namespace VirtualPacDrive.Tests.Ui;

/// <summary>The test runner itself: an async test body is awaited to the end, and its failures fail the test.</summary>
public class UiSessionTests
{
    [Fact]
    public void An_async_body_is_awaited_to_the_end()
    {
        bool finished = false;
        Ui.RunAsync(async () =>
        {
            await Task.Delay(60);
            finished = true;
        });
        Assert.True(finished, "the runner returned before the body was done");
    }

    [Fact]
    public void A_failure_after_an_await_reaches_the_test()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Ui.RunAsync(async () =>
        {
            await Task.Delay(10);
            throw new InvalidOperationException("after the await");
        }));
        Assert.Contains("after the await", ex.ToString());
    }

    [Fact]
    public void The_body_runs_on_the_ui_thread()
    {
        bool onUi = Ui.Run(() => Avalonia.Threading.Dispatcher.UIThread.CheckAccess());
        Assert.True(onUi);
        bool onUiAfterAwait = false;
        Ui.RunAsync(async () =>
        {
            await Task.Delay(10);
            onUiAfterAwait = Avalonia.Threading.Dispatcher.UIThread.CheckAccess();
        });
        Assert.True(onUiAfterAwait);
    }
}
