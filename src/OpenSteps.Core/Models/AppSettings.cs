namespace OpenSteps.Core.Models;

public sealed class AppSettings
{
    public ScreenshotMode ScreenshotMode { get; set; } = ScreenshotMode.FullDesktop;

    /// <summary>开始/停止录制的全局快捷键，例如 F9、Ctrl+Alt+R。</summary>
    public string Hotkey { get; set; } = "F9";
}
