using OpenSteps.Core.Models;
using System.Text;

namespace OpenSteps.Core.Services;

public sealed class MarkdownBuilder
{
    public string BuildMarkdown(RecordingSession session)
    {
        var markdown = new StringBuilder();
        var segments = TaskSegmenter.Build(session.Steps);
        var hasTasks = segments.Count > 0;

        markdown.AppendLine($"# {EscapeHeading(session.Title)}");
        markdown.AppendLine();
        markdown.AppendLine(ExportReadingGuide.BuildMarkdown(hasTasks));
        markdown.AppendLine();

        if (!hasTasks)
        {
            // 没有划分任务 ⇒ 保持原来的平铺结构（老会话导出结果与以前一致，只有开头说明换了）
            for (var i = 0; i < session.Steps.Count; i++)
            {
                AppendStep(markdown, session.Steps[i], i + 1, "##");
            }

            return markdown.ToString();
        }

        var unnamedOrdinal = 0;
        foreach (var segment in segments)
        {
            var heading = segment.IsUnassigned
                ? $"## 未分组步骤{RangeSuffix(segment)}"
                : $"## {TaskSegmenter.ResolveTitle(segment, string.IsNullOrWhiteSpace(segment.Title) ? ++unnamedOrdinal : 0)}{RangeSuffix(segment)}";
            markdown.AppendLine(heading);
            markdown.AppendLine();

            for (var number = segment.StartIndex; number <= segment.EndIndex; number++)
            {
                AppendStep(markdown, session.Steps[number - 1], number, "###");
            }
        }

        return markdown.ToString();
    }

    /// <summary>「（步骤 3–9）」/「（步骤 3）」——单步时不写成 3–3。</summary>
    private static string RangeSuffix(TaskSegment segment)
    {
        return segment.StartIndex == segment.EndIndex
            ? $"（步骤 {segment.StartIndex}）"
            : $"（步骤 {segment.StartIndex}–{segment.EndIndex}）";
    }

    private static void AppendStep(StringBuilder markdown, RecordedStep step, int number, string headingPrefix)
    {
        var title = string.IsNullOrWhiteSpace(step.DisplayTitle) ? $"第 {number} 步" : step.DisplayTitle;
        markdown.AppendLine($"{headingPrefix} 第 {number} 步：{title}");
        markdown.AppendLine();

        var screenshotPath = GetExportScreenshotPath(step);
        if (!string.IsNullOrWhiteSpace(screenshotPath) && File.Exists(screenshotPath))
        {
            markdown.AppendLine($"![第 {number} 步](images/step-{number:000}.png)");
            markdown.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(step.InputText))
        {
            // 标题里的内容会截断到 80 字；原文放引用行，读文档/AI 都能拿到完整内容。
            var quoted = step.InputText!.Trim().Replace("\n", "  \n> ");
            markdown.AppendLine($"> 输入内容：{quoted}");
            markdown.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(step.UserDescription))
        {
            markdown.AppendLine(step.UserDescription.Trim());
            markdown.AppendLine();
        }
    }

    private static string EscapeHeading(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "未命名文档" : value.Trim();
    }

    private static string? GetExportScreenshotPath(RecordedStep step)
    {
        if (!string.IsNullOrWhiteSpace(step.EditedScreenshotPath) && File.Exists(step.EditedScreenshotPath))
        {
            return step.EditedScreenshotPath;
        }

        return step.ScreenshotPath;
    }
}
