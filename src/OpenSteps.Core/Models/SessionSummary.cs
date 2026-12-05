namespace OpenSteps.Core.Models;

public sealed class SessionSummary
{
    public Guid Id { get; set; }

    public string Title { get; set; } = "未命名文档";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>录制完成时刻（旧会话为空）。用于列表排序，编辑不影响它。</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    public int StepCount { get; set; }

    public string? ThumbnailPath { get; set; }
}
