namespace OpenSteps.Core.Models;

public enum StepActionType
{
    Click = 0,
    TextEntry = 1,
    Shortcut = 2,
    SpecialKey = 3,
    Manual = 4,
    RightClick = 5,
    DoubleClick = 6,

    /// <summary>滚轮滚动（已按静默窗口聚合，一次滚动只记一条）。</summary>
    Scroll = 7,

    /// <summary>拖拽或滚选的「按下」段（松开时另有 DragEnd 段）。</summary>
    DragStart = 8,

    /// <summary>拖拽或滚选的「松开」段（带终点对象）。</summary>
    DragEnd = 9
}
