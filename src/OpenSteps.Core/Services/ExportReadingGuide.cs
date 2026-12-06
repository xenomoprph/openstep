namespace OpenSteps.Core.Services;

/// <summary>
/// 导出文档开头的「怎么看这份文档」。
///
/// 为什么替换掉原来的「由步骤记录器生成」：文档的读者是**照着步骤操作的人**，
/// 告诉他"这软件叫什么"没有价值；告诉他图上红圈蓝圈是什么意思、名字为什么有时很粗，才有价值。
///
/// 2026-12-06 19:15 按用户给的定稿重排：先给"怎么用这份文档"（任务编号 + 结合截图分析），
/// 再解释标记含义。去掉「输入文本“X”」那条——输入内容本来就在标题和引用行里，
/// 图例里再解释一遍是重复信息，且会让"看图"这条主线被文字淹没。
/// </summary>
public static class ExportReadingGuide
{
    private static readonly string[] CommonBullets =
    [
        "结合步骤记录与截图内容进行分析，尤其注意截图中的鼠标（红圈/蓝圈）位置附近，往往是内容重点。",
        "🔴 截图中的红圈：这一步有鼠标动作（点击 / 拖拽 / 滚轮），圈住的是动作发生的位置。",
        "🔵 截图中的蓝圈：这一步是键盘动作（输入 / 快捷键），圈住的是当时光标的停留位置。",
        "没有圈：这张截图不适合标注（例如切换窗口、刚打开新界面）。",
        "「点击“X”」里的 X 是当时识别到的控件文字；识别不到精确文字时，会退一步用更大范围的名字（整张卡片、整个列表等）。",
        "截图是操作瞬间的屏幕，可能带着当时其他窗口的内容，需注意辨别。"
    ];

    private const string TaskBullet = "每个二级标题是一个任务，标题后括号里的「步骤 A–B」表示它在原录制中对应的步骤编号范围。";

    /// <summary>Markdown 引用块。hasTasks ⇒ 多一条"二级标题是任务"的说明。</summary>
    public static string BuildMarkdown(bool hasTasks)
    {
        var lines = new List<string> { "> **怎么看这份文档**", ">" };
        if (hasTasks)
        {
            lines.Add($"> - {TaskBullet}");
        }

        foreach (var bullet in CommonBullets)
        {
            lines.Add($"> - {bullet}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>HTML 版说明块（同样按 hasTasks 决定是否提"任务"）。</summary>
    public static string BuildHtml(bool hasTasks)
    {
        var lines = new List<string>
        {
            "<section class=\"guide\">",
            "<p><strong>怎么看这份文档</strong></p>",
            "<ul>"
        };

        if (hasTasks)
        {
            lines.Add($"<li>{TaskBullet}</li>");
        }

        foreach (var bullet in CommonBullets)
        {
            lines.Add($"<li>{bullet}</li>");
        }

        lines.Add("</ul>");
        lines.Add("</section>");
        return string.Join(Environment.NewLine, lines);
    }
}
