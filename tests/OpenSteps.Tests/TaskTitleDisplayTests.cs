using OpenSteps.Core.Models;

namespace OpenSteps.Tests;

/// <summary>
/// 任务名的"常驻显示"判据。
///
/// 背景：任务名原来只在"双击进入编辑"时出现，提交后就被折叠 ⇒ 用户看不到自己刚起的名字。
/// 改成常驻显示后，需要一条明确的判据决定"这一行要不要占位"：
/// 有名字就显示，没名字且没在编辑就隐藏（否则每张任务起点卡片都挂一个空输入框）。
/// </summary>
public sealed class TaskTitleDisplayTests
{
    [Fact]
    public void HasTaskTitle_TrueWhenNamed()
    {
        Assert.True(new RecordedStep { TaskTitle = "整理素材" }.HasTaskTitle);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void HasTaskTitle_FalseWhenEmptyOrWhitespace(string? title)
    {
        Assert.False(new RecordedStep { TaskTitle = title }.HasTaskTitle);
    }

    [Fact]
    public void HasTaskTitle_IgnoresEditingFlag()
    {
        // 编辑态是另一条支路（编辑框要出现），这里只回答"有没有名字"
        var step = new RecordedStep { TaskTitle = null, IsTaskTitleEditing = true };
        Assert.False(step.HasTaskTitle);

        step.TaskTitle = "新任务";
        Assert.True(step.HasTaskTitle);
    }
}
