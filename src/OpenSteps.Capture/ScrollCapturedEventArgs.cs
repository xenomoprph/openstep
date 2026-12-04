namespace OpenSteps.Capture;

/// <summary>一次滚轮事件（尚未聚合）。delta 正＝向上/向前，负＝向下/向后。</summary>
public sealed class ScrollCapturedEventArgs(int delta, int x, int y, bool isHorizontal, string? modifiers = null) : EventArgs
{
    public int Delta { get; } = delta;

    public int X { get; } = x;

    public int Y { get; } = y;

    public bool IsHorizontal { get; } = isHorizontal;

    /// <summary>滚动时按住的修饰键（如 Ctrl 缩放），无则 null。</summary>
    public string? Modifiers { get; } = modifiers;
}
