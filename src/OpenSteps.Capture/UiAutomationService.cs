using System.Text;
using System.Windows.Automation;
using OpenSteps.Core.Models;

namespace OpenSteps.Capture;

public sealed class UiAutomationService
{
    private static readonly string[] UsefulControlTypes =
    [
        "Button",
        "MenuItem",
        "TabItem",
        "Edit",
        "Hyperlink",
        "ListItem",
        "ComboBox",
        "CheckBox",
        "RadioButton",
        "Text"
    ];

    /// <param name="preferPreciseText">
    /// 是否尝试把过长的元素名精修到「点到的那一小段」。
    /// 点击类动作用 true（能精确到词是加分）；**滚轮用 false**——滚轮只关心"在哪个区域滚动"，
    /// 精修反而会把整句标题切成单字（实测踩过）。
    /// </param>
    public UiElementInfo GetElementAt(int x, int y, bool preferPreciseText = true)
    {
        try
        {
            var element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            if (element is null)
            {
                return Failed("AutomationElement.FromPoint returned no element.");
            }

            var rawElement = Snapshot(element);
            var parentChain = BuildParentChain(element);
            var candidates = CollectCandidates(element, x, y);
            var chosen = ChooseElement(rawElement, candidates, x, y, CollectAncestorElements(element));
            if (preferPreciseText)
            {
                chosen = TryRefineNameByTextPoint(chosen, element, CollectAncestorElements(element), x, y);
            }
            var quality = IsUseful(chosen)
                ? UiAutomationQuality.UsefulElementFound
                : UiAutomationQuality.GenericContainerOnly;

            return new UiElementInfo(
                chosen.Name,
                chosen.AutomationId,
                chosen.ControlType,
                chosen.ClassName,
                chosen.Bounds,
                parentChain.FirstOrDefault()?.Name,
                quality,
                quality == UiAutomationQuality.UsefulElementFound,
                FormatElement(rawElement),
                FormatParentChain(parentChain),
                FormatCandidates(candidates, x, y),
                IsEditable(chosen),
                chosen.IsPassword,
                chosen.IsKeyboardFocusable);
        }
        catch (Exception ex)
        {
            return Failed(ex.Message);
        }
    }

