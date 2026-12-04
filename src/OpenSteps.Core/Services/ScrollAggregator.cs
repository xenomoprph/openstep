namespace OpenSteps.Core.Services;

/// <summary>一次滚轮滚动聚合后的结果。</summary>
public sealed record ScrollSummary(string Direction, int Ticks);

/// <summary>
/// 滚轮滚动聚合器。
///
/// 为什么要聚合：滚轮每转一档就发一个事件，快速滚动一次会连发几十条。
/// 若逐条记录，滚一下鼠标就会生成几十个步骤 ⇒ 必须在「静默窗口」（约 0.6 秒无新事件）
/// 结束时把这一串合并成**一条**记录。
///
/// 同时存在的水平与垂直滚动：以垂直为主（记录方向与格数），水平仅作补充。
/// 正累计与负累计相互抵消后为 0 ⇒ 视为没有有效滚动，返回 null（不生成步骤）。
/// </summary>
public sealed class ScrollAggregator
{
    /// <summary>系统滚轮一格的标准增量。</summary>
    public const int TicksPerNotch = 120;

    private int _vertical;
    private int _horizontal;

    public bool HasPending => _vertical != 0 || _horizontal != 0;

    /// <summary>累加一次滚轮事件。delta 正＝向上/向前，负＝向下/向后。</summary>
    public void Add(int delta, bool horizontal = false)
    {
        if (delta == 0)
        {
            return;
        }

        if (horizontal)
        {
            _horizontal += delta;
        }
        else
        {
            _vertical += delta;
        }
    }

    /// <summary>结束本次聚合：返回方向与格数并清空。无有效滚动则返回 null。</summary>
    public ScrollSummary? Flush()
    {
        var vertical = _vertical;
        var horizontal = _horizontal;
        _vertical = 0;
        _horizontal = 0;

        if (vertical == 0 && horizontal == 0)
        {
            return null;
        }

        var (direction, magnitude) = Math.Abs(vertical) >= Math.Abs(horizontal)
            ? (vertical > 0 ? "Up" : "Down", Math.Abs(vertical))
            : (horizontal > 0 ? "Right" : "Left", Math.Abs(horizontal));

        if (magnitude == 0)
        {
            return null;
        }

        var ticks = Math.Max(1, (int)Math.Round((double)magnitude / TicksPerNotch, MidpointRounding.AwayFromZero));
        return new ScrollSummary(direction, ticks);
    }

    public void Reset()
    {
        _vertical = 0;
        _horizontal = 0;
    }

    /// <summary>把方向文本翻成中文，供标题生成使用。</summary>
    public static string DescribeDirection(string direction) => direction switch
    {
        "Up" => "向上",
        "Down" => "向下",
        "Left" => "向左",
        "Right" => "向右",
        _ => "滚动"
    };
}
