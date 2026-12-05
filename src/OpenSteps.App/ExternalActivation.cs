using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OpenSteps.App;

/// <summary>
/// 跨实例"把已经在运行的那个窗口叫到前台"的唯一通道。
///
/// 为什么不能用 Win32 的 `ShowWindow`：WPF 窗口被 <c>Hide()</c> 之后，
/// **Win32 的可见性与 WPF 的 IsVisible 是两套状态**。外部直接 `ShowWindow(SW_RESTORE)`
/// 只会让窗口框架显示出来，WPF 仍认为它是隐藏的 ⇒ 不绘制任何内容 ⇒
/// 用户看到的就是"一个纯透明、没有内容的窗口"（实测复现：native_visible 由 False 变 True，WPF 侧仍 False）。
///
/// 正确做法：第二实例不碰窗口，只**发一条消息**给已运行实例；由它自己在 UI 线程上
/// `Show()/Activate()`，这样两套状态一致，窗口显示的是真内容。
/// </summary>
internal static class ExternalActivation
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static readonly uint ActivationMessage = RegisterWindowMessageW("OpenSteps.ActivateInstance.v1");

    /// <summary>按重要性依次找已运行实例的窗口；找到就发一条"请把你自己叫出来"的消息。</summary>
    /// <returns>是否投递成功（没有窗口可投递＝返回 false，调用方直接退出即可）。</returns>
    public static bool RequestActivation()
    {
        foreach (var title in new[] { "步骤记录器", "步骤查看器", "录制存档" })
        {
            var handle = FindWindowW(null, title);
            if (handle == IntPtr.Zero)
            {
                continue;
            }

            return PostMessageW(handle, ActivationMessage, IntPtr.Zero, IntPtr.Zero);
        }

        return false;
    }

    /// <summary>在窗口上挂"被别的实例唤醒"的处理。窗口句柄还没建时等 SourceInitialized。</summary>
    public static void Hook(Window window, Action onActivated)
    {
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            Attach(window, onActivated);
            return;
        }

        window.SourceInitialized += (_, _) => Attach(window, onActivated);
    }

    private static void Attach(Window window, Action onActivated)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source)
        {
            return;
        }

        source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if ((uint)msg != ActivationMessage)
            {
                return IntPtr.Zero;
            }

            handled = true;
            try
            {
                onActivated();
            }
            catch (Exception)
            {
                // 唤醒失败不该让进程出错（例如窗口正在关闭）
            }

            return IntPtr.Zero;
        });
    }
}
