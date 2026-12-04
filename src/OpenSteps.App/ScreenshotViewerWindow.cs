using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfImage = System.Windows.Controls.Image;
using WpfPoint = System.Windows.Point;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;

namespace OpenSteps.App;

/// <summary>
/// 截图放大查看器：全屏无边框、1:1 居中显示、滚轮以图像中心缩放、
/// 左键拖动平移、双击重置、点击图片外的遮罩退出、Esc 关闭。
///
/// 居中交给 WPF 布局（居中对齐）而非手算坐标——这样在 125% 等 DPI 缩放下，
/// 物理像素与设备无关单位的换算由布局系统负责，不会偏移。
/// </summary>
internal sealed class ScreenshotViewerWindow : Window
{
    private static ScreenshotViewerWindow? _openViewer;

    /// <summary>当前是否有查看器开着——编辑器用它区分真实的鼠标离开与查看器覆盖造成的假离开。</summary>
    public static bool IsOpen => _openViewer is not null;

    private const double MinScale = 0.1;
    private const double MaxScale = 20.0;
    private const double ZoomStep = 1.15;

    private readonly TransformGroup _transform = new();
    private readonly ScaleTransform _scale = new();
    private readonly TranslateTransform _translate = new();

    public ScreenshotViewerWindow(string imagePath, int stepIndex, Window owner)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(imagePath, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();

        _scale.ScaleX = 0.9;
        _scale.ScaleY = 0.9;
        _transform.Children.Add(_scale);
        _transform.Children.Add(_translate);

        // 图片居中对齐 + 围绕自身中心缩放：初始状态天然位于屏幕正中，
        // 无需用 PixelWidth 与 ActualWidth 手算（两者单位在 DPI 缩放下不一致）。
        var image = new WpfImage
        {
            Source = bitmap,
            Stretch = Stretch.None,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            RenderTransform = _transform,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            Opacity = 0,
            // 位图缓存：缩放/透明动画走 GPU 合成，不再逐帧重新栅格化，明显更顺滑
            CacheMode = new BitmapCache()
        };

        var canvas = new Grid
        {
            Background = WpfBrushes.Transparent,
            ClipToBounds = true,
            Children = { image }
        };

        Title = $"第 {stepIndex} 步截图 · 滚轮缩放 / 拖动平移 / 双击重置 / Esc 关闭";
        Owner = owner;
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        AllowsTransparency = true;
        // 黑色遮罩 30% 不透明度，底层界面透出来，让用户知道处于悬浮查看状态。
        Background = new SolidColorBrush(WpfColor.FromArgb(0x4D, 0, 0, 0));
        Content = canvas;
        ShowInTaskbar = false;
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_openViewer, this))
            {
                _openViewer = null;
            }
        };

        // 同时只保留一个查看器，避免多个窗口叠加导致 Owner 关系混乱。
        _openViewer?.Close();
        _openViewer = this;

        // 展开动画：从中心由小变大，让用户认知到是悬浮图片展开。
        // 关键：动画结束后必须清除动画（BeginAnimation(prop, null)）——
        // 否则动画值以 HoldEnd 长期占据属性，优先级压过本地赋值，滚轮缩放会整个失效。
        ContentRendered += (_, _) =>
        {
            var duration = TimeSpan.FromMilliseconds(250);
            var ease = new System.Windows.Media.Animation.CubicEase
            {
                EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
            };
            var sx = new System.Windows.Media.Animation.DoubleAnimation(0.75, 0.9, duration) { EasingFunction = ease };
            var sy = new System.Windows.Media.Animation.DoubleAnimation(0.75, 0.9, duration) { EasingFunction = ease };
            var op = new System.Windows.Media.Animation.DoubleAnimation(0, 1, duration) { EasingFunction = ease };
            sx.Completed += (_, _) => { _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); _scale.ScaleX = 0.9; };
            sy.Completed += (_, _) => { _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); _scale.ScaleY = 0.9; };
            op.Completed += (_, _) => { image.BeginAnimation(UIElement.OpacityProperty, null); image.Opacity = 1; };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            image.BeginAnimation(UIElement.OpacityProperty, op);
        };

        canvas.MouseWheel += (_, e) =>
        {
            var factor = e.Delta > 0 ? ZoomStep : 1.0 / ZoomStep;
            var oldScale = _scale.ScaleX;
            var newScale = Math.Max(MinScale, Math.Min(oldScale * factor, MaxScale));
            if (Math.Abs(newScale - oldScale) < 0.0001)
            {
                return;
            }
            // 围绕图像中心缩放：原点已是图片中心，位移保持不变即可。
            SetScale(newScale);
            e.Handled = true;
        };

        canvas.MouseLeftButtonDown += (sender, e) =>
        {
            if (e.ClickCount == 2)
            {
                ResetView();
                e.Handled = true;
                return;
            }
            if (e.OriginalSource is not WpfImage)
            {
                // 点在图片外的遮罩区域：退出查看。
                Close();
                e.Handled = true;
                return;
            }
            _dragging = true;
            _dragOrigin = e.GetPosition(this);
            ((UIElement)sender).CaptureMouse();
            Cursor = WpfCursors.Hand;
        };

        canvas.MouseMove += (sender, e) =>
        {
            if (!_dragging)
            {
                return;
            }
            var pos = e.GetPosition(this);
            _translate.X += pos.X - _dragOrigin.X;
            _translate.Y += pos.Y - _dragOrigin.Y;
            _dragOrigin = pos;
        };

        canvas.MouseRightButtonDown += (_, e) =>
        {
            Close();
            e.Handled = true;
        };

        canvas.MouseLeftButtonUp += (sender, _) =>
        {
            _dragging = false;
            ((UIElement)sender).ReleaseMouseCapture();
            Cursor = WpfCursors.Arrow;
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private WpfPoint _dragOrigin;
    private bool _dragging;

    /// <summary>恢复 1:1 比例、清除位移，图片回到屏幕正中。</summary>
    private void ResetView()
    {
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        SetScale(1.0);
        _translate.X = 0;
        _translate.Y = 0;
    }

    private void SetScale(double value)
    {
        _scale.ScaleX = value;
        _scale.ScaleY = value;
    }
}
