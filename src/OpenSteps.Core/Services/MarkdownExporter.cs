using OpenSteps.Core.Models;
using System.Text;

namespace OpenSteps.Core.Services;

public sealed class MarkdownExporter
{
    private readonly MarkdownBuilder _markdownBuilder;

    public MarkdownExporter(MarkdownBuilder? markdownBuilder = null)
    {
        _markdownBuilder = markdownBuilder ?? new MarkdownBuilder();
    }

    public string GetUniqueExportFolder(string parentFolder, string sessionTitle)
    {
        var safeName = ToSafeFolderName(sessionTitle);
        var candidate = Path.Combine(parentFolder, safeName);
        if (!Directory.Exists(candidate))
        {
            return candidate;
        }

        for (var i = 1; i < 1000; i++)
        {
            candidate = Path.Combine(parentFolder, $"{safeName} ({i})");
            if (!Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(parentFolder, $"{safeName} ({DateTimeOffset.Now:yyyyMMdd-HHmmss})");
    }

    public string ToSafeFolderName(string title)
    {
        var safe = string.Join(string.Empty, (title ?? string.Empty).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch)).Trim();
        safe = string.Join(" ", safe.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (safe.Length > 80)
        {
            safe = safe[..80].Trim();
        }

        return string.IsNullOrWhiteSpace(safe) ? "未命名文档" : safe;
    }

    public async Task<ExportResult> ExportAsync(RecordingSession session, string parentFolder, CancellationToken cancellationToken = default)
    {
        return await ExportAsync(session, parentFolder, GuideExportFormat.Markdown, cancellationToken);
    }

    public async Task<ExportResult> ExportAsync(RecordingSession session, string parentFolder, GuideExportFormat formats, CancellationToken cancellationToken = default)
    {
        var exportFolder = GetUniqueExportFolder(parentFolder, session.Title);
        Directory.CreateDirectory(exportFolder);
        var imageDirectory = Path.Combine(exportFolder, "images");
        Directory.CreateDirectory(imageDirectory);

        var warnings = new List<string>();
        for (var i = 0; i < session.Steps.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var step = session.Steps[i];
            var screenshotPath = GetExportScreenshotPath(step);
            if (string.IsNullOrWhiteSpace(screenshotPath))
            {
                continue;
            }

            if (!File.Exists(screenshotPath))
            {
                warnings.Add($"第 {i + 1} 步的截图缺失，已跳过。");
                continue;
            }

            var destination = Path.Combine(imageDirectory, $"step-{i + 1:000}.png");
            File.Copy(screenshotPath, destination, overwrite: false);
        }

        var outputPaths = new List<string>();
        var markdownPath = string.Empty;
        var htmlPath = string.Empty;

        if (formats.HasFlag(GuideExportFormat.Markdown))
        {
            var markdown = _markdownBuilder.BuildMarkdown(session);
            markdownPath = Path.Combine(exportFolder, "guide.md");
            await File.WriteAllTextAsync(markdownPath, markdown, cancellationToken);
            outputPaths.Add(markdownPath);
        }

        if (formats.HasFlag(GuideExportFormat.Html))
        {
            htmlPath = Path.Combine(exportFolder, "guide.html");
            await File.WriteAllTextAsync(htmlPath, BuildHtml(session), cancellationToken);
            outputPaths.Add(htmlPath);
        }

        return new ExportResult
        {
            ExportFolder = exportFolder,
            MarkdownPath = markdownPath,
            HtmlPath = htmlPath,
            OutputPaths = outputPaths,
            Warnings = warnings
        };
    }

    private static string? GetExportScreenshotPath(RecordedStep step)
    {
        if (!string.IsNullOrWhiteSpace(step.EditedScreenshotPath) && File.Exists(step.EditedScreenshotPath))
        {
            return step.EditedScreenshotPath;
        }

        return step.ScreenshotPath;
    }

    private static string BuildHtml(RecordingSession session)
    {
        var segments = TaskSegmenter.Build(session.Steps);
        var hasTasks = segments.Count > 0;

        var html = new StringBuilder();
        html.AppendLine("<!doctype html>");
        html.AppendLine("<html lang=\"zh-CN\">");
        html.AppendLine("<head>");
        html.AppendLine("<meta charset=\"utf-8\">");
        html.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine($"<title>{Encode(session.Title)}</title>");
        html.AppendLine("<style>");
        html.AppendLine("body{font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif;line-height:1.55;color:#18232b;background:#f8fcfd;margin:0;padding:40px}");
        html.AppendLine("main{max-width:900px;margin:0 auto;background:#fff;border:1px solid #d7e7ed;border-radius:14px;padding:34px}");
        html.AppendLine("h1{margin-top:0;font-size:32px} h2{margin-top:34px;border-top:1px solid #d7e7ed;padding-top:24px} h3{margin-top:26px;font-size:18px}");
        html.AppendLine("img{max-width:100%;border:1px solid #d7e7ed;border-radius:10px;background:#eef7fa}");
        html.AppendLine("p{white-space:pre-wrap}");
        html.AppendLine("p.input{background:#FFF9E0;border-left:3px solid #F2C94C;border-radius:6px;padding:9px 12px;margin:10px 0}");
        html.AppendLine(".guide{background:#f6f9fb;border:1px solid #e3e7ee;border-radius:10px;padding:14px 18px;font-size:13px;color:#5a6573}");
        html.AppendLine(".guide ul{margin:8px 0 0;padding-left:20px} .guide li{margin:4px 0}");
        html.AppendLine("</style>");
        html.AppendLine("</head>");
        html.AppendLine("<body><main>");
        html.AppendLine($"<h1>{Encode(string.IsNullOrWhiteSpace(session.Title) ? "未命名文档" : session.Title.Trim())}</h1>");
        html.AppendLine(ExportReadingGuide.BuildHtml(hasTasks));

        if (!hasTasks)
        {
            for (var i = 0; i < session.Steps.Count; i++)
            {
                AppendHtmlStep(html, session.Steps[i], i + 1, "h2");
            }

            html.AppendLine("</main></body></html>");
            return html.ToString();
        }

        var unnamedOrdinal = 0;
        foreach (var segment in segments)
        {
            var heading = segment.IsUnassigned
                ? $"未分组步骤{RangeSuffix(segment)}"
                : $"{TaskSegmenter.ResolveTitle(segment, string.IsNullOrWhiteSpace(segment.Title) ? ++unnamedOrdinal : 0)}{RangeSuffix(segment)}";
            html.AppendLine($"<h2>{Encode(heading)}</h2>");

            for (var number = segment.StartIndex; number <= segment.EndIndex; number++)
            {
                AppendHtmlStep(html, session.Steps[number - 1], number, "h3");
            }
        }

        html.AppendLine("</main></body></html>");
        return html.ToString();
    }

    private static string RangeSuffix(TaskSegment segment)
    {
        return segment.StartIndex == segment.EndIndex
            ? $"（步骤 {segment.StartIndex}）"
            : $"（步骤 {segment.StartIndex}–{segment.EndIndex}）";
    }

    private static void AppendHtmlStep(StringBuilder html, RecordedStep step, int number, string headingTag)
    {
        var title = string.IsNullOrWhiteSpace(step.DisplayTitle) ? $"第 {number} 步" : step.DisplayTitle;
        html.AppendLine($"<{headingTag}>第 {number} 步：{Encode(title)}</{headingTag}>");

        var screenshotPath = GetExportScreenshotPath(step);
        if (!string.IsNullOrWhiteSpace(screenshotPath) && File.Exists(screenshotPath))
        {
            html.AppendLine($"<p><img src=\"images/step-{number:000}.png\" alt=\"第 {number} 步\"></p>");
        }

        if (!string.IsNullOrWhiteSpace(step.InputText))
        {
            html.AppendLine($"<p class=\"input\">{Encode(step.InputText.Trim())}</p>");
        }

        if (!string.IsNullOrWhiteSpace(step.UserDescription))
        {
            html.AppendLine($"<p>{Encode(step.UserDescription.Trim())}</p>");
        }
    }

    /// <summary>
    /// 最小化转义：只处理会破坏 HTML 结构的 5 个字符。
    /// 不用 <c>HtmlEncoder.Default</c>——它会把每个汉字都变成 <c>&#x...;</c> 实体，
    /// 文件用记事本打开就是一堆码点（导出的文档是给人看/检索的，可读性优先）。
    /// </summary>
    private static string Encode(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&#39;");
    }
}
