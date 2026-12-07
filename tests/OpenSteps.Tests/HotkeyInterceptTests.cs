using OpenSteps.Capture;

namespace OpenSteps.Tests;

/// <summary>
/// 录制期「独占键」判据（注释键不漏字的核心）。
///
/// 背景：注释键默认是反引号（中文键帽印「·」）。它既是功能键、又是可打印字符，
/// 旧实现只在「组合串完全等于热键」时吞键，于是长按（重复 WM_KEYDOWN 走了去重分支）
/// 和带 Shift 的按下（组合串变成 "Shift+`"）都会把字符漏进目标程序。
/// 新判据按**虚拟键码**判断，与修饰键、输入法状态无关。
/// </summary>
public sealed class HotkeyInterceptTests
{
    private const int VkBackquote = 0xC0;
    private const int VkF8 = 0x77;

    [Fact]
    public void Intercepts_PrintableHotkeyWhileRecording()
    {
        Assert.True(HotkeyHook.ShouldIntercept(VkBackquote, VkBackquote, gateOpen: true));
    }

    [Fact]
    public void DoesNotIntercept_WhenNotRecording()
    {
        // 未录制时这个键必须当普通字符用（用户平时打反引号不受影响）
        Assert.False(HotkeyHook.ShouldIntercept(VkBackquote, VkBackquote, gateOpen: false));
    }

    [Fact]
    public void DoesNotIntercept_OtherKeys()
    {
        // 只有被指定为注释键的那个键才独占，其余字母数字照常输入
        Assert.False(HotkeyHook.ShouldIntercept(0x41, VkBackquote, gateOpen: true));
        Assert.False(HotkeyHook.ShouldIntercept(0xC1, VkBackquote, gateOpen: true));
    }

    [Fact]
    public void DoesNotIntercept_WhenHotkeyIsFunctionKey()
    {
        // 功能键不产字符，没必要改变它原有的传递行为（否则按 F8 的目标程序会"失聪"）
        Assert.False(HotkeyHook.ShouldIntercept(VkF8, VkF8, gateOpen: true));
    }

    [Fact]
    public void DoesNotIntercept_WhenNoInterceptKeyConfigured()
    {
        Assert.False(HotkeyHook.ShouldIntercept(VkBackquote, null, gateOpen: true));
    }

    [Fact]
    public void Intercepts_IgnoreModifierState()
    {
        // 判据只看键码：无论用户此刻是否按着 Shift（输入法切换后的常见状态），都该吞
        Assert.True(HotkeyHook.ShouldIntercept(VkBackquote, VkBackquote, gateOpen: true));
        Assert.True(HotkeyHook.ShouldIntercept(0xBA, 0xBA, gateOpen: true)); // 分号键同理
    }
}
