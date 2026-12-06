using OpenSteps.Core.Models;

namespace OpenSteps.Core.Services;

public sealed class StepTitleGenerator
{
    public string Generate(RecordedStep step)
    {
        return GenerateWithReason(step).Title;
    }

    /// <summary>
    /// 标题入口：先按动作生成基础标题，再统一补修饰键前缀
    /// （Ctrl+点击、Ctrl+滚动 这类组合操作，修饰键是信息量最大的部分）。
    /// </summary>
    public StepTitleResult GenerateWithReason(RecordedStep step)
    {
        var core = GenerateCore(step);
        if (string.IsNullOrWhiteSpace(step.Modifiers) || !IsPointerAction(step.ActionType))
        {
            return core;
        }
        return new StepTitleResult($"{step.Modifiers}+{core.Title}", $"{core.Reason} · 含{step.Modifiers}");
    }

    private static bool IsPointerAction(StepActionType actionType) => actionType is
        StepActionType.Click or StepActionType.RightClick or StepActionType.DoubleClick
        or StepActionType.Scroll or StepActionType.DragStart or StepActionType.DragEnd;

    private StepTitleResult GenerateCore(RecordedStep step)
    {
        if (step.ActionType == StepActionType.Scroll && !string.IsNullOrWhiteSpace(step.ScrollDirection))
        {
            var dir = ScrollAggregator.DescribeDirection(step.ScrollDirection);
            var ticks = Math.Max(1, step.ScrollTicks);
            // 滚动不再附带"在某某上"：滚动目标名在不同应用里极不可靠
            // （浏览器只给到标签页、自绘控件给单字），加了反而误导。
            return new StepTitleResult($"{dir}滚动 {ticks} 格", "滚轮");
        }

        if (step.ActionType == StepActionType.DragStart)
        {
            var target = Shorten(step.ElementName) ?? Clean(step.WindowTitle);
            return string.IsNullOrWhiteSpace(target)
                ? new StepTitleResult("按住并开始拖动", "拖拽 · 按下段")
                : new StepTitleResult($"按住“{target}”", "拖拽 · 按下段");
        }

        if (step.ActionType == StepActionType.DragEnd)
        {
            var target = Shorten(step.ElementName) ?? Clean(step.WindowTitle);
            return string.IsNullOrWhiteSpace(target)
                ? new StepTitleResult("松开鼠标", "拖拽 · 松开段")
                : new StepTitleResult($"在“{target}”松开", "拖拽 · 松开段");
        }

        if (step.ActionType == StepActionType.Click && step.HoldDurationMs is >= 400)
        {
            var held = Shorten(step.ElementName) ?? Clean(step.WindowTitle);
            var seconds = (step.HoldDurationMs.Value / 1000.0).ToString("0.0");
            return string.IsNullOrWhiteSpace(held)
                ? new StepTitleResult($"按住 {seconds} 秒", "长按 · 无目标名")
                : new StepTitleResult($"按住“{held}” {seconds} 秒", "长按 · 目标名");
        }

        if (step.ActionType == StepActionType.Shortcut && !string.IsNullOrWhiteSpace(step.ShortcutName))
        {
            return new StepTitleResult($"按下 {step.ShortcutName}", "键盘快捷键");
        }

        if (step.ActionType == StepActionType.SpecialKey && !string.IsNullOrWhiteSpace(step.SpecialKeyName))
        {
            return new StepTitleResult($"按下 {step.SpecialKeyName}", "特殊按键");
        }

        if (step.ActionType == StepActionType.TextEntry)
        {
            var typed = step.InputText?.Trim();
            if (!string.IsNullOrEmpty(typed))
            {
                // 键位口径统一为「输入文本 “X”」：一次输入是一段话，不再拆成「按下 3」。
                // 用「输入文本」而不是「输入」，是为了和「按下 Enter」这类纯按键区分开——
                // 后者没有内容，前者有具体文字，动名词分开读不容易混淆。
                var preview = typed.Length <= 80 ? typed : typed[..80] + "…";
                preview = preview.Replace("\r", " ").Replace("\n", " ");
                return new StepTitleResult($"输入文本 “{preview}”", "输入文本内容");
            }

            if (step.IsSensitiveInput)
            {
                return new StepTitleResult("输入了隐藏内容", "敏感文本输入");
            }

            var target = Clean(step.InputTargetName);
            if (!string.IsNullOrWhiteSpace(target))
            {
                return new StepTitleResult($"在“{target}”输入框中输入文本", "已命名的输入框");
            }

            if (!string.IsNullOrWhiteSpace(step.WindowTitle))
            {
                return new StepTitleResult($"在“{step.WindowTitle}”中输入文本", "窗口标题兜底");
            }

            if (!string.IsNullOrWhiteSpace(step.ProcessName))
            {
                return new StepTitleResult($"在 {step.ProcessName} 中输入文本", "进程名兜底");
            }

            return new StepTitleResult("输入文本", "文本输入兜底");
        }

        var name = Shorten(step.ElementName);
        var controlType = Clean(step.ControlType);
        var verb = GetPointerVerb(step.ActionType);
        var actionName = GetActionName(step.ActionType);

        if (step.UsefulElementFound && !string.IsNullOrWhiteSpace(name))
        {
            if (IsControlType(controlType, "Button"))
            {
                return new StepTitleResult($"{verb}“{name}”按钮", $"{actionName} · 按钮元素名");
            }

            if (IsControlType(controlType, "MenuItem"))
            {
                return step.ActionType == StepActionType.Click
                    ? new StepTitleResult($"打开“{name}”菜单", "点击 · 菜单项元素名")
                    : new StepTitleResult($"{verb}“{name}”菜单", $"{actionName} · 菜单项元素名");
            }

            if (IsControlType(controlType, "Edit"))
            {
                return new StepTitleResult($"{verb}“{name}”输入框", $"{actionName} · 输入框元素名");
            }

            return new StepTitleResult($"{verb}“{name}”", $"{actionName} · 界面元素名");
        }

        if (!string.IsNullOrWhiteSpace(step.WindowTitle))
        {
            return new StepTitleResult($"{verb}“{step.WindowTitle}”", "窗口标题兜底");
        }

        if (!string.IsNullOrWhiteSpace(step.ProcessName))
        {
            return new StepTitleResult($"{verb} {step.ProcessName}", "进程名兜底");
        }

        return new StepTitleResult($"{verb}屏幕位置（{step.ClickX}，{step.ClickY}）", "坐标兜底");
    }

