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
    public void IsPlaceholder_DetectsChromiumWatermark()
    {
        // Chromium 空输入框返回的是"占位提示"，且以 U+FEFF 开头
        Assert.True(TypedTextDiff.IsPlaceholder("\uFEFF\n今天帮你做些什么？"));
        Assert.False(TypedTextDiff.IsPlaceholder("阿宝"));
        Assert.False(TypedTextDiff.IsPlaceholder(""));
        Assert.False(TypedTextDiff.IsPlaceholder(null));
    }

    [Fact]
    public void NormalizeField_TurnsPlaceholderIntoEmpty()
    {
        Assert.Equal(string.Empty, TypedTextDiff.NormalizeField("\uFEFF\n占位文字"));
        Assert.Equal("阿宝", TypedTextDiff.NormalizeField("阿宝"));
        Assert.Null(TypedTextDiff.NormalizeField(null));
    }

    [Fact]
    public void ExtractInserted_IgnoresWatermarkBaseline()
    {
        // 段前读到的是占位提示 ⇒ 归一成空串，整段就是用户输入的内容
        var before = TypedTextDiff.NormalizeField("\uFEFF\n今天帮你做些什么？");
        Assert.Equal("阿宝 ", TypedTextDiff.ExtractInserted(before, "阿宝 "));
    }

    [Fact]
    public void Normalize_UnifiesCarriageReturns()
    {
        Assert.Equal("a\nb\nc", TypedTextDiff.Normalize("a\r\nb\rc"));
    }
}
