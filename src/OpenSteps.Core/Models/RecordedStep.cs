using System.Text.Json.Serialization;

namespace OpenSteps.Core.Models;

public sealed class RecordedStep
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public int Index { get; set; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public StepActionType ActionType { get; set; } = StepActionType.Click;

    public string? MouseButton { get; set; }

    public int ClickCount { get; set; } = 1;

    public string? DoubleClickDetectionReason { get; set; }

    public string? ScreenshotRelativePath { get; set; }

    public string? EditedScreenshotRelativePath { get; set; }

    [JsonIgnore]
    public string? ScreenshotPath { get; set; }

    [JsonIgnore]
    public string? EditedScreenshotPath { get; set; }

    public List<RedactionRegion> Redactions { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasRedactions => Redactions.Count > 0;

    [JsonIgnore]
    public string? EffectiveScreenshotPath
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(EditedScreenshotPath) && File.Exists(EditedScreenshotPath))
            {
                return EditedScreenshotPath;
            }

            return ScreenshotPath;
        }
    }

    public int ClickX { get; set; }

    public int ClickY { get; set; }

    public int? LocalClickX { get; set; }

    public int? LocalClickY { get; set; }

    public string? MonitorDeviceName { get; set; }

    public int? MonitorIndex { get; set; }

    public int? MonitorBoundsLeft { get; set; }

    public int? MonitorBoundsTop { get; set; }

    public int? MonitorBoundsRight { get; set; }

    public int? MonitorBoundsBottom { get; set; }

    public int? MonitorWidth { get; set; }

    public int? MonitorHeight { get; set; }

    public bool? IsPrimaryMonitor { get; set; }

    public uint? MonitorDpiX { get; set; }

    public uint? MonitorDpiY { get; set; }

    public ScreenshotCaptureMode ScreenshotCaptureMode { get; set; } = ScreenshotCaptureMode.MonitorContainingClick;

    public int? ScreenshotWidth { get; set; }

    public int? ScreenshotHeight { get; set; }

    public ScreenshotMode RequestedScreenshotMode { get; set; } = ScreenshotMode.FullDesktop;

    public ScreenshotMode ActualScreenshotMode { get; set; } = ScreenshotMode.FullDesktop;

    public bool UsedScreenshotFallback { get; set; }

    public string? ScreenshotError { get; set; }

    public int? CapturedBoundsLeft { get; set; }

    public int? CapturedBoundsTop { get; set; }

    public int? CapturedBoundsRight { get; set; }

    public int? CapturedBoundsBottom { get; set; }

    public string? BoundsSource { get; set; }

    public int? GlobalClickX { get; set; }

    public int? GlobalClickY { get; set; }

    public int? HighlightX { get; set; }

    public int? HighlightY { get; set; }

    public bool? HighlightWasInsideCapturedBounds { get; set; }

    [JsonIgnore]
    public IntPtr ActiveWindowHandle { get; set; }

    public string? WindowTitle { get; set; }

    public string? ProcessName { get; set; }

    public string? ExecutablePath { get; set; }

    public ScreenBounds? WindowBounds { get; set; }

    public string? ElementName { get; set; }

    public string? AutomationId { get; set; }

    public string? ControlType { get; set; }

    public string? ClassName { get; set; }

    public ScreenBounds? ElementBounds { get; set; }

    public string? ParentElementName { get; set; }

    public string GeneratedTitle { get; set; } = "点击";

    /// <summary>界面徽章上显示的中文动作名。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ActionLabel => OpenSteps.Core.Services.StepTitleGenerator.GetActionName(ActionType);

    public string? UserTitle { get; set; }

    public string? UserDescription { get; set; }

    // ────────── 任务分段（步骤查看器里为一连串步骤划分"大任务"） ──────────

    /// <summary>是否为一个任务的**起点**。段界＝本步 → 下一处起点之前；旧档缺该字段＝false。</summary>
    public bool IsTaskStart { get; set; }

    /// <summary>任务名（只在起点上有意义；未命名时导出用「任务 N」占位）。</summary>
    public string? TaskTitle { get; set; }

    /// <summary>任务颜色在色板里的编号（0 起，-1＝未分配）。只存编号不存色值，换配色主题改一处即可。</summary>
    public int TaskColorIndex { get; set; } = -1;

    /// <summary>视图用：本步所属任务的颜色编号（-1＝未分组）。由 TaskSegmenter 刷新，**不入库**。</summary>
    [JsonIgnore]
    public int EffectiveTaskColorIndex { get; set; } = -1;

    /// <summary>视图用：本步所属任务名（未分组为 null）。由 TaskSegmenter 刷新，**不入库**。</summary>
    [JsonIgnore]
    public string? EffectiveTaskTitle { get; set; }

    /// <summary>视图用：只有"起点且已分配颜色"才染色；其余 -1。由 TaskSegmenter 刷新，**不入库**。</summary>
    [JsonIgnore]
    public int TaskStartTintIndex { get; set; } = -1;

    /// <summary>视图用：是否正在编辑任务名（纯界面态，**不入库**）。</summary>
    [JsonIgnore]
    public bool IsTaskTitleEditing { get; set; }

    /// <summary>
    /// 视图用：这一步是否已有任务名（纯界面态，**不入库**）。
    /// 用途：任务名从"只在编辑时出现"改成**常驻显示**后，靠它决定要不要占那一行——
    /// 没名字且没在编辑时仍然隐藏，避免每张任务起点卡片都挂一个空输入框。
    /// </summary>
    [JsonIgnore]
    public bool HasTaskTitle => !string.IsNullOrWhiteSpace(TaskTitle);

    public string? CaptureError { get; set; }

    public bool ScreenshotCaptured { get; set; }

    public bool UiAutomationSucceeded { get; set; }

    public UiAutomationQuality UiAutomationQuality { get; set; } = UiAutomationQuality.UiAutomationFailed;

    public bool UsefulElementFound { get; set; }

    public string? RawElementDebug { get; set; }

    public string? ParentChainDebug { get; set; }

    public string? CandidateElementsDebug { get; set; }

    public string? GeneratedTitleReason { get; set; }

    public ScreenBounds? VirtualScreenBounds { get; set; }

    public bool? ClickInsideActiveWindowBounds { get; set; }

    public string? ProcessDpiAwareness { get; set; }

    public bool KeyboardInputDetected { get; set; }

    public int? KeyCount { get; set; }

    public string? SpecialKeyName { get; set; }

    public string? ShortcutName { get; set; }

    /// <summary>滚轮方向：Up / Down / Left / Right（以垂直滚动为主）。</summary>
    public string? ScrollDirection { get; set; }

    /// <summary>滚动格数（一格＝系统滚轮 delta 120），取绝对值，方向另存。</summary>
    public int ScrollTicks { get; set; }

    /// <summary>按住时长（毫秒）。仅「长按」步骤填写；有移动或滚轮的复合动作不填。</summary>
    public int? HoldDurationMs { get; set; }

    /// <summary>动作发生时按住的修饰键，如 Ctrl、Ctrl+Shift（无则 null）。</summary>
    public string? Modifiers { get; set; }

    public bool IsSensitiveInput { get; set; }

    public string? InputTargetName { get; set; }

    public string? InputTargetControlType { get; set; }

    public bool TypedCharactersStored { get; set; }

    /// <summary>
    /// 上屏后的输入文本（"一句话"＝一个步骤：回车 / 退格 / 换动作才封口）。
    /// 标题里只放截断后的预览，完整内容存在这里，导出时以引用行给出原文。
    /// </summary>
    public string? InputText { get; set; }

    /// <summary>视图用：是否有用户写的注释（有注释的步骤在查看器里浅黄高亮）。**不入库**。</summary>
    [JsonIgnore]
    public bool HasUserNote => !string.IsNullOrWhiteSpace(UserDescription);

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(UserTitle) ? GeneratedTitle : UserTitle!;

    [System.Text.Json.Serialization.JsonIgnore]
    public string MetadataSummary
    {
        get
        {
            var lines = new List<string>
            {
                $"Click absolute: ({ClickX}, {ClickY})",
                $"Click local in screenshot: {FormatPoint(LocalClickX, LocalClickY)}",
                $"Detected monitor: {MonitorDeviceName ?? "(unknown)"}",
                $"Monitor index: {(MonitorIndex.HasValue ? MonitorIndex.Value.ToString() : "(unknown)")}",
                $"Primary monitor: {FormatBool(IsPrimaryMonitor)}",
                $"Monitor bounds: {FormatMonitorBounds()}",
                $"Monitor size: {FormatSize(MonitorWidth, MonitorHeight)}",
                $"Monitor DPI: {FormatDpi()}",
                $"Legacy capture mode: {ScreenshotCaptureMode}",
                $"Requested screenshot mode: {RequestedScreenshotMode}",
                $"Actual screenshot mode: {ActualScreenshotMode}",
                $"Fallback used: {(UsedScreenshotFallback ? "yes" : "no")}",
                $"Screenshot error: {ScreenshotError ?? "(none)"}",
                $"Bounds source: {BoundsSource ?? "(unknown)"}",
                $"Captured bounds: {FormatCaptureBounds()}",
                $"Global click coordinates: {FormatPoint(GlobalClickX, GlobalClickY)}",
                $"Highlight coordinates: {FormatPoint(HighlightX, HighlightY)}",
                $"Highlight inside captured bounds: {FormatBool(HighlightWasInsideCapturedBounds)}",
                $"Action type: {ActionType}",
                $"Mouse button: {MouseButton ?? "(unknown)"}",
                $"Click count: {ClickCount}",
                $"Double-click detection: {DoubleClickDetectionReason ?? "(none)"}",
                $"Keyboard input detected: {(KeyboardInputDetected ? "yes" : "no")}",
                $"Key count: {(KeyCount.HasValue ? KeyCount.Value.ToString() : "(not stored)")}",
                $"Special key: {SpecialKeyName ?? "(none)"}",
                $"Shortcut: {ShortcutName ?? "(none)"}",
                $"Input target: {InputTargetName ?? "(unknown)"}",
                $"Input target control: {InputTargetControlType ?? "(unknown)"}",
                $"Sensitive input: {(IsSensitiveInput ? "yes" : "no")}",
                $"Typed characters stored: {(TypedCharactersStored ? "yes" : "no")}",
                $"Virtual screen: {FormatBounds(VirtualScreenBounds)}",
                $"Screenshot size: {FormatSize(ScreenshotWidth, ScreenshotHeight)}",
                $"Active window bounds: {FormatBounds(WindowBounds)}",
                $"Click inside active window: {FormatBool(ClickInsideActiveWindowBounds)}",
                $"Process DPI awareness: {ProcessDpiAwareness ?? "(unknown)"}",
                $"Screenshot captured: {(ScreenshotCaptured ? "yes" : "no")}",
                $"Edited screenshot: {EditedScreenshotPath ?? "(none)"}",
                $"Redactions: {Redactions.Count}",
                $"UI Automation status: {UiAutomationQuality}",
                $"UI Automation returned element: {(UiAutomationSucceeded ? "yes" : "no")}",
                $"Useful element found: {(UsefulElementFound ? "yes" : "no")}",
                $"Screenshot: {ScreenshotPath ?? "(none)"}",
                $"Window: {WindowTitle ?? "(unknown)"}",
                $"Process: {ProcessName ?? "(unknown)"}",
                $"Element: {ElementName ?? "(unknown)"}",
                $"Control: {ControlType ?? "(unknown)"}",
                $"AutomationId: {AutomationId ?? "(none)"}",
                $"Class: {ClassName ?? "(none)"}",
                $"Element bounds: {FormatBounds(ElementBounds)}",
                $"Generated title reason: {GeneratedTitleReason ?? "(unknown)"}"
            };

            if (!string.IsNullOrWhiteSpace(ParentElementName))
            {
                lines.Add($"Parent: {ParentElementName}");
            }

            if (!string.IsNullOrWhiteSpace(RawElementDebug))
            {
                lines.Add("");
                lines.Add("Raw element:");
                lines.Add(RawElementDebug);
            }

            if (!string.IsNullOrWhiteSpace(ParentChainDebug))
            {
                lines.Add("");
                lines.Add("Parent chain:");
                lines.Add(ParentChainDebug);
            }

            if (!string.IsNullOrWhiteSpace(CandidateElementsDebug))
            {
                lines.Add("");
                lines.Add("Candidate child elements:");
                lines.Add(CandidateElementsDebug);
            }

            if (!string.IsNullOrWhiteSpace(CaptureError))
            {
                lines.Add($"Error: {CaptureError}");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string FormatBounds(ScreenBounds? bounds)
    {
        return bounds is { } value
            ? $"({value.X}, {value.Y}) {value.Width}x{value.Height}"
            : "(unknown)";
    }

    private string FormatMonitorBounds()
    {
        return MonitorBoundsLeft.HasValue
            && MonitorBoundsTop.HasValue
            && MonitorBoundsRight.HasValue
            && MonitorBoundsBottom.HasValue
            ? $"left={MonitorBoundsLeft}, top={MonitorBoundsTop}, right={MonitorBoundsRight}, bottom={MonitorBoundsBottom}"
            : "(unknown)";
    }

    private string FormatCaptureBounds()
    {
        return CapturedBoundsLeft.HasValue
            && CapturedBoundsTop.HasValue
            && CapturedBoundsRight.HasValue
            && CapturedBoundsBottom.HasValue
            ? $"left={CapturedBoundsLeft}, top={CapturedBoundsTop}, right={CapturedBoundsRight}, bottom={CapturedBoundsBottom}"
            : "(unknown)";
    }

    private static string FormatPoint(int? x, int? y)
    {
        return x.HasValue && y.HasValue ? $"({x}, {y})" : "(unknown)";
    }

    private static string FormatSize(int? width, int? height)
    {
        return width.HasValue && height.HasValue ? $"{width}x{height}" : "(unknown)";
    }

    private string FormatDpi()
    {
        return MonitorDpiX.HasValue && MonitorDpiY.HasValue ? $"{MonitorDpiX}x{MonitorDpiY}" : "(unknown)";
    }

    private static string FormatBool(bool? value)
    {
        return value.HasValue ? (value.Value ? "yes" : "no") : "(unknown)";
    }
}
