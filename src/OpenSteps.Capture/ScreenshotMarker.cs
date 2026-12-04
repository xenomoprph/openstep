namespace OpenSteps.Capture;

/// <summary>
/// 截图上的鼠标位置标记类型。
///
/// - <see cref="None"/>：不画（用于「有截图但不该出现标记」的场景）
/// - <see cref="Pointer"/>：**红圈** —— 这一步有鼠标动作（点击 / 拖拽 / 滚轮），圈画在动作发生处
/// - <see cref="Keyboard"/>：**蓝圈** —— 这一步是键盘动作（输入 / 特殊键 / 快捷键），
///   鼠标本身没干活，但仍要标出它当下停在哪，否则翻步骤时看不出鼠标位置
/// </summary>
public enum ScreenshotMarker
{
    None,
    Pointer,
    Keyboard
}
