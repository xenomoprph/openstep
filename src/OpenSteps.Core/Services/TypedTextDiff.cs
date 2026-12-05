namespace OpenSteps.Core.Services;

/// <summary>
/// 从「输入前」与「输入后」的控件文本里提取这一次真正新增的内容。
///
/// 为什么不靠按键拼字：中文/日文等输入法里，按键是拼音/罗马字，**上屏的是汉字**；
/// 直接拼按键会得到 "nihao" 而不是 "你好"。读控件文本再做前后对比，就能拿到真正的上屏文字
/// （顺带把粘贴、自动补全、语音输入也一起覆盖了）。
/// </summary>
public static class TypedTextDiff
{
    /// <summary>统一换行：编辑控件有的给 \r\n、有的给 \n、有的给 \r。</summary>
    public static string Normalize(string? value)
    {
        return value is null
            ? string.Empty
            : value.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    /// <summary>
    /// Chromium 会把空输入框的"占位提示"（水印文字）也当成内容返回，且以 \uFEFF 开头。
    /// 识别出来当空串处理，否则会被误当成"用户已经输入过的内容"。
    /// </summary>
    public static bool IsPlaceholder(string? text)
    {
        return text is { Length: > 0 } && text[0] == '\uFEFF';
    }

    /// <summary>占位提示归一成空串，其余原样返回。</summary>
    public static string? NormalizeField(string? text)
    {
        return IsPlaceholder(text) ? string.Empty : text;
    }

    /// <summary>
    /// 返回「before → after」之间新增的文字；before/after 任一为 null（读取失败）时返回 null，
    /// 由调用方退回按键缓冲。两段相同 ⇒ 空字符串（有输入动作但没有新增内容）。
    ///
    /// 算法：最长公共前缀 + 最长公共后缀，中间那段就是插入内容。
    /// 这样无论插入点在末尾、中间还是替换了一段选区，都能拿到新内容。
    /// </summary>
    public static string? ExtractInserted(string? before, string? after)
    {
        if (before is null || after is null)
        {
            return null;
        }

        var b = Normalize(before);
        var a = Normalize(after);
        if (string.Equals(b, a, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var max = Math.Min(b.Length, a.Length);
        var prefix = 0;
        while (prefix < max && b[prefix] == a[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        // 后缀不能越过前缀（否则纯插入且前后重叠时会算成负长度）
        while (suffix < max - prefix && b[b.Length - 1 - suffix] == a[a.Length - 1 - suffix])
        {
            suffix++;
        }

        var insertedLength = a.Length - prefix - suffix;
        if (insertedLength <= 0)
        {
            return string.Empty;
        }

        return a.Substring(prefix, insertedLength);
    }
}
