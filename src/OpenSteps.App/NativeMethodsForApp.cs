using System.Runtime.InteropServices;

namespace OpenSteps.App;

internal static class NativeMethodsForApp
{
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    /// <summary>注释框关掉后把前台还给用户原来在用的窗口（否则焦点会飘到别处）。</summary>
    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    /// <summary>
    /// 强行把窗口拿到前台。
    ///
    /// 为什么不能只调 SetForegroundWindow：Windows 有"前台锁"——不是前台的进程调它会被忽略。
    /// 按 F8 时前台是用户正在操作的那个应用，本程序不是前台，于是注释框虽 Show 出来却抢不到焦点，
    /// 用户敲的字全落进了背后的应用（实测）。临时把输入队列接到前台线程，就能合法地抢一次前台。
    /// </summary>
    internal static void ForceForeground(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var currentThread = GetCurrentThreadId();
        var attached = false;

        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attached = AttachThreadInput(currentThread, foregroundThread, true);
            }

            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }
}
