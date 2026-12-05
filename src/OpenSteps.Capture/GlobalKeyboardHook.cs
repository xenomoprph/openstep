using System.Runtime.InteropServices;

namespace OpenSteps.Capture;

public sealed class GlobalKeyboardHook : IDisposable
{
    private readonly Func<bool> _shouldIgnoreKeyboard;
    private readonly NativeMethods.LowLevelHookProc _callback;
    private IntPtr _hookHandle;

    public GlobalKeyboardHook(Func<bool>? shouldIgnoreKeyboard = null)
    {
        _shouldIgnoreKeyboard = shouldIgnoreKeyboard ?? (() => false);
        _callback = HookCallback;
    }

    public event EventHandler<KeyboardInputEventArgs>? KeyboardInputCaptured;

    public bool IsRunning => _hookHandle != IntPtr.Zero;

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _callback, IntPtr.Zero, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Unable to install the global keyboard hook.");
        }
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        NativeMethods.UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
    }

    public void Dispose()
    {
        Stop();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == NativeMethods.WM_KEYDOWN || wParam == NativeMethods.WM_SYSKEYDOWN))
        {
            try
            {
                // 忽略判断要放在 try 内：它会访问窗口句柄，窗口状态异常时可能抛异常，
                // 而这个异常若发生在 try 之外会直接穿出回调导致进程终止。
                if (_shouldIgnoreKeyboard())
                {
                    return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                }

                var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var captured = ClassifyKey((int)data.VkCode);
                if (captured is not null)
                {
                    KeyboardInputCaptured?.Invoke(this, captured);
                }
            }
            catch
            {
                // Keyboard capture should never interrupt the target application or the hook chain.
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static KeyboardInputEventArgs? ClassifyKey(int vkCode)
    {
        var ctrl = IsDown(0x11) || IsDown(0xA2) || IsDown(0xA3);
        var alt = IsDown(0x12) || IsDown(0xA4) || IsDown(0xA5);
        var shift = IsDown(0x10) || IsDown(0xA0) || IsDown(0xA1);
        var win = IsDown(0x5B) || IsDown(0x5C);

        // 裸修饰键本身不记（否则每次按 Ctrl 都会多一条噪音）
        if (IsBareModifier(vkCode))
        {
            return null;
        }

        var modifiers = BuildModifierText(ctrl, alt, shift, win);

        // 白名单里的高频快捷键保持原有简洁写法
        if (ctrl && !alt && !shift && !win)
        {
            var shortcut = vkCode switch
            {
                0x41 => "Ctrl+A",
                0x43 => "Ctrl+C",
                0x53 => "Ctrl+S",
                0x56 => "Ctrl+V",
                0x5A => "Ctrl+Z",
                _ => null
            };

            if (shortcut is not null)
            {
                return new KeyboardInputEventArgs(KeyboardInputKind.Shortcut, null, shortcut);
            }
        }

        var special = vkCode switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Escape",
            0x2E => "Delete",
            0x25 => "Left Arrow",
            0x26 => "Up Arrow",
            0x27 => "Right Arrow",
            0x28 => "Down Arrow",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x2D => "Insert",
            0x73 => "F4",
            >= 0x70 and <= 0x7B => $"F{vkCode - 0x6F}",
            _ => null
        };

        // 关键修复：有修饰键时，功能键（Tab / 方向键 / F1-F12 / 字母数字…）一律记成组合键。
        // 旧逻辑在这里直接返回「按下 Tab」，把 Alt 丢掉 —— Alt+Tab 因此永远识别不出。
        if (modifiers is not null)
        {
            var keyName = special ?? PlainKeyName(vkCode);
            return keyName is null
                ? null
                : new KeyboardInputEventArgs(KeyboardInputKind.Shortcut, null, $"{modifiers}+{keyName}");
        }

        if (special is not null)
        {
            return new KeyboardInputEventArgs(KeyboardInputKind.SpecialKey, special, null);
        }

        if (IsPrintableTypingKey(vkCode) || vkCode == 0x20)
        {
            // 同时给出字符：中文输入法下这里只是拼音字母，仅当"读不到控件文本"时用作兜底。
            return new KeyboardInputEventArgs(
                KeyboardInputKind.Text,
                shift ? "Shift+Text" : "Text",
                null,
                vkCode,
                KeyboardTextNative.TryGetChar((uint)vkCode));
        }

        return null;
    }

    private static bool IsBareModifier(int vkCode) => vkCode is
        0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    private static string? BuildModifierText(bool ctrl, bool alt, bool shift, bool win)
    {
        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        return parts.Count == 0 ? null : string.Join("+", parts);
    }

    /// <summary>普通按键的可读名（字母/数字/常用符号），用于拼「Alt+Tab」这类组合。</summary>
    private static string? PlainKeyName(int vkCode)
    {
        if (vkCode is >= 0x41 and <= 0x5A) return ((char)vkCode).ToString();
        if (vkCode is >= 0x30 and <= 0x39) return ((char)vkCode).ToString();
        if (vkCode == 0x20) return "Space";
        return null;
    }

    private static bool IsPrintableTypingKey(int vkCode)
    {
        return vkCode is >= 0x30 and <= 0x39
            or >= 0x41 and <= 0x5A
            or >= 0x60 and <= 0x6F
            or >= 0xBA and <= 0xC0
            or >= 0xDB and <= 0xDE;
    }

    private static bool IsDown(int virtualKey)
    {
        return (NativeMethods.GetAsyncKeyState(virtualKey) & unchecked((short)0x8000)) != 0;
    }
}