    /// <summary>标题里用的动作词，例如“点击”“右键单击”。</summary>
    private static string GetPointerVerb(StepActionType actionType)
    {
        return actionType switch
        {
            StepActionType.RightClick => "右键单击",
            StepActionType.DoubleClick => "双击",
            StepActionType.DragStart => "按住",
            StepActionType.DragEnd => "松开",
            _ => "点击"
        };
    }

    private static bool IsControlType(string? actual, string expected)
    {
        return actual?.Contains(expected, StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>标题里元素名最多显示的字数（超出截断，避免把整段卡片文字塞进标题）。</summary>
    private const int MaxNameLength = 16;

    /// <summary>把过长的元素名截断成「前 16 字…」，保持标题可读。</summary>
    private static string? Shorten(string? value)
    {
        var cleaned = Clean(value);
        if (cleaned is null || cleaned.Length <= MaxNameLength)
        {
            return cleaned;
        }
        return cleaned[..MaxNameLength] + "…";
    }

    /// <summary>
    /// 名称净化：去掉控制字符（换行会把 Markdown 标题断成两行）、
    /// 并把「纯符号名」（×、…、▾、···）判为无意义——它们进标题会生成「点击“××”」这种零信息文案。
    /// </summary>
    private static string? CleanValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        var cleaned = builder.ToString().Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }

        // 纯符号（没有字母、数字或汉字）⇒ 没有可读信息
        return cleaned.Any(char.IsLetterOrDigit) ? cleaned : null;
    }

    private static string? Clean(string? value)
    {
        return CleanValue(value);
    }

    private static string? CleanLegacy(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>步骤徽章上显示的动作名。</summary>
    public static string GetActionName(StepActionType actionType)
    {
        return actionType switch
        {
            StepActionType.Click => "点击",
            StepActionType.TextEntry => "输入",
            StepActionType.Shortcut => "快捷键",
            StepActionType.SpecialKey => "按键",
            StepActionType.Manual => "手动",
            StepActionType.Scroll => "滚动",
            StepActionType.DragStart => "拖拽",
            StepActionType.DragEnd => "松开",
            StepActionType.RightClick => "右键",
            StepActionType.DoubleClick => "双击",
            _ => "步骤"
        };
    }
}

public sealed record StepTitleResult(string Title, string Reason);
