using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Capture;

public sealed class ScreenshotService
{
    private readonly MonitorService _monitorService;
    private readonly WindowBoundsService _windowBoundsService;

    public ScreenshotService(MonitorService? monitorService = null, WindowBoundsService? windowBoundsService = null)
    {
        _monitorService = monitorService ?? new MonitorService();
        _windowBoundsService = windowBoundsService ?? new WindowBoundsService();
    }

    public Task<string> CaptureVirtualDesktopAsync(string sessionDirectory, int stepIndex, int clickX, int clickY, CancellationToken cancellationToken = default)
    {
        return CaptureVirtualDesktopAsync(sessionDirectory, $"step-{stepIndex:000}.png", clickX, clickY, ScreenshotMarker.Pointer, cancellationToken);
    }

    public async Task<string> CaptureVirtualDesktopAsync(string sessionDirectory, string fileName, int clickX, int clickY, ScreenshotMarker marker = ScreenshotMarker.Pointer, CancellationToken cancellationToken = default)
    {
        var result = await CaptureAsync(sessionDirectory, fileName, clickX, clickY, ScreenshotCaptureMode.FullVirtualDesktop, marker, cancellationToken);
        return result.FilePath;
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        int stepIndex,
        int clickX,
        int clickY,
        ScreenshotMode requestedMode,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return CaptureAsync(sessionDirectory, $"step-{stepIndex:000}.png", clickX, clickY, requestedMode, marker, cancellationToken);
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        int stepIndex,
        int clickX,
        int clickY,
        ScreenshotMode requestedMode,
        IntPtr targetHwnd,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return CaptureAsync(sessionDirectory, $"step-{stepIndex:000}.png", clickX, clickY, requestedMode, targetHwnd, marker, cancellationToken);
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        ScreenshotMode requestedMode,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return CaptureAsync(sessionDirectory, fileName, clickX, clickY, requestedMode, IntPtr.Zero, marker, cancellationToken);
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        ScreenshotMode requestedMode,
        IntPtr targetHwnd,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(sessionDirectory);

            if (requestedMode == ScreenshotMode.ActiveWindow)
            {
                try
                {
                    return CaptureActiveWindow(sessionDirectory, fileName, clickX, clickY, targetHwnd, marker, cancellationToken);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Runtime.InteropServices.ExternalException or ArgumentException)
                {
                    var fullDesktop = CaptureFullDesktop(sessionDirectory, fileName, clickX, clickY, marker, cancellationToken);
                    return ScreenshotFallbackFactory.WithFallbackMetadata(fullDesktop, requestedMode, ex.Message);
                }
            }

            return CaptureFullDesktop(sessionDirectory, fileName, clickX, clickY, marker, cancellationToken);
        }, cancellationToken);
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        int stepIndex,
        int clickX,
        int clickY,
        ScreenshotCaptureMode captureMode = ScreenshotCaptureMode.MonitorContainingClick,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return CaptureAsync(sessionDirectory, $"step-{stepIndex:000}.png", clickX, clickY, captureMode, marker, cancellationToken);
    }

    public Task<ScreenshotCaptureResult> CaptureAsync(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        ScreenshotCaptureMode captureMode,
        ScreenshotMarker marker = ScreenshotMarker.Pointer,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(sessionDirectory);
            return CaptureLegacy(sessionDirectory, fileName, clickX, clickY, captureMode, marker, cancellationToken);
        }, cancellationToken);
    }

    private ScreenshotCaptureResult CaptureActiveWindow(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        IntPtr targetHwnd,
        ScreenshotMarker marker,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bounds = targetHwnd == IntPtr.Zero
            ? _windowBoundsService.GetForegroundWindowBounds()
            : _windowBoundsService.GetWindowBounds(targetHwnd);
        var captureBounds = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        var (highlightX, highlightY) = ScreenshotCoordinateMapper.ToCapturedPoint(clickX, clickY, bounds.Left, bounds.Top);
        var highlightInside = ScreenshotCoordinateMapper.IsInsideCapturedBounds(highlightX, highlightY, bounds.Width, bounds.Height);
        var filePath = Path.Combine(sessionDirectory, fileName);

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, captureBounds.Size, CopyPixelOperation.SourceCopy);
            if (marker != ScreenshotMarker.None && highlightInside)
            {
                DrawMarker(graphics, highlightX, highlightY, marker);
            }
        }

        bitmap.Save(filePath, ImageFormat.Png);

        return new ScreenshotCaptureResult
        {
            FilePath = filePath,
            CaptureMode = ScreenshotCaptureMode.FullVirtualDesktop,
            Monitor = _monitorService.GetMonitorFromPoint(clickX, clickY),
            CaptureLeft = bounds.Left,
            CaptureTop = bounds.Top,
            CaptureRight = bounds.Right,
            CaptureBottom = bounds.Bottom,
            LocalClickX = highlightX,
            LocalClickY = highlightY,
            ScreenshotWidth = bitmap.Width,
            ScreenshotHeight = bitmap.Height,
            RequestedScreenshotMode = ScreenshotMode.ActiveWindow,
            ActualScreenshotMode = ScreenshotMode.ActiveWindow,
            UsedScreenshotFallback = false,
            CapturedBounds = new ScreenBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
            GlobalClickX = clickX,
            GlobalClickY = clickY,
            HighlightX = highlightX,
            HighlightY = highlightY,
            HighlightWasInsideCapturedBounds = highlightInside,
            BoundsSource = bounds.Source
        };
    }

    private ScreenshotCaptureResult CaptureFullDesktop(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        ScreenshotMarker marker,
        CancellationToken cancellationToken)
    {
        return CaptureLegacy(sessionDirectory, fileName, clickX, clickY, ScreenshotCaptureMode.FullVirtualDesktop, marker, cancellationToken);
    }

    private ScreenshotCaptureResult CaptureLegacy(
        string sessionDirectory,
        string fileName,
        int clickX,
        int clickY,
        ScreenshotCaptureMode captureMode,
        ScreenshotMarker marker,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Mouse hooks, Win32 monitor bounds, and Graphics.CopyFromScreen all use physical
        // virtual-screen pixels. WPF UI coordinates must be converted before reaching here.
        var monitor = _monitorService.GetMonitorFromPoint(clickX, clickY);
        var bounds = GetCaptureBounds(captureMode, monitor);
        var (localClickX, localClickY) = MonitorCoordinateMapper.ToLocalPoint(clickX, clickY, bounds.Left, bounds.Top);
        var highlightInside = ScreenshotCoordinateMapper.IsInsideCapturedBounds(localClickX, localClickY, bounds.Width, bounds.Height);
        var filePath = Path.Combine(sessionDirectory, fileName);

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            if (marker != ScreenshotMarker.None && highlightInside)
            {
                DrawMarker(graphics, localClickX, localClickY, marker);
            }
        }

        bitmap.Save(filePath, ImageFormat.Png);
        return new ScreenshotCaptureResult
        {
            FilePath = filePath,
            CaptureMode = captureMode,
            Monitor = monitor,
            CaptureLeft = bounds.Left,
            CaptureTop = bounds.Top,
            CaptureRight = bounds.Right,
            CaptureBottom = bounds.Bottom,
            LocalClickX = localClickX,
            LocalClickY = localClickY,
            ScreenshotWidth = bitmap.Width,
            ScreenshotHeight = bitmap.Height,
            RequestedScreenshotMode = ScreenshotMode.FullDesktop,
            ActualScreenshotMode = ScreenshotMode.FullDesktop,
            UsedScreenshotFallback = false,
            CapturedBounds = new ScreenBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
            GlobalClickX = clickX,
            GlobalClickY = clickY,
            HighlightX = localClickX,
            HighlightY = localClickY,
            HighlightWasInsideCapturedBounds = highlightInside,
            BoundsSource = captureMode == ScreenshotCaptureMode.FullVirtualDesktop ? "VirtualScreen" : "MonitorContainingClick"
        };
    }

    private static Rectangle GetCaptureBounds(ScreenshotCaptureMode captureMode, DisplayMonitorInfo monitor)
    {
        if (captureMode == ScreenshotCaptureMode.FullVirtualDesktop)
        {
            return SystemInformation.VirtualScreen;
        }

        return Rectangle.FromLTRB(monitor.BoundsLeft, monitor.BoundsTop, monitor.BoundsRight, monitor.BoundsBottom);
    }

    /// <summary>
    /// 画鼠标位置标记：红圈＝本步有鼠标动作；蓝圈＝本步是键盘动作（鼠标没动，仅标出位置）。
    /// 蓝圈略细、偏淡，便于和红圈一眼区分。
    /// </summary>
    private static void DrawMarker(Graphics graphics, int x, int y, ScreenshotMarker marker)
    {
        if (marker == ScreenshotMarker.None)
        {
            return;
        }

        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        if (marker == ScreenshotMarker.Keyboard)
        {
            const int keyboardRadius = 20;
            using var bluePen = new Pen(Color.FromArgb(210, 40, 110, 225), 4);
            graphics.DrawEllipse(bluePen, x - keyboardRadius, y - keyboardRadius, keyboardRadius * 2, keyboardRadius * 2);
            return;
        }

        const int radius = 22;
        using var pen = new Pen(Color.FromArgb(230, 220, 30, 30), 5);
        graphics.DrawEllipse(pen, x - radius, y - radius, radius * 2, radius * 2);
    }
}
