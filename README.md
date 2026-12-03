# OpenSteps 中文版

> 本分支是基于上游 [ebanez8/openstep](https://github.com/ebanez8/openstep) 的中文改造版，版本 1.0.0-zh。

## 中文版改了什么

1. **全中文界面**：窗口按钮、提示、错误弹窗、托盘状态、自动生成的步骤标题、导出的文档标题与落款，全部汉化并按中文语序重写（例如“点击“保存”按钮”“在“搜索”输入框中输入”“按下 Ctrl+S”）。
2. **可自定义全局快捷键**：默认 F9，按一下开始录制、再按一下停止；窗口隐藏后依然有效。点工具栏上显示当前键（如 F9）的按钮，再按下想用的键即可修改，支持 F1-F12 或 Ctrl/Alt/Shift + 字母。设置保存在 `%LOCALAPPDATA%/OpenSteps/settings.json`。
3. **术语自然化**：“导出指南”改为“生成文档”，默认标题为“操作记录 12月3日 13：26”。时间用中文全角冒号，保证界面与导出文件名一致。

## 使用

下载 Releases 里的 `步骤记录器-中文版.exe`（单文件自包含，无需预装 .NET），双击运行后屏幕底部出现悬浮工具栏：
- 最左侧横线＝拖拽柄（用于移动工具栏，**不是菜单**）
- 截图模式下拉 → 开始 / 暂停 / 停止 → 测试截图 → 已保存的指南 → 快捷键按钮 → 关闭

未做数字签名，Windows SmartScreen 首次启动可能提示，属正常现象。

## 构建与测试

```bash
dotnet build OpenSteps.sln -c Release
dotnet test OpenSteps.sln -c Release
dotnet publish src/OpenSteps.App/OpenSteps.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish-single
```

需要 .NET 8 SDK。测试基线：71/71 通过。

## 项目文档

- [上手指南](上手指南.md) — 环境、构建、运行、常见坑
- [项目状态快照](项目状态快照.md) — 版本、进度、风险
- [需求与规划](需求与规划.md) — 功能清单与变更
- [技术规格与规范](技术规格与规范.md) — 架构、硬规则、永久坑
- [决策记录](决策记录.md) — 决策与理由
- [历史对话](历史对话.md) — 时间线流水

## 已知限制

- 快捷键只接受 F1-F12 或 Ctrl/Alt/Shift + 字母，避免日常打字误触。
- 这是 fork 改造，上游更新不会自动合并。
- 改造前录制的旧会话标题保持原样，不影响使用。

---

## 以下为上游原版说明（英文）

# OpenSteps

> [!WARNING]
> OpenSteps is an early Windows beta. It is usable for local workflow capture, but you should review every screenshot before sharing or exporting a guide.

<p align="center"><strong>A Windows-native recorder for turning desktop workflows into clean step-by-step guides.</strong></p>

OpenSteps records what you do on Windows, captures screenshots and click context, then turns the result into an editable guide you can export as Markdown or HTML. It is built for support docs, onboarding notes, internal SOPs, QA repro steps, and tutorials where you want a local tool instead of a cloud recorder.

<p align="center">
  <img src="img/initial.png" alt="OpenSteps before recording" width="720" />
  <br />
  <em>OpenSteps before recording</em>
</p>

<p align="center">
  <img src="img/guide.png" alt="OpenSteps guide editor" width="720" />
  <br />
  <em>Editing a captured guide</em>
</p>

## What It Does

- Records desktop workflows with global click, right-click, and double-click capture.
- Captures screenshots, click highlights, active-window metadata, and UI Automation context.
- Supports full-desktop screenshots or active-window-only screenshots.
- Skips OpenSteps UI, taskbar, and system-tray clicks so recordings stay focused on the real workflow.
- Saves recordings locally as editable sessions.
- Lets you rename guides, edit step titles and descriptions, reorder steps, delete steps, and insert manual steps.
- Lets you capture a screenshot for a manual step.
- Supports screenshot redaction, cropping, annotations, and screenshot replacement before export.
- Collapses long step cards so larger recordings are easier to edit.
- Exports portable Markdown or HTML guides with relative image links.

## Why It Exists

Windows Steps Recorder was useful, but it is dated and limited. OpenSteps is a modern local-first replacement for people who need to document Windows workflows quickly without uploading screenshots, installing a browser extension, or using a SaaS account.

OpenSteps is especially useful for:

- IT support guides.
- Internal process documentation.
- QA reproduction steps.
- Customer support walkthroughs.
- Training and onboarding material.
- Personal notes for repeated desktop tasks.

## Download

Download the latest `OpenSteps-*-win-x64.zip` from [GitHub Releases](https://github.com/ebanez8/openstep/releases), extract it, and run:

```text
OpenSteps.App.exe
```

The Windows x64 release is self-contained, so the .NET runtime does not need to be installed separately.

OpenSteps is not code-signed yet. Windows SmartScreen may warn on first launch.

## Export

OpenSteps exports a portable folder containing the guide file and ordered screenshots:

```text
Exported Guide/
guide.md
guide.html
images/
step-001.png
step-002.png
step-003.png
```

Markdown and HTML exports use relative links such as:

```markdown
![Step 1](images/step-001.png)
```

The exported guide does not link back to `%LOCALAPPDATA%`, so you can move or share the export folder as a self-contained guide.

## Privacy

OpenSteps runs locally. It does not require an account, does not upload screenshots, and does not include telemetry.

Recordings are saved under:

```text
%LOCALAPPDATA%\OpenSteps\Sessions
```

Each saved session contains a `session.json` file and local screenshots. You can reopen, rename, edit, delete, and export sessions again.

Screenshot modes affect how much screen content is captured:

- **Full desktop** captures all visible monitors.
- **Active window only** captures the foreground window when possible.

If active-window capture fails, OpenSteps falls back to full-desktop capture so the step is not lost. Screenshots can still contain private data, so review every step before sharing a guide. Use crop and redaction to remove irrelevant or sensitive areas.

The guide editor can import or paste a replacement screenshot when active-window capture grabs the wrong image. Screenshot annotations include rectangles, arrows, semi-transparent highlights, and sequential number or letter markers. Annotation edits are baked into a new PNG copy in the session images folder, so the original captured screenshot is not overwritten.

OpenSteps detects that typing happened, but it does not store typed characters by default. Safe keys such as `Enter`, `Tab`, and shortcuts like `Ctrl+S` may be recorded as documentation steps. Password and secure fields are treated cautiously.

## Build From Source

Requirements:

- Windows 10 or newer.
- .NET 8 SDK with Windows Desktop runtime.

Build and run:

```powershell
dotnet build OpenSteps.sln
dotnet run --project src\OpenSteps.App\OpenSteps.App.csproj
```

Run tests:

```powershell
dotnet test OpenSteps.sln
```

## Known Limits

- Elevated/admin apps may block hooks, screenshots, or metadata unless OpenSteps is also elevated.
- Some apps expose little or no UI Automation metadata; screenshots and click coordinates should still work.
- Active-window capture depends on Windows reporting usable window bounds.
- Full-screen apps and protected content may interfere with screenshot capture.
- Active-window capture may fall back to full-desktop capture when a window cannot be captured safely.
- The app is Windows-first and currently targets local desktop workflows only.

## Roadmap

- More reliable capture around unusual shell surfaces.
- Better generated titles from UI Automation metadata.
- More editor polish for long guides.
- Richer HTML export styling.

## Contributing

See [AGENTS.md](AGENTS.md) for repository guidelines. Keep changes focused, add tests for core behavior, and include manual verification notes for capture or WPF UI changes.

## License

MIT. See [LICENSE](LICENSE).
