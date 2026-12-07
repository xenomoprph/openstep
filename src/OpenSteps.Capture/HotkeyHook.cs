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

    /// <summary>
    /// 录制期间要"独占"的键（虚拟键码）。设了它、且 <see cref="InterceptGate"/> 为真时，
    /// 这个键的**每一次**按下都会被吞掉，不区分修饰键、也不放过长按产生的重复按键。
    /// 用途：反引号（键帽「·」）既是注释功能键又是可打印字符，漏一次就会在目标程序里留下一个字符。
    /// </summary>
    public int? InterceptVirtualKey { get; set; }

    /// <summary>
    /// 是否处于"需要独占该键"的状态（例如：录制中、且没在写注释/没在改键）。
    /// 未设置时视为常开。
    /// </summary>
    public Func<bool>? InterceptGate { get; set; }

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
                else if (isDown)
                {
                    var vk = (int)data.VkCode;

                    // ── 录制期的「独占键」优先于一切组合键判断 ──
                    // 旧实现只在 BuildCombo 完全等于 Hotkey 时才吞键，于是两种情形漏字符：
                    // ① 长按产生的重复 WM_KEYDOWN 走了去重分支 ⇒ 放行；
                    // ② 伴随 Shift 等修饰键（输入法切换后的常见状态）时组合串变成 "Shift+`" ⇒ 不匹配。
                    // 现在按**虚拟键码**判断：只要在录制中、且是那个键，一律吞掉，重复按键也吞；
                    // 但只在该键是"可打印字符"时启用（功能键不会泄漏字符，没必要改变其原有行为）。
                    if (ShouldIntercept(vk, InterceptVirtualKey, InterceptGate?.Invoke() ?? true))
                    {
                        // 长按时只触发一次注释框，避免连续弹出。
                        if (_pressedKeys.Add((uint)vk))
                        {
                            HotkeyPressed?.Invoke(this, KeyName(vk));
                        }

                        return (IntPtr)1;
                    }

                    if (!string.IsNullOrWhiteSpace(Hotkey))
                    {
                        // 按住键时系统会持续发 WM_KEYDOWN，用集合去重：
                        // 只有在没记录过按下的情况下才当作一次新按键。
                        if (!_pressedKeys.Add(data.VkCode))
                        {
                            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                        }

                        var pressed = BuildCombo(vk);
                        // 只匹配完整的组合键：按下时修饰键已经在栈里，
                        // 因此 F9 单独按就是 "F9"，Ctrl+R 则是 "Ctrl+R"。
                        if (string.Equals(pressed, Hotkey, StringComparison.OrdinalIgnoreCase))
                        {
                            HotkeyPressed?.Invoke(this, pressed);

                            // 可打印字符当热键（例如 ` 注释键）必须"吞掉"这一次按键，
                            // 否则热键触发了、目标程序里还会多打出一个字符。
                            if (IsPrintableKey(vk))
                            {
                                return (IntPtr)1;
                            }
                        }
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
    public static string KeyName(int vkCode)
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
            0xC0 => "`",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            0x21 => "PageUp",
            0x22 => "PageDown",
            _ => "VK" + vkCode
        };
    }

    /// <summary>
    /// 把设置里存的"单键"文本反查成虚拟键码（F1–F24 / 字母数字 / 常用符号）。
    /// 用途：可打印键在录制钩子里是 Text 事件（KeyName 只有 "Text"），只能靠键码判断它是不是热键。
    /// 组合键（含 '+'）返回 null。
    /// </summary>
    public static int? ParseVirtualKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains('+'))
        {
            return null;
        }

        var text = key.Trim();
        if (text.Length == 1)
        {
            var ch = text[0];
            if (ch is >= 'A' and <= 'Z')
            {
                return ch;
            }
            if (ch is >= 'a' and <= 'z')
            {
                return char.ToUpperInvariant(ch);
            }
            if (ch is >= '0' and <= '9')
            {
                return ch;
            }
        }

        return text switch
        {
            "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73,
            "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77,
            "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A, "F12" => 0x7B,
            "F13" => 0x7C, "F14" => 0x7D, "F15" => 0x7E, "F16" => 0x7F,
            "F17" => 0x80, "F18" => 0x81, "F19" => 0x82, "F20" => 0x83,
            "F21" => 0x84, "F22" => 0x85, "F23" => 0x86, "F24" => 0x87,
            "Space" => 0x20,
            "Enter" => 0x0D,
            "Tab" => 0x09,
            "Esc" => 0x1B,
            "Delete" => 0x2E,
            "Home" => 0x24,
            "End" => 0x23,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            "`" => 0xC0,
            "·" => 0xC0,   // 中文输入法下这个键的键帽常印成「·」，两种写法都认
            "-" => 0xBD,
            "=" => 0xBB,
            "[" => 0xDB,
            "]" => 0xDD,
            "\\" => 0xDC,
            ";" => 0xBA,
            "'" => 0xDE,
            "," => 0xBC,
            "." => 0xBE,
            "/" => 0xBF,
            _ => null
        };
    }

    /// <summary>这个键按下会不会产生字符（字母、数字、空格、符号）。</summary>
    internal static bool IsPrintableKey(int vkCode)
    {
        return vkCode == 0x20
            || vkCode is >= 0x30 and <= 0x39
            or >= 0x41 and <= 0x5A
            or >= 0x60 and <= 0x6F
            or >= 0xBA and <= 0xC0
            or >= 0xDB and <= 0xDE;
    }

    /// <summary>
    /// 录制期「独占键」判据：只拦**可打印字符**键（它们才会在目标程序里留下字符）；
    /// 功能键不拦——按 F8 之类本来就不产字符，改变其行为属于多余的副作用。
    /// 判定只看虚拟键码，因此不受 Shift/输入法状态影响。
    /// </summary>
    public static bool ShouldIntercept(int vkCode, int? interceptVirtualKey, bool gateOpen)
    {
        return gateOpen
            && interceptVirtualKey is { } target
            && target == vkCode
            && IsPrintableKey(vkCode);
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
