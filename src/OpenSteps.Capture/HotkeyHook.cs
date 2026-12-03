using System.Runtime.InteropServices;

namespace OpenSteps.Capture;

/// <summary>
/// 常驻的全局快捷键监听。
/// 复用 GlobalKeyboardHook 依赖的同一套系统钩子底层，
/// 但只关心用户设置的那个组合键，触发后回调。
/// 修饰键（Ctrl / Alt / Shift）用系统函数判断，不占用记录步骤的键盘钩子。
/// </summary>
public sealed class HotkeyHook : IDisposable
{
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    private readonly NativeMethods.LowLevelHookProc _callback;
    private readonly HashSet<uint> _pressedKeys = [];
    private IntPtr _hookHandle;

    public HotkeyHook()
    {
        _callback = HookCallback;
    }

    /// <summary>快捷键按下时触发，参数为用户设置的组合键文本，如 Ctrl+Alt+R。</summary>
    public event EventHandler<string>? HotkeyPressed;

    /// <summary>当前要监听的快捷键文本，例如 F9、Ctrl+Alt+R。为空则停用。</summary>
    public string Hotkey { get; set; } = string.Empty;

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
            throw new InvalidOperationException("Unable to install the hotkey hook.");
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
        if (nCode >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var isDown = wParam == NativeMethods.WM_KEYDOWN || wParam == NativeMethods.WM_SYSKEYDOWN;
                var isUp = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;

                if (isUp)
                {
                    // 释放时从按下集合移除，下一次按下才算新的一次按键。
                    _pressedKeys.Remove(data.VkCode);
                }
                else if (isDown && !string.IsNullOrWhiteSpace(Hotkey))
                {
                    // 按住键时系统会持续发 WM_KEYDOWN，用集合去重：
                    // 只有在没记录过按下的情况下才当作一次新按键。
                    if (!_pressedKeys.Add(data.VkCode))
                    {
                        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                    }

                    var pressed = BuildCombo((int)data.VkCode);
                    // 只匹配完整的组合键：按下时修饰键已经在栈里，
                    // 因此 F9 单独按就是 "F9"，Ctrl+R 则是 "Ctrl+R"。
                    if (string.Equals(pressed, Hotkey, StringComparison.OrdinalIgnoreCase))
                    {
                        HotkeyPressed?.Invoke(this, pressed);
                    }
                }
            }
            catch
            {
                // 快捷键监听不能打断目标程序或钩子链。
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <summary>把按键码加上当前按下的修饰键，拼成组合键文本。</summary>
    internal static string BuildCombo(int vkCode)
    {
        var key = KeyName(vkCode);
        var parts = new List<string>();

        if (IsDown(0x11) || IsDown(0xA2) || IsDown(0xA3))
        {
            parts.Add("Ctrl");
        }
        if (IsDown(0x12) || IsDown(0xA4) || IsDown(0xA5))
        {
            parts.Add("Alt");
        }
        if (IsDown(0x10) || IsDown(0xA0) || IsDown(0xA1))
        {
            parts.Add("Shift");
        }

        // 修饰键本身不作为快捷键主体，避免单独按 Ctrl 就触发。
        if (key is "Ctrl" or "Alt" or "Shift")
        {
            return string.Empty;
        }

        parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>把虚拟按键码转成显示名。功能键、字母、数字、常用符号。</summary>
    internal static string KeyName(int vkCode)
    {
        if (vkCode >= 0x70 && vkCode <= 0x87)
        {
            return "F" + (vkCode - 0x6F);
        }
        if (vkCode >= 0x41 && vkCode <= 0x5A)
        {
            return ((char)vkCode).ToString();
        }
        if (vkCode >= 0x30 && vkCode <= 0x39)
        {
            return ((char)vkCode).ToString();
        }
        return vkCode switch
        {
            0x11 or 0xA2 or 0xA3 => "Ctrl",
            0x12 or 0xA4 or 0xA5 => "Alt",
            0x10 or 0xA0 or 0xA1 => "Shift",
            0x0D => "Enter",
            0x20 => "Space",
            0x09 => "Tab",
            0x1B => "Esc",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PageUp",
            0x22 => "PageDown",
            _ => "VK" + vkCode
        };
    }

    /// <summary>主动读取当前按下的键，供界面上"点一下再按键"的捕获流程使用。</summary>
    public static string CapturePressedCombo()
    {
        // 只接受功能键（F1-F12）或带 Ctrl/Alt/Shift 的组合键。
        // 单独一个字母很容易被日常打字误触，导致快捷键被悄悄改掉。
        var hasModifier = IsDown(0x11) || IsDown(0xA2) || IsDown(0xA3)
            || IsDown(0x12) || IsDown(0xA4) || IsDown(0xA5)
            || IsDown(0x10) || IsDown(0xA0) || IsDown(0xA1);

        // 关键：必须先确认这个键真的处于按下状态，再拼组合键文本。
        // 否则 BuildCombo 对任何键码都会返回非空字符串，循环第一次就误捕获 F1。
        for (var vk = 0x70; vk <= 0x81; vk++) // F1-F12
        {
            if (IsDown(vk))
            {
                return BuildCombo(vk);
            }
        }

        if (!hasModifier)
        {
            return string.Empty;
        }

        for (var vk = 0x41; vk <= 0x5A; vk++) // A-Z
        {
            if (IsDown(vk))
            {
                return BuildCombo(vk);
            }
        }
        return string.Empty;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool IsDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;
}
