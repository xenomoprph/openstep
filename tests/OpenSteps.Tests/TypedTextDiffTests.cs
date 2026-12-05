using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

/// <summary>
/// 「输入前 → 输入后」控件全文的差异提取。这是"输入了什么"能在中文输入法下也正确的关键：
/// 按键给的是拼音，上屏的是汉字，只有读控件文本才知道真正输入了什么。
/// </summary>
public sealed class TypedTextDiffTests
{
    [Fact]
    public void ExtractInserted_ReturnsTailWhenTypingAtEnd()
    {
        Assert.Equal("333", TypedTextDiff.ExtractInserted("备注：", "备注：333"));
    }

    [Fact]
    public void ExtractInserted_ReturnsMiddleWhenTypingInMiddle()
    {
        Assert.Equal("cd", TypedTextDiff.ExtractInserted("abef", "abcdef"));
    }

    [Fact]
    public void ExtractInserted_ReturnsReplacementForSelectedText()
    {
        Assert.Equal("123", TypedTextDiff.ExtractInserted("abcXYZ", "abc123"));
    }

    [Fact]
    public void ExtractInserted_ReturnsEmptyWhenNothingChanged()
    {
        Assert.Equal(string.Empty, TypedTextDiff.ExtractInserted("same", "same"));
    }

    [Fact]
    public void ExtractInserted_ReturnsEmptyWhenTextWasDeleted()
    {
        Assert.Equal(string.Empty, TypedTextDiff.ExtractInserted("abcdef", "abc"));
    }

    [Fact]
    public void ExtractInserted_ReturnsNullWhenSnapshotMissing()
    {
        Assert.Null(TypedTextDiff.ExtractInserted(null, "anything"));
        Assert.Null(TypedTextDiff.ExtractInserted("anything", null));
    }

    [Fact]
    public void ExtractInserted_NormalizesLineBreaks()
    {
        Assert.Equal("你好", TypedTextDiff.ExtractInserted("a\r\nb", "a\r\nb你好"));
        Assert.Equal("第二行", TypedTextDiff.ExtractInserted("第一行\n", "第一行\n第二行"));
    }

    [Fact]
    public void ExtractInserted_HandlesChineseSentenceCommittedByIme()
    {
        // 输入法上屏：按键是拼音，控件文本里出现的是汉字
        Assert.Equal("这是一段话", TypedTextDiff.ExtractInserted("标题：", "标题：这是一段话"));
    }

    [Fact]
    public void Normalize_UnifiesCarriageReturns()
    {
        Assert.Equal("a\nb\nc", TypedTextDiff.Normalize("a\r\nb\rc"));
    }
}