    public UiElementInfo GetFocusedElement()
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null)
            {
                return Failed("AutomationElement.FocusedElement returned no element.");
            }

            var focused = Snapshot(element);
            var parentChain = BuildParentChain(element);
            var quality = IsUseful(focused)
                ? UiAutomationQuality.UsefulElementFound
                : UiAutomationQuality.GenericContainerOnly;

            return new UiElementInfo(
                focused.Name,
                focused.AutomationId,
                focused.ControlType,
                focused.ClassName,
                focused.Bounds,
                parentChain.FirstOrDefault()?.Name,
                quality,
                quality == UiAutomationQuality.UsefulElementFound,
                FormatElement(focused),
                FormatParentChain(parentChain),
                "(focused element lookup)",
                IsEditable(focused),
                focused.IsPassword,
                focused.IsKeyboardFocusable);
        }
        catch (Exception ex)
        {
            return Failed(ex.Message);
        }
    }

    /// <summary>
    /// 读当前焦点控件的**完整文本**（"用户到底输入了什么"靠它）。
    ///
    /// 为什么不用按键拼字：输入法上屏的是汉字、按键给的是拼音。读控件文本再前后对比，
    /// 拿到的是真正的上屏内容（粘贴、自动补全也一并覆盖）。
    /// 读不到（自绘画布、游戏输入框、部分 Electron 应用）返回 null，由调用方退回按键缓冲。
    /// </summary>
    /// <param name="fallbackX">最近一次点击的位置（屏幕像素）。Chromium/Electron 里焦点落在整个文档上、
    /// 读不到文字时，用这个点重新取元素——用户通常就是"点进输入框再打字"。</param>
    /// <param name="isField">返回的文字是不是"输入框里的字"（而不是整页文档正文）。
    /// 页面正文不能当输入内容用——它和用户这一刻打的字没有关系。</param>
    public string? TryGetFocusedText(int fallbackX, int fallbackY, out bool isField)
    {
        isField = false;

        try
        {
            var focused = AutomationElement.FocusedElement;
            var focusedType = focused?.Current.ControlType;
            var focusedText = focused is null ? null : TryGetElementText(focused);

            // Chromium/Electron 默认不建无障碍树：焦点元素只会是"整页文档"或读不出文字。
            // 先发一次 WM_GETOBJECT 唤醒（＝屏幕阅读器启动时做的事），等它重建后再读一次。
            if (focusedType is null || focusedType == ControlType.Document || string.IsNullOrEmpty(focusedText))
            {
                WakeUpAccessibility(GetForegroundWindow());
                Thread.Sleep(250);
                focused = AutomationElement.FocusedElement;
                focusedType = focused?.Current.ControlType;
                focusedText = focused is null ? null : TryGetElementText(focused);
                Log("唤醒无障碍后重读：type=" + (focusedType?.ProgrammaticName ?? "null") + " len=" + (focusedText?.Length ?? -1));
            }

            // Chromium/Electron：焦点落在整页文档上，读出来的是"页面正文"，不是输入框里的字。
            // 这种情况必须改用"最近一次点击的位置"取元素——那里才是用户真正在打字的输入框。
            AutomationElement? pointElement = null;
            string? pointText = null;
            var pointType = (ControlType?)null;
            if (fallbackX != int.MinValue)
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        pointElement = AutomationElement.FromPoint(new System.Windows.Point(fallbackX, fallbackY));
                        pointType = pointElement?.Current.ControlType;
                        pointText = pointElement is null ? null : TryGetElementText(pointElement);
                        if (!string.IsNullOrEmpty(pointText))
                        {
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"point#{attempt} 异常 {ex.GetType().Name}: {ex.Message}");
                    }

                    Thread.Sleep(80);
                }
            }

            var pointIsField = pointType is not null
                && (pointType == ControlType.Edit || pointType == ControlType.Text || pointType == ControlType.ComboBox);

            // 页面文档 + 点击处确实是输入框 ⇒ 以输入框为准
            if (focusedType == ControlType.Document && pointIsField && !string.IsNullOrEmpty(pointText))
            {
                isField = true;
                return pointText;
            }

            if (!string.IsNullOrEmpty(focusedText))
            {
                isField = focusedType != ControlType.Document;
                return focusedText;
            }

            if (!string.IsNullOrEmpty(pointText))
            {
                isField = pointIsField;
                return pointText;
            }

            return null;
        }
        catch (Exception ex)
        {
            Log("整体异常 " + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    private const uint WM_GETOBJECT = 0x003D;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowTitle);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>
    /// 唤醒目标应用的无障碍树。
    ///
    /// Chromium/Electron（浏览器、WorkBuddy）收到 WM_GETOBJECT 才会把内部控件（含输入框）暴露出来；
    /// 不发这个请求，焦点永远只是"整页文档"，读不到输入框里的字。屏幕阅读器启动时做的就是这件事。
    /// 只发请求、不改系统设置、不弹窗；超时 200ms，目标无响应也不会拖住录制。
    /// </summary>
    public static void WakeUpAccessibility(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var clientObject = new IntPtr(unchecked((int)0xFFFFFFFC));   // OBJID_CLIENT
        var uiaRoot = new IntPtr(-25);                                // UiaRootObjectId

        Send(hwnd, clientObject, uiaRoot);
        Send(hwnd, clientObject, IntPtr.Zero);

        // Chromium 真正的渲染窗口是子窗口，顶层窗口上发请求有时只唤醒外壳
        var render = FindWindowEx(hwnd, IntPtr.Zero, "Chrome_RenderWidgetHostHWND", null);
        if (render != IntPtr.Zero)
        {
            Send(render, clientObject, uiaRoot);
            Send(render, clientObject, IntPtr.Zero);
        }
    }

    private static void Send(IntPtr hwnd, IntPtr objId, IntPtr lParam)
    {
        try
        {
            SendMessageTimeout(hwnd, WM_GETOBJECT, objId, lParam, SMTO_ABORTIFHUNG, 200, out _);
        }
        catch (Exception)
        {
            // 唤醒失败不影响主流程：读不到就退回按键缓冲
        }
    }

    private static void Log(string message)
    {
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opensteps_uia.log"),
                $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}\n");
        }
        catch (Exception)
        {
            // 诊断日志失败不影响功能
        }
    }

    /// <summary>
    /// 读光标附近的一段文字（默认向前 2000 字），而不是整篇文档。
    /// Chromium 的文档动辄上万字，整篇读又慢又容易超时。
    /// </summary>
    private static string? ReadAroundCaret(TextPattern pattern)
    {
        try
        {
            var selection = pattern.GetSelection();
            if (selection.Length > 0)
            {
                var range = selection[0].Clone();
                try
                {
                    range.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start,
                        System.Windows.Automation.Text.TextUnit.Character, -2000);
                }
                catch (Exception)
                {
                    // 边界不允许移动时忽略
                }

                try
                {
                    range.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.End,
                        System.Windows.Automation.Text.TextUnit.Character, 200);
                }
                catch (Exception)
                {
                    // 同上
                }

                var text = range.GetText(-1);
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
        }
        catch (Exception)
        {
            // 选区读不到就退回整篇
        }

        try
        {
            return pattern.DocumentRange.GetText(-1);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>先试 ValuePattern（标准编辑框最快），再试 TextPattern（浏览器/Electron 走这条）。</summary>
    public static string? TryGetElementText(AutomationElement element)
    {
        string? value = null;
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var valuePattern)
                && valuePattern is ValuePattern current)
            {
                value = current.Current.Value;
            }
        }
        catch (Exception)
        {
            // 控件不支持或不许读：继续试下一种
        }

        // 注意：Chromium 里 ValuePattern 常常"支持但返回空串"，不能就此收工
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        try
        {
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var textPattern)
                && textPattern is TextPattern text)
            {
                var read = ReadAroundCaret(text);
                if (!string.IsNullOrEmpty(read))
                {
                    return read;
                }
            }
        }
        catch (Exception)
        {
            // 同上
        }

        return value;
    }

    /// <summary>
    /// 名称过长时，尝试用「按坐标取文本范围」的接口，取到点击位置真正对应的文字。
    ///
    /// 三级策略（逐级降低要求，任一成功即返回）：
    /// 1. **词级**（TextUnit.Word）—— 点「222」就得到「222」，最精确；
    /// 2. **行级**（TextUnit.Line）—— 词边界不可用时退一步取整行；
    /// 3. 都失败 ⇒ 沿用原来的整段名字。
    ///
    /// 关键：**沿父链逐层尝试**，不只试鼠标正下方那一个元素——
    /// 卡片内部/浏览器段落往往要上升到某一层祖先才实现文本接口。
    /// 任何异常一律静默回退，绝不影响主流程。
    /// </summary>
    private static ElementSnapshot TryRefineNameByTextPoint(
        ElementSnapshot chosen,
        AutomationElement element,
        IReadOnlyList<AutomationElement> ancestors,
        int x,
        int y)
    {
        const int longNameThreshold = 16;
        if (string.IsNullOrWhiteSpace(chosen.Name) || chosen.Name.Length <= longNameThreshold)
        {
            return chosen;
        }

        var candidates = new List<AutomationElement>(ancestors.Count + 1) { element };
        candidates.AddRange(ancestors);

        foreach (var candidate in candidates)
        {
            var refined = TryReadTextAtPoint(candidate, x, y, chosen.Name);
            if (refined is not null)
            {
                return chosen with { Name = refined };
            }
        }

        return chosen;
    }

    private static string? TryReadTextAtPoint(AutomationElement element, int x, int y, string originalName)
    {
        try
        {
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject)
                || patternObject is not TextPattern textPattern)
            {
                return null;
            }

            var point = new System.Windows.Point(x, y);

            var wordText = ReadUnitText(textPattern, point, System.Windows.Automation.Text.TextUnit.Word);
            if (IsUsableText(wordText, originalName))
            {
                return wordText;
            }

            var lineText = ReadUnitText(textPattern, point, System.Windows.Automation.Text.TextUnit.Line);
            return IsUsableText(lineText, originalName) ? lineText : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? ReadUnitText(TextPattern textPattern, System.Windows.Point point, System.Windows.Automation.Text.TextUnit unit)
    {
        try
        {
            var range = textPattern.RangeFromPoint(point);
            if (range is null)
            {
                return null;
            }

            // 不要直接改原 range：部分实现是共享对象，克隆后再扩到目标粒度。
            var unitRange = range.Clone();
            unitRange.ExpandToEnclosingUnit(unit);
            return unitRange.GetText(-1)?.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 词级精修的结果是否可用。
    ///
    /// 门槛（实测教训）：中文没有空格，UIA 的词边界常常退化成**单字**。
    /// 曾把「退格规则在编辑态下的渲染天然就有问题」（21 字）截成「下」（1 字），
    /// 记录出「在"下"上」这种毫无意义的标题。因此要求：
    /// 非空、比原名短、非多行、**且不能比原名短到丢信息**（3 个字以上，或至少占原名三分之一）。
    /// </summary>
    private static bool IsUsableText(string? text, string originalName)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (text.Length >= originalName.Length)
        {
            return false;
        }

        if (text.Length > 120 || text.Contains('\n') || text.Contains('\r'))
        {
            return false;
        }

        // 关键门槛：切得太碎就不要（1–2 个字对长句等于没信息）
        var longEnough = text.Length >= 3 || text.Length * 3 >= originalName.Length;
        return longEnough;
    }

    /// <summary>
    /// 选出「最精确」的目标元素。
    ///
    /// 历史坑：旧逻辑是"鼠标正下方那个元素只要有用就直接用"，
    /// 于是点在卡片里时，整张卡片（ListItem，名字是全部文字）立刻胜出，
    /// **候选里更精确的子元素（如 name=222 的 Text）根本没被看一眼**
    /// ⇒ 记录永远是整卡内容。现改为：
    /// 1. 先在候选里挑「面积最小 + 含点击点 + 有用」的那个（面积最小＝最贴合点击位置）；
    /// 2. 只有当原始元素比它还小（更贴合）时才用原始元素。
    /// </summary>
    private static ElementSnapshot ChooseElement(
        ElementSnapshot rawElement,
        IReadOnlyList<ElementSnapshot> candidates,
        int x,
        int y,
        IReadOnlyList<AutomationElement> ancestors)
    {
        var precise = candidates
            .Where(candidate => candidate.ContainsClick && IsUseful(candidate))
            .OrderBy(candidate => Area(candidate.Bounds))
            .ThenByDescending(candidate => candidate.Depth)   // 面积相同取更深的那层
            .ThenBy(candidate => DistanceFromCenter(candidate.Bounds, x, y))
            .FirstOrDefault();

        if (precise is null)
        {
            return rawElement;
        }

        var rawIsUsable = IsUseful(rawElement) && Contains(rawElement.Bounds, x, y);
        var chosen = rawIsUsable && Area(rawElement.Bounds) <= Area(precise.Bounds) ? rawElement : precise;

        return FallbackForTooShortName(chosen, candidates, ancestors);
    }

    /// <summary>
    /// 元素名过短（1 个字）时换用更可读的名字。
    ///
    /// 实测：滚轮停在某行上时，命中的 Text 元素宽 496 像素、
    /// 但应用给它的名字只有一个字（如「下」）⇒ 记录成「在“下”上」毫无信息量。
    /// 规则：名字长度 ≤ 1 且候选里存在名字明显更完整（≥4 字）且**范围包含该元素**的容器时，
    /// 改用那个容器的名字。
    /// </summary>
    private static ElementSnapshot FallbackForTooShortName(
        ElementSnapshot chosen,
        IReadOnlyList<ElementSnapshot> candidates,
        IReadOnlyList<AutomationElement> ancestors)
    {
        if (chosen.Name is null || chosen.Name.Trim().Length > 1)
        {
            return chosen;
        }

        // 只对「文本」元素做回落：按钮类即使名字只有 1 个字符（如「×」）也是它自己的语义，
        // 换成父容器名反而失真。
        if (!IsControlType(chosen.ControlType, "Text"))
        {
            return chosen;
        }

        if (chosen.Bounds is not { } chosenBounds)
        {
            return chosen;
        }

        var fromCandidates = PickBetterName(candidates, chosen, chosenBounds);

        // 候选扫描可能为空（实测出现过 "none found within RawView search limits"），
        // 此时改用父链上的元素名兜底。
        if (fromCandidates is null && ancestors.Count > 0)
        {
            var parentSnapshots = ancestors
                .Select(ancestor =>
                {
                    try
                    {
                        var current = ancestor.Current;
                        return new ElementSnapshot(
                            EmptyToNull(current.Name),
                            null,
                            null,
                            null,
                            ToBounds(current.BoundingRectangle),
                            false,
                            0,
                            null,
                            false,
                            false,
                            false,
                            false);
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                })
                .Where(snapshot => snapshot is not null)
                .Select(snapshot => snapshot!)
                .ToList();

            fromCandidates = PickBetterName(parentSnapshots, chosen, chosenBounds);
        }

        return fromCandidates is null ? chosen : chosen with { Name = fromCandidates.Name };
    }

    /// <summary>在给定集合里找一个「名字更完整、且范围包住当前元素」的容器。</summary>
    private static ElementSnapshot? PickBetterName(
        IReadOnlyList<ElementSnapshot> pool,
        ElementSnapshot chosen,
        ScreenBounds chosenBounds)
    {
        return pool
            .Where(c => !ReferenceEquals(c, chosen)
                        && c.Name is { Length: >= 4 }
                        && c.Bounds is { } candidateBounds
                        && candidateBounds.X <= chosenBounds.X
                        && candidateBounds.Y <= chosenBounds.Y
                        && candidateBounds.X + candidateBounds.Width >= chosenBounds.X + chosenBounds.Width)
            .OrderBy(c => Area(c.Bounds))
            .FirstOrDefault();
    }

    private static IReadOnlyList<ElementSnapshot> CollectCandidates(AutomationElement root, int x, int y)
    {
        var candidates = new List<ElementSnapshot>();
        var walker = TreeWalker.RawViewWalker;
        // 浏览器/编辑器里的段落文字常在第 6-8 层；4 层只能看到整块容器。
        // 上限放宽到 10 层 / 250 个元素，仍保留上限以防整页巨树拖慢点击。
        const int maxDepth = 10;
        const int maxElements = 250;

        void Visit(AutomationElement element, int depth)
        {
            if (depth > maxDepth || candidates.Count >= maxElements)
            {
                return;
            }

            AutomationElement? child = null;
            try
            {
                child = walker.GetFirstChild(element);
            }
            catch
            {
                return;
            }

            while (child is not null && candidates.Count < maxElements)
            {
                var snapshot = Snapshot(child, x, y, depth);
                if (snapshot.ContainsClick || IsUseful(snapshot))
                {
                    candidates.Add(snapshot);
                }

                Visit(child, depth + 1);

                try
                {
                    child = walker.GetNextSibling(child);
                }
                catch
                {
                    break;
                }
            }
        }

        Visit(root, 1);
        return candidates;
    }

    /// <summary>收集真实父元素（最多 8 层）——文本范围接口只能在元素上调用，快照不行。</summary>
    private static IReadOnlyList<AutomationElement> CollectAncestorElements(AutomationElement element)
    {
        var result = new List<AutomationElement>();
        var walker = TreeWalker.RawViewWalker;
        var current = element;

        for (var i = 0; i < 8; i++)
        {
            AutomationElement? parent;
            try
            {
                parent = walker.GetParent(current);
            }
            catch (Exception)
            {
                break;
            }

            if (parent is null)
            {
                break;
            }

            result.Add(parent);
            current = parent;
        }

        return result;
    }

    private static IReadOnlyList<ElementSnapshot> BuildParentChain(AutomationElement element)
    {
        var parents = new List<ElementSnapshot>();
        var walker = TreeWalker.RawViewWalker;
        var current = element;

        for (var i = 0; i < 5; i++)
        {
            try
            {
                current = walker.GetParent(current);
            }
            catch
            {
                break;
            }

            if (current is null)
            {
                break;
            }

            parents.Add(Snapshot(current));
        }

        return parents;
    }

    private static ElementSnapshot Snapshot(AutomationElement element, int? clickX = null, int? clickY = null, int depth = 0)
    {
        try
        {
            var current = element.Current;
            var bounds = ToBounds(current.BoundingRectangle);
            return new ElementSnapshot(
                EmptyToNull(current.Name),
                EmptyToNull(current.AutomationId),
                EmptyToNull(current.ControlType?.ProgrammaticName?.Replace("ControlType.", "", StringComparison.Ordinal)),
                EmptyToNull(current.ClassName),
                bounds,
                clickX.HasValue && clickY.HasValue && Contains(bounds, clickX.Value, clickY.Value),
                depth,
                null,
                SafeBool(() => current.IsPassword),
                SafeBool(() => current.IsKeyboardFocusable),
                SafePattern(element, ValuePattern.Pattern),
                SafePattern(element, TextPattern.Pattern));
        }
        catch (Exception ex)
        {
            return new ElementSnapshot(null, null, null, null, null, false, depth, ex.Message, false, false, false, false);
        }
    }

    private static UiElementInfo Failed(string message)
    {
        return new UiElementInfo(
            null,
            null,
            null,
            null,
            null,
            null,
            UiAutomationQuality.UiAutomationFailed,
            false,
            $"UI Automation failed: {message}",
            string.Empty,
            string.Empty,
            false,
            false,
            false);
    }

    private static bool IsUseful(ElementSnapshot element)
    {
        var hasName = !string.IsNullOrWhiteSpace(element.Name);
        var hasAutomationId = !string.IsNullOrWhiteSpace(element.AutomationId);
        var usefulControl = UsefulControlTypes.Any(type => IsControlType(element.ControlType, type));

        if (IsGenericContainer(element))
        {
            return false;
        }

        return usefulControl && (hasName || hasAutomationId);
    }

    private static bool IsGenericContainer(ElementSnapshot element)
    {
        var genericClass = string.Equals(element.ClassName, "Microsoft.UI.Content.DesktopChildSiteBridge", StringComparison.OrdinalIgnoreCase);
        var genericPane = IsControlType(element.ControlType, "Pane")
            && string.IsNullOrWhiteSpace(element.Name)
            && string.IsNullOrWhiteSpace(element.AutomationId);

        return genericClass || genericPane;
    }

    private static bool IsEditable(ElementSnapshot element)
    {
        return IsControlType(element.ControlType, "Edit")
            || element.SupportsValuePattern
            || element.SupportsTextPattern;
    }

    private static bool IsControlType(string? actual, string expected)
    {
        return actual?.Contains(expected, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static ScreenBounds? ToBounds(System.Windows.Rect rect)
    {
        return rect.IsEmpty
            ? null
            : new ScreenBounds((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
    }

    /// <summary>
    /// 点击落点是否在元素范围内。
    ///
    /// 带 **4 像素容差**：实测点「行尾」时落点常比相邻子元素边界多出 1–2 像素
    /// （例如点 x=879 而 Text 元素只覆盖到 878），无容差就只能退到覆盖整块的父容器，
    /// 记录变成「整块内容」而不是「那一小段文字」。
    /// </summary>
    private const int HitTolerancePx = 4;

    private static bool Contains(ScreenBounds? bounds, int x, int y)
    {
        return bounds is { } value
            && x >= value.X - HitTolerancePx
            && y >= value.Y - HitTolerancePx
            && x <= value.X + value.Width + HitTolerancePx
            && y <= value.Y + value.Height + HitTolerancePx;
    }

    private static long Area(ScreenBounds? bounds)
    {
        return bounds is { } value ? Math.Max(1L, (long)value.Width * value.Height) : long.MaxValue;
    }

    private static double DistanceFromCenter(ScreenBounds? bounds, int x, int y)
    {
        if (bounds is not { } value)
        {
            return double.MaxValue;
        }

        var centerX = value.X + value.Width / 2.0;
        var centerY = value.Y + value.Height / 2.0;
        return Math.Sqrt(Math.Pow(centerX - x, 2) + Math.Pow(centerY - y, 2));
    }

    private static string FormatElement(ElementSnapshot element)
    {
        return FormatElement(element, null);
    }

    private static string FormatElement(ElementSnapshot element, int? clickX)
    {
        var suffix = clickX.HasValue ? $", contains click: {(element.ContainsClick ? "yes" : "no")}" : string.Empty;
        var error = string.IsNullOrWhiteSpace(element.Error) ? string.Empty : $", error: {element.Error}";
        return $"depth {element.Depth}: name={element.Name ?? "(empty)"}, control={element.ControlType ?? "(unknown)"}, class={element.ClassName ?? "(none)"}, automationId={element.AutomationId ?? "(none)"}, bounds={FormatBounds(element.Bounds)}, editable={(IsEditable(element) ? "yes" : "no")}, password={(element.IsPassword ? "yes" : "no")}, focusable={(element.IsKeyboardFocusable ? "yes" : "no")}{suffix}{error}";
    }

    private static string FormatParentChain(IReadOnlyList<ElementSnapshot> parents)
    {
        if (parents.Count == 0)
        {
            return "(none)";
        }

        var builder = new StringBuilder();
        for (var i = 0; i < parents.Count; i++)
        {
            builder.AppendLine($"parent {i + 1}: {FormatElement(parents[i])}");
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatCandidates(IReadOnlyList<ElementSnapshot> candidates, int x, int y)
    {
        if (candidates.Count == 0)
        {
            return "(none found within RawView search limits)";
        }

        var builder = new StringBuilder();
        foreach (var candidate in candidates.Take(20))
        {
            builder.AppendLine(FormatElement(candidate, x));
        }

        if (candidates.Count > 20)
        {
            builder.AppendLine($"... {candidates.Count - 20} more candidates omitted");
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatBounds(ScreenBounds? bounds)
    {
        return bounds is { } value
            ? $"({value.X}, {value.Y}) {value.Width}x{value.Height}"
            : "(unknown)";
    }

    private static string? EmptyToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool SafeBool(Func<bool> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return false;
        }
    }

    private static bool SafePattern(AutomationElement element, AutomationPattern pattern)
    {
        try
        {
            return element.TryGetCurrentPattern(pattern, out _);
        }
        catch
        {
            return false;
        }
    }

    private sealed record ElementSnapshot(
        string? Name,
        string? AutomationId,
        string? ControlType,
        string? ClassName,
        ScreenBounds? Bounds,
        bool ContainsClick = false,
        int Depth = 0,
        string? Error = null,
        bool IsPassword = false,
        bool IsKeyboardFocusable = false,
        bool SupportsValuePattern = false,
        bool SupportsTextPattern = false);
}
