using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace OpenSteps.App;

/// <summary>
/// 任务色板：**浅填充色 + 稍深描边色**各 8 个。
///
/// 只在这里定义色值，`RecordedStep.TaskColorIndex` 存的是**下标**——
/// 以后想统一换一套配色，改这一个文件即可，存档里不必迁移任何数据。
/// </summary>
public static class TaskPalette
{
    private readonly record struct Entry(Color Fill, Color Accent);

    private static readonly Entry[] Entries =
    [
        new(Color.FromRgb(0xFB, 0xE3, 0xE9), Color.FromRgb(0xE2, 0x8F, 0xA6)), // 粉
        new(Color.FromRgb(0xF0, 0xE5, 0xF7), Color.FromRgb(0xAD, 0x8B, 0xD1)), // 紫
        new(Color.FromRgb(0xE6, 0xEA, 0xF9), Color.FromRgb(0x8B, 0x9D, 0xDD)), // 靛
        new(Color.FromRgb(0xDD, 0xEE, 0xF9), Color.FromRgb(0x7B, 0xB5, 0xDC)), // 蓝
        new(Color.FromRgb(0xE4, 0xF3, 0xE7), Color.FromRgb(0x86, 0xC3, 0x97)), // 绿
        new(Color.FromRgb(0xFB, 0xF3, 0xDA), Color.FromRgb(0xD2, 0xB9, 0x7E)), // 米黄
        new(Color.FromRgb(0xFC, 0xEB, 0xDD), Color.FromRgb(0xDD, 0xA8, 0x74)), // 杏
        new(Color.FromRgb(0xFA, 0xE2, 0xDD), Color.FromRgb(0xD8, 0x8F, 0x82))  // 珊瑚
    ];

    private static readonly Brush[] FillBrushes = BuildBrushes(fill: true);

    private static readonly Brush[] AccentBrushes = BuildBrushes(fill: false);

    private static readonly Brush NeutralFill = Frozen(Color.FromRgb(0xFF, 0xFF, 0xFF));

    private static readonly Brush NeutralLine = Frozen(Color.FromRgb(0xE3, 0xE7, 0xEE));

    public static int Count => Entries.Length;

    public static Brush Fill(int index)
    {
        return index >= 0 && index < FillBrushes.Length ? FillBrushes[index] : NeutralFill;
    }

    public static Brush Accent(int index)
    {
        return index >= 0 && index < AccentBrushes.Length ? AccentBrushes[index] : NeutralLine;
    }

    private static Brush[] BuildBrushes(bool fill)
    {
        var brushes = new Brush[Entries.Length];
        for (var i = 0; i < Entries.Length; i++)
        {
            brushes[i] = Frozen(fill ? Entries[i].Fill : Entries[i].Accent);
        }

        return brushes;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// 把「色板下标」翻成画刷。参数决定取哪种：
/// <c>fill</c>＝浅填充（未分组＝白），<c>line</c>/<c>accent</c>＝描边与层级线（未分组＝浅灰）。
/// </summary>
public sealed class TaskTintConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var index = value is int number ? number : -1;
        return parameter as string == "fill" ? TaskPalette.Fill(index) : TaskPalette.Accent(index);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
