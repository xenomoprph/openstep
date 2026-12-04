using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace OpenSteps.App;

/// <summary>
/// 截图路径 → 缩略图位图。
///
/// 性能要点（打开 222 步的会话时曾卡 4 秒以上）：
/// 1. **降采样解码**：显示宽只有 284，按 2 倍清晰度（568）解码即可；
///    整张 1920×1080 全尺寸解码单张约 8MB，几百步会把界面线程占住数秒。
/// 2. **解码结果缓存**：同一路径重复绑定（刷新、切回、存档列表与编辑器共用）
///    不再重新解码；缓存有上限，超出按先进先出淘汰，避免内存无限增长。
/// </summary>
public sealed class FileImageConverter : IValueConverter
{
    /// <summary>解码宽度：显示宽 284 × 2 倍清晰度。</summary>
    private const int DecodeWidth = 568;

    /// <summary>缓存条目上限（每条约 0.7MB，120 条约 85MB）。</summary>
    private const int CacheLimit = 120;

    private static readonly Dictionary<string, BitmapImage> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> CacheOrder = new();
    private static readonly object CacheSync = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        lock (CacheSync)
        {
            if (Cache.TryGetValue(path, out var hit))
            {
                return hit;
            }
        }

        BitmapImage image;
        try
        {
            image = LoadScaled(path);
        }
        catch (Exception)
        {
            // 图损坏 / 被占用：返回空，不让异常冒泡打断整个列表渲染。
            return null;
        }

        lock (CacheSync)
        {
            if (!Cache.ContainsKey(path))
            {
                while (Cache.Count >= CacheLimit && CacheOrder.Count > 0)
                {
                    var oldest = CacheOrder.Dequeue();
                    Cache.Remove(oldest);
                }
                Cache[path] = image;
                CacheOrder.Enqueue(path);
            }
        }

        return image;
    }

    public object? ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return System.Windows.Data.Binding.DoNothing;
    }

    /// <summary>缓存命中则直接返回（供异步加载器做"命中即同步显示"的快路径）。</summary>
    public static bool TryGetCached(string path, out BitmapImage image)
    {
        lock (CacheSync)
        {
            return Cache.TryGetValue(path, out image!);
        }
    }

    /// <summary>按缩略图尺寸解码并写入缓存；供后台线程调用（返回值已 Freeze，可跨线程）。</summary>
    public static BitmapImage? LoadScaledForBackground(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }
        try
        {
            var image = LoadScaled(path);
            lock (CacheSync)
            {
                if (!Cache.ContainsKey(path))
                {
                    while (Cache.Count >= CacheLimit && CacheOrder.Count > 0)
                    {
                        Cache.Remove(CacheOrder.Dequeue());
                    }
                    Cache[path] = image;
                    CacheOrder.Enqueue(path);
                }
            }
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>按缩略图尺寸解码（而非原图全尺寸）；文件句柄在 OnLoad 后立即释放。</summary>
    private static BitmapImage LoadScaled(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.DecodePixelWidth = DecodeWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
