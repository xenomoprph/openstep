using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

public sealed class ScreenshotModeLabelsTests
{
    [Theory]
    [InlineData(ScreenshotMode.FullDesktop, "整个屏幕")]
    [InlineData(ScreenshotMode.ActiveWindow, "仅活动窗口")]
    public void GetDisplayText_ReturnsReadableModeName(ScreenshotMode mode, string expected)
    {
        Assert.Equal(expected, ScreenshotModeLabels.GetDisplayText(mode));
    }
}
