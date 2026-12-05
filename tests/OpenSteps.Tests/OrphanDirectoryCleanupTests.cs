using OpenSteps.Core.Services;

namespace OpenSteps.Tests;

/// <summary>
/// 孤儿目录清理的判据验证：
/// 只有「没有 session.json 且 images 里一张图都没有」的目录才允许删；
/// 有任何会话内容（哪怕只有一张图）都必须保留。
/// </summary>
public sealed class OrphanDirectoryCleanupTests : IDisposable
{
    private readonly string _root;

    public OrphanDirectoryCleanupTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "opensteps-orphan-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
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
            // 测试清理失败不影响结论
        }
    }

    private string CreateSessionDirectory(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "images"));
        return dir;
    }

    [Fact]
    public void RemovesDirectory_WithNoSessionFileAndNoImages()
    {
        var orphan = CreateSessionDirectory("orphan");
        var store = new SessionStore(_root);

        var removed = store.CleanOrphanDirectories();

        Assert.Contains(orphan, removed);
        Assert.False(Directory.Exists(orphan));
    }

    [Fact]
    public void KeepsDirectory_ThatHasSessionFile()
    {
        var sessionDir = CreateSessionDirectory("real");
        File.WriteAllText(Path.Combine(sessionDir, "session.json"), "{}");
        var store = new SessionStore(_root);

        var removed = store.CleanOrphanDirectories();

        Assert.DoesNotContain(sessionDir, removed);
        Assert.True(Directory.Exists(sessionDir));
    }

    [Fact]
    public void KeepsDirectory_ThatHasImagesButNoSessionFile()
    {
        // 异常中断留下的"有图无清单"目录：可能仍可救回，不能删
        var sessionDir = CreateSessionDirectory("has-image");
        File.WriteAllBytes(Path.Combine(sessionDir, "images", "step-001.png"), [1, 2, 3]);
        var store = new SessionStore(_root);

        var removed = store.CleanOrphanDirectories();

        Assert.DoesNotContain(sessionDir, removed);
        Assert.True(Directory.Exists(sessionDir));
    }

    [Fact]
    public void DryRun_ListsButDoesNotDelete()
    {
        var orphan = CreateSessionDirectory("orphan-dry");
        var store = new SessionStore(_root);

        var listed = store.CleanOrphanDirectories(dryRun: true);

        Assert.Contains(orphan, listed);
        Assert.True(Directory.Exists(orphan));
    }

    [Fact]
    public void MissingRootDirectory_ReturnsEmpty()
    {
        var store = new SessionStore(Path.Combine(_root, "does-not-exist"));

        var removed = store.CleanOrphanDirectories();

        Assert.Empty(removed);
    }
}
