using System.Runtime.InteropServices;
using System.Threading;
using OpenSteps.Core.Models;

namespace OpenSteps.Capture;

public sealed class GlobalMouseHook : IDisposable
{
    private readonly object _clickSync = new();
    private readonly TimeSpan _doubleClickTime;
    private readonly int _doubleClickWidth;
    private readonly int _doubleClickHeight;
    private readonly Func<int, int, bool> _shouldIgnoreClick;
    private readonly NativeMethods.LowLevelHookProc _callback;
    private PendingLeftClick? _pendingLeftClick;
    private System.Threading.Timer? _pendingLeftClickTimer;
    private IntPtr _hookHandle;

    public GlobalMouseHook(Func<int, int, bool>? shouldIgnoreClick = null)
    {
        _shouldIgnoreClick = shouldIgnoreClick ?? ((_, _) => false);
        _callback = HookCallback;
        _doubleClickTime = TimeSpan.FromMilliseconds(Math.Clamp(NativeMethods.GetDoubleClickTime(), 250, 900));
        _doubleClickWidth = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDOUBLECLK));
        _doubleClickHeight = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDOUBLECLK));
    }

    public event EventHandler<ClickCapturedEventArgs>? ClickCaptured;

    /// <summary>滚轮事件（未聚合，调用方按静默窗口合并）。</summary>
    public event EventHandler<ScrollCapturedEventArgs>? ScrollCaptured;

    /// <summary>左键按下（立即通知，不受双击判定窗口延迟）——手势会话的起点。</summary>
    public event EventHandler<(int X, int Y)>? LeftButtonPressed;

    /// <summary>左键松开（带坐标）——手势会话需要它来定型「按下→松开」。</summary>
    public event EventHandler<(int X, int Y)>? LeftButtonReleased;

    public bool IsRunning => _hookHandle != IntPtr.Zero;

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _callback, IntPtr.Zero, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Unable to install the global mouse hook.");
        }
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        FlushPendingLeftClick();
        NativeMethods.UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
    }

    public void Dispose()
    {
        Stop();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == NativeMethods.WM_MOUSEWHEEL || wParam == NativeMethods.WM_MOUSEHWHEEL))
        {
            var scrollData = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            if (!_shouldIgnoreClick(scrollData.Pt.X, scrollData.Pt.Y))
            {
                // 滚轮增量在 mouseData 的高 16 位，是有符号短整型
                var delta = (short)((scrollData.MouseData >> 16) & 0xFFFF);
                ScrollCaptured?.Invoke(
                    this,
                    new ScrollCapturedEventArgs(delta, scrollData.Pt.X, scrollData.Pt.Y,
                        wParam == NativeMethods.WM_MOUSEHWHEEL, ReadModifiers()));
            }
        }
        else if (nCode >= 0 && wParam == NativeMethods.WM_LBUTTONUP)
        {
            var upData = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            if (!_shouldIgnoreClick(upData.Pt.X, upData.Pt.Y))
            {
                LeftButtonReleased?.Invoke(this, (upData.Pt.X, upData.Pt.Y));
            }
        }
        else if (nCode >= 0 && (wParam == NativeMethods.WM_LBUTTONDOWN || wParam == NativeMethods.WM_RBUTTONDOWN))
        {
            var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            if (!_shouldIgnoreClick(data.Pt.X, data.Pt.Y))
            {
                if (wParam == NativeMethods.WM_RBUTTONDOWN)
                {
                    FlushPendingLeftClick();
                    ClickCaptured?.Invoke(this, new ClickCapturedEventArgs(data.Pt.X, data.Pt.Y, StepActionType.RightClick, "Right", modifiers: ReadModifiers()));
                }
                else
                {
                    LeftButtonPressed?.Invoke(this, (data.Pt.X, data.Pt.Y));
                    HandleLeftClick(data.Pt.X, data.Pt.Y);
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private void HandleLeftClick(int x, int y)
    {
        ClickCapturedEventArgs? doubleClick = null;
        lock (_clickSync)
        {
            var now = DateTimeOffset.Now;
            if (_pendingLeftClick is { } pending && IsDoubleClick(pending, x, y, now))
            {
                _pendingLeftClickTimer?.Dispose();
                _pendingLeftClickTimer = null;
                _pendingLeftClick = null;
                doubleClick = new ClickCapturedEventArgs(
                    x,
                    y,
                    StepActionType.DoubleClick,
                    "Left",
                    2,
                    $"Second left click within {_doubleClickTime.TotalMilliseconds:0} ms and {_doubleClickWidth}x{_doubleClickHeight}px system bounds.",
                    ReadModifiers());
            }
            else
            {
                _pendingLeftClickTimer?.Dispose();
                _pendingLeftClick = new PendingLeftClick(x, y, now, ReadModifiers());
                _pendingLeftClickTimer = new System.Threading.Timer(_ => FlushPendingLeftClick(), null, _doubleClickTime, Timeout.InfiniteTimeSpan);
            }
        }

        if (doubleClick is not null)
        {
            ClickCaptured?.Invoke(this, doubleClick);
        }
    }

    private bool IsDoubleClick(PendingLeftClick pending, int x, int y, DateTimeOffset now)
    {
        return now - pending.Timestamp <= _doubleClickTime
            && Math.Abs(x - pending.X) <= _doubleClickWidth
            && Math.Abs(y - pending.Y) <= _doubleClickHeight;
    }

    private void FlushPendingLeftClick()
    {
        ClickCapturedEventArgs? click = null;
        lock (_clickSync)
        {
            if (_pendingLeftClick is null)
            {
                return;
            }

            _pendingLeftClickTimer?.Dispose();
            _pendingLeftClickTimer = null;
            var pending = _pendingLeftClick;
            _pendingLeftClick = null;
            click = new ClickCapturedEventArgs(pending.X, pending.Y, StepActionType.Click, "Left", modifiers: pending.Modifiers);
        }

        ClickCaptured?.Invoke(this, click);
    }

    /// <summary>读出当前按住的修饰键（Ctrl / Alt / Shift），拼成 Ctrl+Shift 这样的文本。</summary>
    /// <summary>当前按住的修饰键（供上层在手势开始时取样）。</summary>
    public static string? CurrentModifiers => ReadModifiers();

    private static string? ReadModifiers()
    {
        var parts = new List<string>(3);
        if (IsKeyDown(0x11) || IsKeyDown(0xA2) || IsKeyDown(0xA3)) parts.Add("Ctrl");
        if (IsKeyDown(0x12) || IsKeyDown(0xA4) || IsKeyDown(0xA5)) parts.Add("Alt");
        if (IsKeyDown(0x10) || IsKeyDown(0xA0) || IsKeyDown(0xA1)) parts.Add("Shift");
        return parts.Count == 0 ? null : string.Join("+", parts);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    private sealed record PendingLeftClick(int X, int Y, DateTimeOffset Timestamp, string? Modifiers);
}
