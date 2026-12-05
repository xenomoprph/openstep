using OpenSteps.Capture;

namespace OpenSteps.Tests;

/// <summary>
/// 热键文本 ↔ 虚拟键码。用户把注释热键换成了反引号键（中文键帽印成「·」），
/// 这类可打印键在录制钩子里是 Text 事件，只有键码能认出来——所以这条映射必须可靠。
/// </summary>
public sealed class HotkeyKeyMapTests
{
    [Fact]
    public void KeyName_MapsBackquote()
    {
        Assert.Equal("`", HotkeyHook.KeyName(0xC0));
    }

    [Fact]
    public void ParseVirtualKey_AcceptsBackquote()
    {
        Assert.Equal(0xC0, HotkeyHook.ParseVirtualKey("`"));
    }

    [Fact]
    public void ParseVirtualKey_AcceptsMiddleDotAlias()
    {
        // 中文输入法下这个键的键帽印的是「·」，用户可能照键帽写进设置
        Assert.Equal(0xC0, HotkeyHook.ParseVirtualKey("·"));
    }

    [Fact]
    public void ParseVirtualKey_AcceptsFunctionKeys()
    {
        Assert.Equal(0x77, HotkeyHook.ParseVirtualKey("F8"));
        Assert.Equal(0x78, HotkeyHook.ParseVirtualKey("F9"));
        Assert.Equal(0x87, HotkeyHook.ParseVirtualKey("F24"));
    }

    [Fact]
    public void ParseVirtualKey_AcceptsLettersAndDigits()
    {
        Assert.Equal(0x41, HotkeyHook.ParseVirtualKey("a"));
        Assert.Equal(0x41, HotkeyHook.ParseVirtualKey("A"));
        Assert.Equal(0x35, HotkeyHook.ParseVirtualKey("5"));
    }

    [Fact]
    public void ParseVirtualKey_RejectsCombos()
    {
        Assert.Null(HotkeyHook.ParseVirtualKey("Ctrl+`"));
        Assert.Null(HotkeyHook.ParseVirtualKey("Ctrl+Alt+R"));
    }

    [Fact]
    public void ParseVirtualKey_RejectsUnknownText()
    {
        Assert.Null(HotkeyHook.ParseVirtualKey(""));
        Assert.Null(HotkeyHook.ParseVirtualKey("NoSuchKey"));
    }

    [Fact]
    public void KeyNameAndParseVirtualKey_RoundTripForPunctuation()
    {
        foreach (var vk in new[] { 0xC0, 0xBD, 0xBB, 0xDB, 0xDD, 0xBA, 0xDE, 0xBC, 0xBE, 0xBF })
        {
            var name = HotkeyHook.KeyName(vk);
            Assert.Equal(vk, HotkeyHook.ParseVirtualKey(name));
        }
    }
}
