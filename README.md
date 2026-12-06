# 步骤记录器（OpenSteps 中文版）

把一次操作过程录成图文并茂的操作指南：按一下开始，正常操作，再按一下停止——每一步的截图与名称都会自动记录下来，导出的 Markdown 可直接作为操作手册。

> 基于 [ebanez8/openstep](https://github.com/ebanez8/openstep) 的中文改造版。
> 界面、提示、自动生成的步骤标题、导出文档全部为中文，并按中文语序重写（例：「点击"保存"」「在"搜索"输入框中输入」「按下 Ctrl+S」）。

<p align="center">
  <img src="img/initial.png" alt="录制前的工具栏" width="720" />
  <br />
  <em>录制前的工具栏</em>
</p>

---

## 功能

### 录制

- **全局快捷键**：默认 `F9`，开/关切换，主窗口隐藏后依然有效
- **一次专注录一件事**：触发录制时自动收起本程序所有窗口、只留托盘，画面里不混入自己的界面
- **自动截图**：支持「整个屏幕」与「仅活动窗口」两种取景方式
- **可记录的操作**

  | 类型 | 说明 |
  |---|---|
  | 点击 / 双击 / 右键 | 含 Ctrl / Shift / Alt 组合点击 |
  | 拖拽 | 拆成「按住…」+「在…松开」两步 |
  | 长按 | 按住超过 0.4 秒单独成条 |
  | 滚轮 | 按方向与格数记录，正负滚动自动抵消 |
  | 文字输入 | 合并连续输入；**默认不保存具体内容** |
  | 快捷键组合 | Alt+Tab、Ctrl+S、Shift+Tab、F1–F12 等 |

- **自动忽略**：对桌面、任务栏，以及本程序自身界面的操作不会进入记录

### 步骤命名

优先记录「点到了什么」，取不到再逐级回退：

```
具体文字（点行首、行尾都能取到那一段）
    ↓ 取不到时
所在行
    ↓
容器名称（按钮、列表项、输入框…）
    ↓
窗口标题 → 进程名
```

### 整理与导出

- **步骤查看器**：改标题、调整顺序、删除、替换截图、加标注（红圈 / 蓝圈）
- **录制存档**：浏览历史记录，可按「录制时间」或「修改时间」排序；**编辑任意记录都不会打乱录制顺序**
- **导出**：Markdown（含截图与相对链接），整个文件夹可独立分享

---

## 使用

在 [Releases](https://github.com/xenomoprph/openstep/releases) 下载最新的 `StepsRecorder-zh-CN-*.exe`（即中文版的单文件程序，无需预装 .NET），双击运行后屏幕底部出现悬浮工具栏。

| 位置 | 作用 |
|---|---|
| 最左侧横线 | 拖拽柄，按住可移动工具栏（**不是菜单**） |
| 截图模式 | 整个屏幕 / 仅活动窗口 |
| 圆形按钮 | 开始 · 暂停 · 停止 |
| 测试截图 | 立即截一张，确认取景范围 |
| 录制存档 | 浏览历史记录，也可直接开始一次新录制 |
| 快捷键 | 显示当前热键，点一下再按新键即可修改 |
| 关闭 | 退出程序 |

### 快捷键

默认 `F9`，可改为 `F1`–`F12` 或 `Ctrl / Alt / Shift + 字母`。
设置保存在 `%LOCALAPPDATA%\OpenSteps\settings.json`。

| 场景 | 行为 |
|---|---|
| 未录制时按下 | 开始录制（收起所有窗口，只留托盘） |
| 录制中按下 | 停止录制，并打开步骤查看器 |

程序同一时间只运行一个实例：重复启动会把已打开的窗口调到前台，不会产生第二个进程。

---

## 隐私

- 完全本地运行：无需账号、不上传截图、不含遥测
- 录制内容保存在 `%LOCALAPPDATA%\OpenSteps\Sessions`，每条记录含 `session.json` 与截图
- **默认不保存输入的文字内容**，只记录「发生了一次输入」
- 截图可能仍包含敏感信息，分享前请逐张确认；可用裁剪与遮罩处理

---

## 构建

需要 .NET 8 SDK（含 Windows Desktop 运行时）。

```bash
dotnet build OpenSteps.sln -c Release
dotnet test  OpenSteps.sln -c Release
dotnet publish src/OpenSteps.App/OpenSteps.App.csproj \
  -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o ./publish-single
```

产物 `publish-single/OpenSteps.App.exe` 即发布用的 `步骤记录器-中文版.exe`。测试 136 项全绿。

---

## 已知限制

- **自绘界面**（Canvas、游戏、部分 Electron 应用）不向系统暴露控件信息，只能记录到整块区域
- **非 125% 缩放**的屏幕上，个别控件尺寸可能有 1 像素级偏差（不影响功能）
- **提权程序**（以管理员运行的应用）在未提权时可能拦截图与控件信息
- **未做数字签名**，Windows SmartScreen 首次启动会提示，属正常现象
- 仅面向 Windows 桌面场景

---

## 致谢与许可

- 上游项目：[ebanez8/openstep](https://github.com/ebanez8/openstep)
- 许可：[MIT](LICENSE)

<details>
<summary>上游原版说明（英文，保留备查）</summary>

### OpenSteps

> [!WARNING]
> OpenSteps is an early Windows beta. It is usable for local workflow capture, but you should review every screenshot before sharing or exporting a guide.

**A Windows-native recorder for turning desktop workflows into clean step-by-step guides.**

OpenSteps records what you do on Windows, captures screenshots and click context, then turns the result into an editable guide you can export as Markdown or HTML. It is built for support docs, onboarding notes, internal SOPs, QA repro steps, and tutorials where you want a local tool instead of a cloud recorder.

#### What It Does

- Records desktop workflows with global click, right-click, and double-click capture.
- Captures screenshots, click highlights, active-window metadata, and UI Automation context.
- Supports full-desktop screenshots or active-window-only screenshots.
- Skips OpenSteps UI, taskbar, and system-tray clicks so recordings stay focused on the real workflow.
- Saves recordings locally as editable sessions.
- Lets you rename guides, edit step titles and descriptions, reorder steps, delete steps, and insert manual steps.
- Supports screenshot redaction, cropping, annotations, and screenshot replacement before export.
- Exports portable Markdown or HTML guides with relative image links.

#### Privacy

OpenSteps runs locally. It does not require an account, does not upload screenshots, and does not include telemetry. Recordings are saved under `%LOCALAPPDATA%\OpenSteps\Sessions`.

#### Known Limits

- Elevated/admin apps may block hooks, screenshots, or metadata unless OpenSteps is also elevated.
- Some apps expose little or no UI Automation metadata; screenshots and click coordinates should still work.
- Active-window capture depends on Windows reporting usable window bounds.
- Full-screen apps and protected content may interfere with screenshot capture.

</details>
