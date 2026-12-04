using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace OpenSteps.App;

/// <summary>
/// 视觉树安全上溯。
///
/// 为什么需要它：<c>Mouse.DirectlyOver</c> 可能落在 <see cref="System.Windows.Documents.Run"/> 等
/// **内容元素**上（鼠标停在 TextBlock 的文字上时就是这种情形）。内容元素不是 <see cref="Visual"/>，
/// 对它调用 <see cref="VisualTreeHelper.GetParent"/> 会抛
/// <c>InvalidOperationException: "…不是 Visual 或 Visual3D"</c>。
/// 本项目的悬停巡检每 100 毫秒跑一次，一旦抛出且无人捕获，整个程序直接退出。
/// </summary>
internal static class VisualTreeSafe
{
    /// <summary>取父级：可视元素走视觉树，内容元素走逻辑树；任何异常一律返回 null（不向上抛）。</summary>
    public static DependencyObject? GetParentSafe(DependencyObject? node)
    {
        if (node is null)
        {
            return null;
        }

        try
        {
            if (node is Visual || node is Visual3D)
            {
                return VisualTreeHelper.GetParent(node);
            }

            // 内容元素（Run / Paragraph 等）只有逻辑父级
            return LogicalTreeHelper.GetParent(node);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
