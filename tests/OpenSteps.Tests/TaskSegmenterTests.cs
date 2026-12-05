using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

public sealed class TaskSegmenterTests
{
    private static List<RecordedStep> Steps(int count)
    {
        var steps = new List<RecordedStep>();
        for (var i = 1; i <= count; i++)
        {
            steps.Add(new RecordedStep { Index = i, GeneratedTitle = $"第 {i} 步" });
        }

        return steps;
    }

    [Fact]
    public void Build_NoStarts_ReturnsEmpty()
    {
        Assert.Empty(TaskSegmenter.Build(Steps(5)));
        Assert.Empty(TaskSegmenter.Build([]));
    }

    [Fact]
    public void Build_SingleStartAtFirst_CoversWholeList()
    {
        var steps = Steps(5);
        steps[0].IsTaskStart = true;
        steps[0].TaskTitle = "  打开文件夹  ";
        steps[0].TaskColorIndex = 2;

        var segments = TaskSegmenter.Build(steps);

        var segment = Assert.Single(segments);
        Assert.Equal(1, segment.StartIndex);
        Assert.Equal(5, segment.EndIndex);
        Assert.Equal(2, segment.ColorIndex);
        Assert.Equal("打开文件夹", segment.Title);
        Assert.False(segment.IsUnassigned);
        Assert.Equal(5, segment.StepCount);
    }

    [Fact]
    public void Build_StepsBeforeFirstStart_BecomeUnassignedSegment()
    {
        var steps = Steps(6);
        steps[2].IsTaskStart = true;   // 第 3 步
        steps[2].TaskColorIndex = 0;

        var segments = TaskSegmenter.Build(steps);

        Assert.Equal(2, segments.Count);
        Assert.True(segments[0].IsUnassigned);
        Assert.Equal(1, segments[0].StartIndex);
        Assert.Equal(2, segments[0].EndIndex);
        Assert.Equal(-1, segments[0].ColorIndex);

        Assert.False(segments[1].IsUnassigned);
        Assert.Equal(3, segments[1].StartIndex);
        Assert.Equal(6, segments[1].EndIndex);
    }

    [Fact]
    public void Build_EachStartEndsAtNextStartMinusOne()
    {
        var steps = Steps(9);
        steps[0].IsTaskStart = true;   // 1
        steps[3].IsTaskStart = true;   // 4
        steps[8].IsTaskStart = true;   // 9（最后一步自己成段）

        var segments = TaskSegmenter.Build(steps);

        Assert.Equal(3, segments.Count);
        Assert.Equal((1, 3), (segments[0].StartIndex, segments[0].EndIndex));
        Assert.Equal((4, 8), (segments[1].StartIndex, segments[1].EndIndex));
        Assert.Equal((9, 9), (segments[2].StartIndex, segments[2].EndIndex));
    }

    [Fact]
    public void ResolveTitle_UsesOrdinalForUnnamedTask()
    {
        var segment = new TaskSegment { StartIndex = 3, EndIndex = 4, ColorIndex = 1 };

        Assert.Equal("任务 2", TaskSegmenter.ResolveTitle(segment, 2));
        Assert.Equal("打开文件夹", TaskSegmenter.ResolveTitle(
            new TaskSegment { StartIndex = 1, EndIndex = 2, ColorIndex = 0, Title = " 打开文件夹 " }, 1));
    }

    [Fact]
    public void NextFreeColorIndex_SkipsUsedColors()
    {
        var steps = Steps(4);
        steps[0].IsTaskStart = true;
        steps[0].TaskColorIndex = 0;
        steps[1].IsTaskStart = true;
        steps[1].TaskColorIndex = 2;

        Assert.Equal(1, TaskSegmenter.NextFreeColorIndex(steps));
    }

    [Fact]
    public void NextFreeColorIndex_WhenAllUsed_Rotates()
    {
        var steps = Steps(TaskSegmenter.PaletteSize);
        for (var i = 0; i < TaskSegmenter.PaletteSize; i++)
        {
            steps[i].IsTaskStart = true;
            steps[i].TaskColorIndex = i;
        }

        var next = TaskSegmenter.NextFreeColorIndex(steps);

        Assert.InRange(next, 0, TaskSegmenter.PaletteSize - 1);
    }

    [Fact]
    public void Stamp_WritesEffectiveColorTitleAndStartTint()
    {
        var steps = Steps(5);
        steps[1].IsTaskStart = true;        // 第 2 步起，色号 3
        steps[1].TaskColorIndex = 3;
        steps[1].TaskTitle = "测试功能";

        TaskSegmenter.Stamp(steps);

        // 第 1 步：未分组
        Assert.Equal(-1, steps[0].EffectiveTaskColorIndex);
        Assert.Null(steps[0].EffectiveTaskTitle);
        Assert.Equal(-1, steps[0].TaskStartTintIndex);

        // 第 2–5 步：属于同一任务
        for (var i = 1; i < 5; i++)
        {
            Assert.Equal(3, steps[i].EffectiveTaskColorIndex);
            Assert.Equal("测试功能", steps[i].EffectiveTaskTitle);
        }

        // 只有起点染自己的徽章；后续步骤的徽章保持白色（线条才染色）
        Assert.Equal(3, steps[1].TaskStartTintIndex);
        Assert.Equal(-1, steps[2].TaskStartTintIndex);
    }

    [Fact]
    public void Stamp_WithoutTasks_ClearsEverything()
    {
        var steps = Steps(3);
        steps[0].EffectiveTaskColorIndex = 5;
        steps[0].TaskStartTintIndex = 5;

        TaskSegmenter.Stamp(steps);

        Assert.All(steps, step => Assert.Equal(-1, step.EffectiveTaskColorIndex));
        Assert.All(steps, step => Assert.Equal(-1, step.TaskStartTintIndex));
    }
}
