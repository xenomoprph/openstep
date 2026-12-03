using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

public sealed class StepTitleGeneratorTests
{
    private readonly StepTitleGenerator _generator = new();

    [Fact]
    public void Generate_UsesButtonElementName()
    {
        var step = new RecordedStep { ElementName = "Save", ControlType = "Button", UsefulElementFound = true };

        Assert.Equal("点击“Save”按钮", _generator.Generate(step));
    }

    [Fact]
    public void Generate_UsesMenuItemVerb()
    {
        var step = new RecordedStep { ElementName = "File", ControlType = "MenuItem", UsefulElementFound = true };

        Assert.Equal("打开“File”菜单", _generator.Generate(step));
    }

    [Fact]
    public void Generate_UsesEditFieldText()
    {
        var step = new RecordedStep { ElementName = "Search", ControlType = "Edit", UsefulElementFound = true };

        Assert.Equal("点击“Search”输入框", _generator.Generate(step));
    }

    [Fact]
    public void Generate_FallsBackToWindowTitle()
    {
        var step = new RecordedStep { WindowTitle = "Settings" };

        Assert.Equal("点击“Settings”", _generator.Generate(step));
    }

    [Fact]
    public void Generate_FallsBackToCoordinates()
    {
        var step = new RecordedStep { ClickX = 10, ClickY = 20 };

        Assert.Equal("点击屏幕位置（10，20）", _generator.Generate(step));
    }

    [Fact]
    public void Generate_FallsBackToWindowForGenericContainer()
    {
        var step = new RecordedStep
        {
            WindowTitle = "config.toml - Notepad",
            ControlType = "Pane",
            ClassName = "Microsoft.UI.Content.DesktopChildSiteBridge",
            UsefulElementFound = false
        };

        var result = _generator.GenerateWithReason(step);

        Assert.Equal("点击“config.toml - Notepad”", result.Title);
        Assert.Equal("窗口标题兜底", result.Reason);
    }

    [Fact]
    public void Generate_FallsBackToProcessNameWhenWindowMissing()
    {
        var step = new RecordedStep { ProcessName = "Notepad", ClickX = 10, ClickY = 20 };

        Assert.Equal("点击 Notepad", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesTextEntryTitleForNamedTarget()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.TextEntry,
            InputTargetName = "Search",
            KeyboardInputDetected = true,
            KeyCount = 12
        };

        Assert.Equal("在“Search”输入框中输入", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesTextEntryWindowFallback()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.TextEntry,
            WindowTitle = "config.toml - Notepad",
            KeyboardInputDetected = true,
            KeyCount = 30
        };

        Assert.Equal("在“config.toml - Notepad”中输入文本", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesShortcutTitle()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.Shortcut,
            ShortcutName = "Ctrl+S",
            KeyboardInputDetected = true,
            KeyCount = 1
        };

        Assert.Equal("按下 Ctrl+S", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesSpecialKeyTitle()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.SpecialKey,
            SpecialKeyName = "Enter",
            KeyboardInputDetected = true,
            KeyCount = 1
        };

        Assert.Equal("按下 Enter", _generator.Generate(step));
    }

    [Fact]
    public void Generate_UsesSensitiveTextTitle()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.TextEntry,
            InputTargetName = "Password",
            IsSensitiveInput = true,
            KeyboardInputDetected = true
        };

        var result = _generator.GenerateWithReason(step);

        Assert.Equal("输入了隐藏内容", result.Title);
        Assert.Equal("敏感文本输入", result.Reason);
    }

    [Fact]
    public void Generate_CreatesRightClickButtonTitle()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.RightClick,
            ElementName = "Save",
            ControlType = "Button",
            UsefulElementFound = true
        };

        Assert.Equal("右键单击“Save”按钮", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesDoubleClickItemTitle()
    {
        var step = new RecordedStep
        {
            ActionType = StepActionType.DoubleClick,
            ElementName = "Report.docx",
            ControlType = "ListItem",
            UsefulElementFound = true
        };

        Assert.Equal("双击“Report.docx”", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesRightClickWindowFallback()
    {
        var step = new RecordedStep { ActionType = StepActionType.RightClick, WindowTitle = "File Explorer" };

        Assert.Equal("右键单击“File Explorer”", _generator.Generate(step));
    }

    [Fact]
    public void Generate_CreatesDoubleClickWindowFallback()
    {
        var step = new RecordedStep { ActionType = StepActionType.DoubleClick, WindowTitle = "File Explorer" };

        Assert.Equal("双击“File Explorer”", _generator.Generate(step));
    }

    [Fact]
    public void Generate_UsesDoubleQuotesWhenNameContainsSingleQuote()
    {
        var step = new RecordedStep
        {
            ElementName = "Owner's Manual",
            ControlType = "Button",
            UsefulElementFound = true
        };

        Assert.Equal("点击“Owner's Manual”按钮", _generator.Generate(step));
    }
}