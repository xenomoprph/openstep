using System.Runtime.InteropServices;
using System.Text;

namespace OpenSteps.Capture;

/// <summary>
/// 把"按下的是哪个键"翻译成字符（兜底用）。
///
/// 注意：中文/日文输入法下，这里拿到的是**拼音/罗马字**，不是上屏的汉字。
/// 真正的上屏文字由 `UiAutomationService.TryGetFocusedText` 读控件全文 + 前后对比得到。
/// </summary>
internal static class KeyboardTextNative
{
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    private static extern int ToUnicodeEx(
        uint wVirtKey,
        uint wScanCode,
        byte[] lpKeyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
        int cchBuff,
        uint wFlags,
        IntPtr dwhkl);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    /// <summary>取这个按键在当前键盘布局/修饰键状态下产生的字符；取不到为 null。</summary>
    internal static char? TryGetChar(uint vkCode)
    {
        try
        {
            var state = new byte[256];
            if (!GetKeyboardState(state))
            {
                return null;
            }

            var buffer = new StringBuilder(8);
            var layout = GetKeyboardLayout(0);
            var count = ToUnicodeEx(vkCode, MapVirtualKey(vkCode, 0), state, buffer, buffer.Capacity, 0, layout);
            return count > 0 ? buffer[0] : null;
        }
        catch
        {
            return null;
        }
    }
}
