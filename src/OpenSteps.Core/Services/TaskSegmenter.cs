using OpenSteps.Core.Models;

namespace OpenSteps.Core.Services;

/// <summary>
/// 一段「任务」：从某个起点步骤开始，到**下一处起点之前**（含两端，编号为 1 起的步骤号）。
/// <see cref="IsUnassigned"/>＝第一处起点之前的那些步骤（没有任务归属，导出时单列一节）。
/// </summary>
public sealed class TaskSegment
{
    public int StartIndex { get; init; }

    public int EndIndex { get; init; }

    public string? Title { get; init; }

    /// <summary>色板编号；未分组为 -1。</summary>
    public int ColorIndex { get; init; }

    public bool IsUnassigned { get; init; }

    public int StepCount => EndIndex - StartIndex + 1;
}

/// <summary>
/// 任务分段的**唯一推导实现**：段界只由「起点标记」决定，不额外存分段表。
/// 因此删除/移动/插入步骤后不会留下悬空引用——重新推导即可。
///
/// 纯逻辑、无 WPF 依赖 ⇒ 可直接单测（见 TaskSegmenterTests）。
/// </summary>
public static class TaskSegmenter
{
    /// <summary>色板容量。App 层的实际色值按同一下标取用；这里只关心"有多少种"。</summary>
    public const int PaletteSize = 8;

    /// <summary>按起点推导全部区段（含开头的未分组段）。没有任何起点 ⇒ 返回空列表。</summary>
    public static IReadOnlyList<TaskSegment> Build(IReadOnlyList<RecordedStep> steps)
    {
        if (steps.Count == 0)
        {
            return [];
        }

        var starts = new List<int>();
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].IsTaskStart)
            {
                starts.Add(i);
            }
        }

        if (starts.Count == 0)
        {
            return [];
        }

        var segments = new List<TaskSegment>();
        if (starts[0] > 0)
        {
            segments.Add(new TaskSegment
            {
                StartIndex = 1,
                EndIndex = starts[0],
                ColorIndex = -1,
                IsUnassigned = true
            });
        }

        for (var k = 0; k < starts.Count; k++)
        {
            var from = starts[k];
            var to = k + 1 < starts.Count ? starts[k + 1] - 1 : steps.Count - 1;
            var step = steps[from];
            segments.Add(new TaskSegment
            {
                StartIndex = from + 1,
                EndIndex = to + 1,
                // 未命名的任务不在这里编名（导出时才需要序号），先留空
                Title = string.IsNullOrWhiteSpace(step.TaskTitle) ? null : step.TaskTitle!.Trim(),
                ColorIndex = step.TaskColorIndex >= 0 && step.TaskColorIndex < PaletteSize ? step.TaskColorIndex : 0
            });
        }

        return segments;
    }

    /// <summary>
    /// 刷新每一步的**视图派生字段**（所属任务名/颜色、起点染色号）。
    /// 标记变化后必须调用；否则界面会读到旧值（族 F1）。
    /// </summary>
    public static void Stamp(IReadOnlyList<RecordedStep> steps)
    {
        var segments = Build(steps);
        var colorByStepIndex = new Dictionary<int, int>();
        var titleByStepIndex = new Dictionary<int, string?>();

        foreach (var segment in segments)
        {
            for (var number = segment.StartIndex; number <= segment.EndIndex; number++)
            {
                colorByStepIndex[number] = segment.ColorIndex;
                titleByStepIndex[number] = segment.IsUnassigned ? null : segment.Title;
            }
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var number = i + 1;
            var step = steps[i];
            var color = colorByStepIndex.TryGetValue(number, out var c) ? c : -1;
            step.EffectiveTaskColorIndex = color;
            step.EffectiveTaskTitle = titleByStepIndex.TryGetValue(number, out var t) ? t : null;
            step.TaskStartTintIndex = step.IsTaskStart && step.TaskColorIndex >= 0 ? step.TaskColorIndex : -1;
        }
    }

    /// <summary>
    /// 下一个可用色号：**从还没被占用的颜色里选**（不是纯随机——纯随机在 4~5 个任务时很容易撞色，
    /// 段界就看不出来了）。全部用满时按顺序轮转。
    /// </summary>
    public static int NextFreeColorIndex(IReadOnlyList<RecordedStep> steps)
    {
        var used = new HashSet<int>();
        foreach (var step in steps)
        {
            if (step.IsTaskStart && step.TaskColorIndex >= 0 && step.TaskColorIndex < PaletteSize)
            {
                used.Add(step.TaskColorIndex);
            }
        }

        for (var i = 0; i < PaletteSize; i++)
        {
            if (!used.Contains(i))
            {
                return i;
            }
        }

        return used.Count % PaletteSize;
    }

    /// <summary>导出用的任务名：有名字用名字，没有就用「任务 N」（N 为该任务在本文档里的序号，从未分组的下一段开始数）。</summary>
    public static string ResolveTitle(TaskSegment segment, int taskOrdinal)
    {
        return string.IsNullOrWhiteSpace(segment.Title) ? $"任务 {taskOrdinal}" : segment.Title!.Trim();
    }
}
