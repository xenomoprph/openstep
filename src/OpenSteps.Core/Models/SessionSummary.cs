using System.ComponentModel;

namespace OpenSteps.Core.Models;

/// <summary>
/// 存档列表用的轻量摘要（不含步骤明细）。
/// 实现 <see cref="INotifyPropertyChanged"/> 只为让「星标」能即时回显：
/// 点星标后由界面立刻变色，不必等重新加载整个列表。
/// </summary>
public sealed class SessionSummary : INotifyPropertyChanged
{
    private bool _isStarred;

    public Guid Id { get; set; }

    public string Title { get; set; } = "未命名文档";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>录制完成时刻（旧会话为空）。用于列表排序，编辑不影响它。</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    public int StepCount { get; set; }

    public string? ThumbnailPath { get; set; }

    /// <summary>
    /// 星标（收藏 / 锁定）。加星标的条目删除前需二次确认。
    /// 改动即通知界面——星标按钮的高亮 / 灰色状态直接绑这个属性。
    /// </summary>
    public bool IsStarred
    {
        get => _isStarred;
        set
        {
            if (_isStarred == value)
            {
                return;
            }

            _isStarred = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsStarred)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
