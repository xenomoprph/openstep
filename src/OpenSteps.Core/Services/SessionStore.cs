using System.Text.Json;
using OpenSteps.Core.Models;

namespace OpenSteps.Core.Services;

public sealed class SessionStore : ISessionStorageService
{
    private const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public string RootDirectory { get; }

    /// <summary>
    /// 写入串行化：自动保存与手动保存可能并发触发，
    /// 两个 SaveAsync 同时写同一个 .tmp 会互相踩踏（实测：并发保存时读取会拿到 null）。
    /// 保存频率低，串行化的代价可忽略。
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public SessionStore(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenSteps",
            "Sessions");
    }

    public async Task SaveSessionAsync(RecordingSession session, CancellationToken cancellationToken = default)
    {
        await SaveAsync(session, cancellationToken);
    }

    public async Task<string> SaveAsync(RecordingSession session, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            return await SaveCoreAsync(session, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<string> SaveCoreAsync(RecordingSession session, CancellationToken cancellationToken)
    {
        var sessionDirectory = GetSessionDirectory(session.Id);
        var imagesDirectory = Path.Combine(sessionDirectory, "images");
        Directory.CreateDirectory(imagesDirectory);

        session.SchemaVersion = CurrentSchemaVersion;
        session.SessionDirectory = sessionDirectory;
        session.OutputDirectory = sessionDirectory;
        session.UpdatedAt = DateTimeOffset.Now;

        for (var i = 0; i < session.Steps.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = session.Steps[i];
            step.Index = i + 1;
            PersistStepImage(step, imagesDirectory, edited: false);
            PersistStepImage(step, imagesDirectory, edited: true);
        }

        // 原子写：见 WriteSessionJsonAsync（存盘与"只改元信息"共用同一份实现，避免两处写盘逻辑漂移）。
        await WriteSessionJsonAsync(session, cancellationToken);

        return GetSessionJsonPath(session.Id);
    }

    /// <summary>
    /// 原子写 session.json：先写临时文件，成功后再整体替换。
    ///
    /// 为什么不能直接用 File.Create：它会**立刻把旧文件截断成 0 字节**——一旦序列化中途失败/进程被杀，
    /// 就留下半截 JSON，读取时判定损坏 ⇒ 会话从存档里消失且原件已被覆盖，无法恢复。
    ///
    /// 单点实现：内容存盘（SaveCoreAsync）与仅改元信息（SetStarredAsync）都走这里。
    /// </summary>
    private async Task WriteSessionJsonAsync(RecordingSession session, CancellationToken cancellationToken)
    {
        var jsonPath = GetSessionJsonPath(session.Id);
        var tempPath = jsonPath + ".tmp";

        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, session, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            // 同卷 Move(overwrite) 是原子替换：要么还是旧内容，要么完整换成新内容。
            File.Move(tempPath, jsonPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception)
                {
                    // 残留临时文件不影响正确性，下次保存会覆盖
                }
            }
        }
    }

    public async Task<RecordingSession?> LoadSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        return await LoadAsync(GetSessionJsonPath(sessionId), cancellationToken);
    }

    public async Task<RecordingSession?> LoadLatestAsync(CancellationToken cancellationToken = default)
    {
        var sessions = await ListSessionsAsync(cancellationToken: cancellationToken);
        var latest = sessions.FirstOrDefault();
        return latest is null ? null : await LoadSessionAsync(latest.Id, cancellationToken);
    }

    public async Task<RecordingSession?> LoadAsync(string sessionJsonPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sessionJsonPath))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(sessionJsonPath, cancellationToken);
            var session = JsonSerializer.Deserialize<RecordingSession>(json, JsonOptions);
            if (session is null || session.SchemaVersion > CurrentSchemaVersion)
            {
                return null;
            }

            ApplyLegacyImagePaths(session, json);
            ResolveRuntimePaths(session, Path.GetDirectoryName(sessionJsonPath) ?? string.Empty);
            return session;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (Exception)
        {
            // 兜底：路径非法字符（ArgumentException）、权限不足、UIA 残留字段异常等
            // 都会让"一条坏档"变成"整个列表加载失败"，这里统一降级为"跳过这条"。
            return null;
        }
    }

    /// <param name="sortByUpdated">
    /// true＝按"最后修改时间"排序（最近编辑的在最前）；
    /// false＝按"录制完成时刻"排序（编辑不会打乱录制先后顺序，默认）。
    /// </param>
    public async Task<IReadOnlyList<SessionSummary>> ListSessionsAsync(bool sortByUpdated = false, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return [];
        }

        var summaries = new List<SessionSummary>();
        foreach (var sessionJson in Directory.EnumerateFiles(RootDirectory, "session.json", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecordingSession? session;
            try
            {
                session = await LoadAsync(sessionJson, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                continue;   // 单条坏档不得连坐整个存档列表
            }

            if (session is null)
            {
                continue;
            }

            summaries.Add(new SessionSummary
            {
                Id = session.Id,
                Title = session.Title,
                CreatedAt = session.CreatedAt,
                UpdatedAt = session.UpdatedAt,
                CompletedAt = session.CompletedAt,
                StepCount = session.Steps.Count,
                IsStarred = session.IsStarred,
                ThumbnailPath = session.Steps.Select(step => step.EffectiveScreenshotPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
            });
        }

        // 默认按「录制完成时刻」排序（旧会话回落创建时刻）：编辑步骤会刷新 UpdatedAt，
        // 若按它排序，改一次步骤就让这条跳到最前 —— 顺序不再代表录制先后。
        return sortByUpdated
            ? summaries.OrderByDescending(summary => summary.UpdatedAt).ToList()
            : summaries.OrderByDescending(summary => summary.CompletedAt ?? summary.CreatedAt).ToList();
    }


    /// <summary>
    /// 清理"孤儿目录"：**既没有 session.json、images 里也没有任何文件**的会话目录。
    ///
    /// 为什么需要：目录是惰性创建的（截图/保存时才建），但异常中断、早期版本的"启动即建目录"
    /// 都会留下空壳目录。这类目录不承载任何内容，删掉零风险；只要目录里有 session.json
    /// 或任何一张图，就**一律不动**。
    ///
    /// @param dryRun true 时只列出待清理目录，不实际删除（用于首次确认）。
    /// @returns 被删除（或 dryRun 时被列出）的目录路径。
    /// </summary>
    public IReadOnlyList<string> CleanOrphanDirectories(bool dryRun = false)
    {
        var removed = new List<string>();
        if (!Directory.Exists(RootDirectory))
        {
            return removed;
        }

        foreach (var directory in Directory.EnumerateDirectories(RootDirectory))
        {
            try
            {
                var hasSessionFile = File.Exists(Path.Combine(directory, "session.json"));
                if (hasSessionFile)
                {
                    continue;
                }

                var imagesDirectory = Path.Combine(directory, "images");
                var hasImages = Directory.Exists(imagesDirectory)
                    && Directory.EnumerateFiles(imagesDirectory, "*", SearchOption.AllDirectories).Any();
                if (hasImages)
                {
                    continue;
                }

                if (!dryRun)
                {
                    Directory.Delete(directory, recursive: true);
                }

                removed.Add(directory);
            }
            catch (Exception)
            {
                // 单个目录删不掉（被占用等）不影响其他目录与主流程
            }
        }

        return removed;
    }

    public Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var directory = GetSessionDirectory(sessionId);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    public async Task RenameSessionAsync(Guid sessionId, string newTitle, CancellationToken cancellationToken = default)
    {
        var session = await LoadSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return;
        }

        session.Title = string.IsNullOrWhiteSpace(newTitle) ? "未命名文档" : newTitle.Trim();
        await SaveSessionAsync(session, cancellationToken);
    }

    /// <summary>
    /// 设置星标（收藏 / 锁定）。
    ///
    /// 两点刻意为之：
    /// ① **不刷新 UpdatedAt** —— 星标是元信息、不是内容修改。若刷新它，「按修改时间」排序会把卡片顶到最前，
    ///    用户点一下星标就整列重排，属于没来由的副作用。
    /// ② **不重写截图** —— 只动 session.json 一个文件（内容存盘才会重新落图），点星标不必等 IO。
    /// </summary>
    public async Task SetStarredAsync(Guid sessionId, bool isStarred, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var session = await LoadSessionAsync(sessionId, cancellationToken);
            if (session is null || session.IsStarred == isStarred)
            {
                return;
            }

            session.IsStarred = isStarred;
            await WriteSessionJsonAsync(session, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private void PersistStepImage(RecordedStep step, string imagesDirectory, bool edited)
    {
        var sourcePath = edited ? step.EditedScreenshotPath : step.ScreenshotPath;
        var relativePath = edited ? step.EditedScreenshotRelativePath : step.ScreenshotRelativePath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            if (edited)
            {
                step.EditedScreenshotRelativePath = null;
                step.EditedScreenshotPath = null;
            }

            return;
        }

        var fileName = Path.GetFileName(sourcePath);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            fileName = edited ? $"step-{step.Index:000}-redacted.png" : $"step-{step.Index:000}.png";
            relativePath = Path.Combine("images", fileName).Replace('\\', '/');
        }

        var destination = Path.Combine(imagesDirectory, Path.GetFileName(relativePath));
        if (!Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourcePath, destination, overwrite: true);
        }

        if (edited)
        {
            step.EditedScreenshotRelativePath = relativePath;
            step.EditedScreenshotPath = destination;
        }
        else
        {
            step.ScreenshotRelativePath = relativePath;
            step.ScreenshotPath = destination;
            step.ScreenshotCaptured = true;
        }
    }

    private static void ResolveRuntimePaths(RecordingSession session, string sessionDirectory)
    {
        session.SessionDirectory = sessionDirectory;
        session.OutputDirectory = sessionDirectory;
        foreach (var step in session.Steps)
        {
            step.ScreenshotPath = ResolvePath(sessionDirectory, step.ScreenshotRelativePath, step.ScreenshotPath);
            step.EditedScreenshotPath = ResolvePath(sessionDirectory, step.EditedScreenshotRelativePath, step.EditedScreenshotPath);
        }
    }

    private static void ApplyLegacyImagePaths(RecordingSession session, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("steps", out var stepsElement) || stepsElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var count = Math.Min(session.Steps.Count, stepsElement.GetArrayLength());
            for (var i = 0; i < count; i++)
            {
                var stepElement = stepsElement[i];
                var step = session.Steps[i];
                if (string.IsNullOrWhiteSpace(step.ScreenshotRelativePath)
                    && stepElement.TryGetProperty("screenshotPath", out var screenshotPath)
                    && screenshotPath.ValueKind == JsonValueKind.String)
                {
                    step.ScreenshotPath = screenshotPath.GetString();
                }

                if (string.IsNullOrWhiteSpace(step.EditedScreenshotRelativePath)
                    && stepElement.TryGetProperty("editedScreenshotPath", out var editedScreenshotPath)
                    && editedScreenshotPath.ValueKind == JsonValueKind.String)
                {
                    step.EditedScreenshotPath = editedScreenshotPath.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private static string? ResolvePath(string sessionDirectory, string? relativePath, string? fallbackPath)
    {
        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            return Path.GetFullPath(Path.Combine(sessionDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        return fallbackPath;
    }

    private string GetSessionJsonPath(Guid sessionId)
    {
        return Path.Combine(GetSessionDirectory(sessionId), "session.json");
    }

    private string GetSessionDirectory(Guid sessionId)
    {
        return Path.Combine(RootDirectory, sessionId.ToString("N"));
    }
}
