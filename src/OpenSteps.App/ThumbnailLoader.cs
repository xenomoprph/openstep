using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace OpenSteps.App;

/// <summary>
/// 缩略图异步加载行为：给 <see cref="Image"/> 挂上 <c>ThumbnailLoader.Path</c>，
/// 图片就在后台线程解码，完成后再回界面线程赋值——首帧不因解码卡住。
///
/// 三个要点：
/// 1. 缓存命中走同步快路径（不会有"图一闪才出现"的观感）；
/// 2. 后台解码结果必须已 Freeze 才能跨线程赋值；
/// 3. **赋值前核对该图片元素此刻是否仍绑着同一路径**——列表虚拟化会复用卡片容器，
///    若此时已被复用给另一张图，迟到的解码结果会造成"图片串位"。
/// </summary>
public static class ThumbnailLoader
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path",
        typeof(string),
        typeof(ThumbnailLoader),
        new PropertyMetadata(null, OnPathChanged));

    public static void SetPath(DependencyObject element, string? value) => element.SetValue(PathProperty, value);

    public static string? GetPath(DependencyObject element) => (string?)element.GetValue(PathProperty);

    /// <summary>
    /// 后台解码并发上限：200 步的会话首次打开若同时起 200 个解码任务，
    /// 会瞬时占满线程池并拖慢首屏。
    /// </summary>
    private static readonly SemaphoreSlim DecodeSlots = new(4, 4);

    private static void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.Image image)
        {
            return;
        }

        var path = e.NewValue as string;
        image.Source = null;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        // 快路径：已在缓存中，直接同步显示。
        if (FileImageConverter.TryGetCached(path, out var cached))
        {
            image.Source = cached;
            return;
        }

        Task.Run(async () =>
        {
            await DecodeSlots.WaitAsync();
            System.Windows.Media.Imaging.BitmapImage? bitmap;
            try
            {
                bitmap = FileImageConverter.LoadScaledForBackground(path);
            }
            finally
            {
                DecodeSlots.Release();
            }
            if (bitmap is null)
            {
                return;
            }

            image.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                // 迟到结果防错位：容器可能已被虚拟化复用给别的图。
                if (string.Equals(GetPath(image), path, StringComparison.OrdinalIgnoreCase))
                {
                    image.Source = bitmap;
                }
            }));
        });
    }
}
