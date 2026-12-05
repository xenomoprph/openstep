using System.Runtime.InteropServices;

namespace OpenSteps.Capture;

/// <summary>
/// 判断"当前是否有输入法正在组字"（候选栏还没上屏）。
///
/// 为什么需要：中文输入时，退格常常是在删拼音/候选词，此时控件里的**已上屏文字并没有变**。
/// 若把这种退格也当成"删除一个字符"，一次正常的输入就会被切成好几段步骤。
///
/// 局限：只有用 IMM32 的应用能问到（Win32 / WPF / 多数老应用）；
/// Chrome/Electron 这类 TSF 应用可能永远答"否"，那边靠"控件文本有没有变短"作为兜底判据。
/// </summary>
public static class ImeComposition
{
    private const int GCS_COMPSTR = 0x0008;

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr hWnd);

    [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
    private static extern int ImmGetCompositionString(IntPtr hImc, int dwIndex, byte[]? buffer, int bufferLength);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hImc);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public static bool IsComposing()
    {
        IntPtr himc = IntPtr.Zero;
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            himc = ImmGetContext(hwnd);
            if (himc == IntPtr.Zero)
            {
                return false;
            }

            // 先问长度：有组字串 = 正在组字
            return ImmGetCompositionString(himc, GCS_COMPSTR, null, 0) > 0;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (himc != IntPtr.Zero)
            {
                try
                {
                    var hwnd = GetForegroundWindow();
                    ImmReleaseContext(hwnd, himc);
                }
                catch (Exception)
                {
                    // 释放失败不影响判断结果
                }
            }
        }
    }
}
