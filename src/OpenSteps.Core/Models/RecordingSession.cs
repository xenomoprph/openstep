namespace OpenSteps.Core.Models;

public sealed class RecordingSession
{
    public int SchemaVersion { get; set; } = 1;

    public Guid Id { get; init; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>
    /// 录制完成（停止录制）的时刻，存档列表按它排序——之后再编辑步骤也不会改变顺序。
    /// 旧会话没有这个字段，排序时回落到 <see cref="CreatedAt"/>。
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }

    public string Title { get; set; } = "未命名文档";

    public string SessionDirectory { get; set; } = string.Empty;

    public string OutputDirectory { get; set; } = string.Empty;

    public List<RecordedStep> Steps { get; set; } = [];
}
