using OpenSteps.Core.Models;
using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

/// <summary>
/// 会话保存的原子性：覆盖保存时不能出现「半截 JSON」。
/// 历史缺陷：先用 File.Create 截断旧文件再流式序列化，任何中断都会毁掉整条会话。
/// </summary>
public sealed class SessionSaveAtomicityTests : IDisposable
{
    private readonly string _root;
    private readonly SessionStore _store;

    public SessionSaveAtomicityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "opensteps-atomic-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _store = new SessionStore(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // 忽略清理失败
        }
    }

    private static RecordingSession CreateSession(string title, int stepCount)
    {
        var session = new RecordingSession
        {
            Title = title,
            SessionDirectory = Path.GetTempPath(),
            OutputDirectory = Path.GetTempPath()
        };

        for (var i = 0; i < stepCount; i++)
        {
            session.Steps.Add(new RecordedStep
            {
                Index = i + 1,
                GeneratedTitle = $"{title} - 步骤 {i + 1}",
                UserTitle = $"{title} - 步骤 {i + 1}"
            });
        }

        return session;
    }

    [Fact]
    public async Task OverwriteSave_LeavesNewContentReadable()
    {
        var session = CreateSession("第一版", 2);
        await _store.SaveAsync(session);

        session.Title = "第二版";
        await _store.SaveAsync(session);

        var loaded = await _store.LoadSessionAsync(session.Id);

        Assert.NotNull(loaded);
        Assert.Equal("第二版", loaded!.Title);
        Assert.Equal(2, loaded.Steps.Count);
    }

    [Fact]
    public async Task Save_DoesNotLeaveTempFileBehind()
    {
        var session = CreateSession("临时文件检查", 1);
        var jsonPath = await _store.SaveAsync(session);

        Assert.False(File.Exists(jsonPath + ".tmp"));
    }

    [Fact]
    public async Task ConcurrentSaves_AlwaysLeaveDeserializableFile()
    {
        var session = CreateSession("并发保存", 3);
        var failures = 0;

        // 并发反复覆盖同一份会话：无论谁最后写入，落盘的文件都必须是完整可读的
        for (var round = 0; round < 8; round++)
        {
            session.Title = $"并发保存 第 {round} 轮";
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _store.SaveAsync(session)));

            var loaded = await _store.LoadSessionAsync(session.Id);
            if (loaded is null)
            {
                failures++;
            }
        }

        Assert.Equal(0, failures);
        Assert.False(File.Exists(Path.Combine(_root, session.Id.ToString("N"), "session.json.tmp")));
    }

    [Fact]
    public async Task Save_DoesNotSerializeDerivedText()
    {
        // 派生属性（含 60 多行调试文本与本机绝对路径）不该进 JSON：
        // 曾导致每步膨胀数 KB，200 步存档达数 MB。
        var session = CreateSession("派生字段检查", 2);
        var jsonPath = await _store.SaveAsync(session);
        var json = await File.ReadAllTextAsync(jsonPath);

        Assert.DoesNotContain("metadataSummary", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("displayTitle", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("actionLabel", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hasRedactions", json, StringComparison.OrdinalIgnoreCase);
    }
}
