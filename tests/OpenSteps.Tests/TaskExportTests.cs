using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

/// <summary>任务分段对导出文档的影响（Markdown + HTML）。</summary>
public sealed class TaskExportTests
{
    private static RecordingSession BuildSession(string title, params (string StepTitle, bool IsStart, string? TaskTitle)[] steps)
    {
        var session = new RecordingSession { Title = title };
        var index = 1;
        foreach (var (stepTitle, isStart, taskTitle) in steps)
        {
            session.Steps.Add(new RecordedStep
            {
                Index = index++,
                GeneratedTitle = stepTitle,
                IsTaskStart = isStart,
                TaskTitle = taskTitle,
                TaskColorIndex = isStart ? index % TaskSegmenter.PaletteSize : -1
            });
        }

        return session;
    }

    [Fact]
    public void WithTasks_UsesTaskHeadingAndStepSubHeading()
    {
        var session = BuildSession(
            "任务文档",
            ("点击“文件夹”", true, "打开文件夹"),
            ("点击“目标”", false, null),
            ("按下 Enter", true, null),
            ("按下 Tab", false, null));

        var markdown = new MarkdownBuilder().BuildMarkdown(session);

        Assert.Contains("# 任务文档", markdown);
        Assert.Contains("## 打开文件夹（步骤 1–2）", markdown);
        Assert.Contains("## 任务 1（步骤 3–4）", markdown);
        Assert.Contains("### 第 1 步：点击“文件夹”", markdown);
        Assert.Contains("### 第 4 步：按下 Tab", markdown);
        // 有任务时不再有平铺的二级步骤标题
        Assert.DoesNotContain(markdown.Split('\n').Select(line => line.TrimEnd('\r')), line => line.StartsWith("## 第 1 步"));
    }

    [Fact]
    public void WithTasks_StepsBeforeFirstStart_LandInUnassignedSection()
    {
        var session = BuildSession(
            "未分组",
            ("点击“开始”", false, null),
            ("点击“设置”", true, "配置"));

        var markdown = new MarkdownBuilder().BuildMarkdown(session);

        Assert.Contains("## 未分组步骤（步骤 1）", markdown);   // 单步不写成 1–1
        Assert.Contains("## 配置（步骤 2）", markdown);
    }

    [Fact]
    public void WithoutTasks_KeepsFlatStructureAndReplacesBoilerplate()
    {
        var session = BuildSession("没有任务", ("按下 Tab", false, null), ("按下 Enter", false, null));

        var markdown = new MarkdownBuilder().BuildMarkdown(session);

        Assert.Contains("## 第 1 步：按下 Tab", markdown);
        Assert.Contains("## 第 2 步：按下 Enter", markdown);
        Assert.DoesNotContain("由步骤记录器生成", markdown);
        Assert.Contains("怎么看这份文档", markdown);
        // 没有任务时不出现"二级标题是任务"这条说明，但其余看图提示照旧
        Assert.DoesNotContain("每个二级标题是一个任务", markdown);
        Assert.Contains("🔴 截图中的红圈", markdown);
    }

    [Fact]
    public void WithTasks_GuideMentionsTaskHeadings()
    {
        var session = BuildSession("说明", ("按下 Tab", true, "任务甲"));

        var markdown = new MarkdownBuilder().BuildMarkdown(session);

        Assert.Contains("每个二级标题是一个任务", markdown);
        Assert.Contains("结合步骤记录与截图内容进行分析", markdown);
        Assert.Contains("🔴 截图中的红圈", markdown);
        Assert.Contains("🔵 截图中的蓝圈", markdown);
    }

    [Fact]
    public async Task HtmlExport_WithTasks_UsesNestedHeadingsAndGuide()
    {
        var temp = Path.Combine(Path.GetTempPath(), "OpenSteps.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var session = BuildSession("HTML 任务", ("点击“打开”", true, "打开文件"), ("按下 Tab", false, null));

        var result = await new MarkdownExporter().ExportAsync(session, temp, GuideExportFormat.Markdown | GuideExportFormat.Html);
        var html = await File.ReadAllTextAsync(result.HtmlPath);

        Assert.Contains("<h2>打开文件（步骤 1–2）</h2>", html);
        Assert.Contains("<h3>第 1 步：点击“打开”</h3>", html);
        Assert.Contains("怎么看这份文档", html);
        Assert.DoesNotContain("Created with OpenSteps", html);
    }

    [Fact]
    public async Task HtmlExport_WithoutTasks_KeepsH2Steps()
    {
        var temp = Path.Combine(Path.GetTempPath(), "OpenSteps.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var session = BuildSession("HTML 平铺", ("按下 Tab", false, null));

        var result = await new MarkdownExporter().ExportAsync(session, temp, GuideExportFormat.Markdown | GuideExportFormat.Html);
        var html = await File.ReadAllTextAsync(result.HtmlPath);

        Assert.Contains("<h2>第 1 步：按下 Tab</h2>", html);
        Assert.DoesNotContain("Created with OpenSteps", html);
    }
}
