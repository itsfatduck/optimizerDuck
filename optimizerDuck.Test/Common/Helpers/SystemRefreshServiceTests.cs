using optimizerDuck.Common.Helpers;
using optimizerDuck.Test.Infrastructure;

namespace optimizerDuck.Test.Common.Helpers;

public class SystemRefreshServiceTests
{
    [Fact]
    public void NotifySettingChange_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() => SystemRefreshService.NotifySettingChange());
        Assert.Null(exception);
    }

    [Fact]
    public void RefreshShell_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() => SystemRefreshService.RefreshShell());
        Assert.Null(exception);
    }

    [Fact]
    public void NotifySettingChange_ThenRefreshShell_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception1 = Record.Exception(() => SystemRefreshService.NotifySettingChange());
        Assert.Null(exception1);

        var exception2 = Record.Exception(() => SystemRefreshService.RefreshShell());
        Assert.Null(exception2);
    }

    [Fact]
    public void NotifySettingChange_CanBeCalledMultipleTimes()
    {
        DisposableWindows.Require();
        for (var i = 0; i < 5; i++)
        {
            var exception = Record.Exception(() => SystemRefreshService.NotifySettingChange());
            Assert.Null(exception);
        }
    }

    [Fact]
    public void NotifyTaskbarSettingChange_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() => SystemRefreshService.NotifyTaskbarSettingChange());
        Assert.Null(exception);
    }

    [Fact]
    public void RefreshDesktop_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() => SystemRefreshService.RefreshDesktop());
        Assert.Null(exception);
    }

    [Fact]
    public void Notify_InvalidWindowHandle_ReturnsWithoutThrowing()
    {
        // 0x1033 is LVM_REFRESH. A bogus handle must make the send fail fast instead of
        // blocking, and the refresh path must swallow that as a no-op.
        var exception = Record.Exception(() =>
            SystemRefreshService.Notify(IntPtr.Zero, 0x1033, IntPtr.Zero)
        );

        Assert.Null(exception);
    }

    [Fact]
    public void UpdatePerUserSystemParameters_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() =>
            SystemRefreshService.UpdatePerUserSystemParameters()
        );
        Assert.Null(exception);
    }

    [Fact]
    public void NotifyThemeChanged_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() => SystemRefreshService.NotifyThemeChanged());
        Assert.Null(exception);
    }

    [Fact]
    public void RefreshDesktopIconVisibilityFromRegistry_DoesNotThrow()
    {
        DisposableWindows.Require();
        var exception = Record.Exception(() =>
            SystemRefreshService.RefreshDesktopIconVisibilityFromRegistry()
        );
        Assert.Null(exception);
    }
}
