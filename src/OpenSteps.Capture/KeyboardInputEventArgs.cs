namespace OpenSteps.Capture;

public sealed class KeyboardInputEventArgs(
    KeyboardInputKind kind,
    string? keyName,
    string? shortcutName,
    int vkCode = 0,
    char? character = null) : EventArgs
{
    public KeyboardInputKind Kind { get; } = kind;

    public string? KeyName { get; } = keyName;

    public string? ShortcutName { get; } = shortcutName;

    /// <summary>虚拟键码（VK_*）。</summary>
    public int VkCode { get; } = vkCode;

    /// <summary>
    /// 按键对应的字符（仅 Text 类事件）。读不到为 null。
    /// ⚠️ 仅作兜底：中文输入法下这里拿到的是拼音字母，真正的上屏文字要靠读控件文本。
    /// </summary>
    public char? Character { get; } = character;
}
