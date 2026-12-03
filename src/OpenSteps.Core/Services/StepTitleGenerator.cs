using OpenSteps.Core.Models;

namespace OpenSteps.Core.Services;

public sealed class StepTitleGenerator
{
    public string Generate(RecordedStep step)
    {
        return GenerateWithReason(step).Title;
    }

    public StepTitleResult GenerateWithReason(RecordedStep step)
    {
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
            if (step.IsSensitiveInput)
            {
                return new StepTitleResult("输入了隐藏内容", "敏感文本输入");
            }

            var target = Clean(step.InputTargetName);
            if (!string.IsNullOrWhiteSpace(target))
            {
                return new StepTitleResult($"在“{target}”输入框中输入", "已命名的输入框");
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

        var name = Clean(step.ElementName);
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
            _ => "点击"
        };
    }

    private static bool IsControlType(string? actual, string expected)
    {
        return actual?.Contains(expected, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string? Clean(string? value)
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
            StepActionType.RightClick => "右键",
            StepActionType.DoubleClick => "双击",
            _ => "步骤"
        };
    }
}

public sealed record StepTitleResult(string Title, string Reason);
