using OpenSteps.Core.Models;

namespace OpenSteps.Capture;

public sealed class ClickCapturedEventArgs(
    int x,
    int y,
    StepActionType actionType = StepActionType.Click,
    string mouseButton = "Left",
    int clickCount = 1,
    string? doubleClickDetectionReason = null,
    string? modifiers = null) : EventArgs
{
    public int X { get; } = x;

    public int Y { get; } = y;

    public StepActionType ActionType { get; } = actionType;

    public string MouseButton { get; } = mouseButton;

    public int ClickCount { get; } = clickCount;

    public string? DoubleClickDetectionReason { get; } = doubleClickDetectionReason;

    /// <summary>按下时按住的修饰键，如 Ctrl、Ctrl+Shift（无则 null）。</summary>
    public string? Modifiers { get; } = modifiers;
}
