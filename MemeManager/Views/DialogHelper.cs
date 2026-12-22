using System.Text;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace MemeManager.Views;

// 详见 https://github.com/Editird/ContentDialog_EntranceTransitionBug/blob/main/report-zh.md#12-app-%E7%AB%AF%E6%9A%AB%E6%99%82%E8%A7%A3%E6%B3%95%E5%B7%B2%E5%AF%A6%E6%B8%AC%E6%9C%89%E6%95%88
// 此class用于修复 WinUI3 dialog "第一次打开没有进场动画" 的bug
public partial class AppContentDialog : ContentDialog
{
    // 资源键在 App 生命周期内稳定，缓存一次即可，避免每个弹窗都查字典。
    private static Style? _defaultContentDialogStyle;
    private static bool _styleResolved;

    public AppContentDialog()
    {
        var style = ResolveDefaultStyle();
        if (style is not null)
        {
            // 显式设置 Style 会压过隐式样式，ShowAsync 时 OnApplyTemplate
            // 拿到的不再是框架内置默认样式，不会触发 re-host。
            Style = style;
        }
    }

    private static Style? ResolveDefaultStyle()
    {
        if (_styleResolved) return _defaultContentDialogStyle;
        _styleResolved = true;

        try
        {
            if (Application.Current?.Resources is { } res
                && res.TryGetValue("DefaultContentDialogStyle", out var value)
                && value is Style s)
            {
                _defaultContentDialogStyle = s;
            }
        }
        catch
        {
            // 资源缺失时静默回退（退化成原 WinUI 行为：第一次没进场动画，但不会崩）。
        }
        return _defaultContentDialogStyle;
    }
}

// 统一模态弹窗 helper：所有弹窗的"标题 + 描述文本"等业务文案都集中在此处，
// 对外只暴露语义化静态方法（如 ShowMoveConflictAsync / ShowCategoryExistsAsync），
// 调用方不再出现硬编码文案，避免各处重复 new AppContentDialog 的样板。
public static class DialogHelper
{
    private const int ConflictLabelMaxLen = 32;

    // 弹窗统一强制主题。默认 Default（跟随其 XamlRoot 所在可视化树）。
    // 在 App.ApplyTheme 中按配置设置：System 时解析为当前系统实际主题，
    // 避免 Win10/Win11 下弹窗主题表现不一致（Win10 默认浅色、Win11 跟随系统）。
    public static ElementTheme DialogTheme { get; set; } = ElementTheme.Default;

    // 当前打开的模态弹窗计数（原子增减）。用于让入口层在“已有模态窗未处理”时
    // 直接拦截其它操作（如拖入文件），避免模态框叠加。任何 ShowAsync 路径都必须在
    // 显示前 +1、关闭后(finally) -1，异常路径亦不例外，否则计数泄漏会永久拦截。
    private static int _openDialogs;

    // 是否有任意模态弹窗正打开（未关闭）。入口层可据此拦截其它用户输入。
    public static bool IsModalOpen => _openDialogs > 0;
    internal static void EnterExternalModal() => Interlocked.Increment(ref _openDialogs);
    internal static void ExitExternalModal() => Interlocked.Decrement(ref _openDialogs);

    // ---------- 基础方法（不直接对外暴露文案，仅内部复用） ----------

    // 标题 + 描述文本。wrap + 可选选中，便于用户复制冲突明细。
    private static async Task ShowMessageAsync(
        XamlRoot xamlRoot, string title, string message, bool selectable = false)
    {
        if (xamlRoot == null) return;
        Interlocked.Increment(ref _openDialogs);
        try
        {
            var content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = selectable,
            };
            var dialog = new AppContentDialog
            {
                Title = title,
                Content = content,
                CloseButtonText = Localization.Get("Dialog_OK"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = xamlRoot,
                RequestedTheme = DialogTheme,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Logger.Log($"[DialogHelper] 弹窗失败(title={title}): {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _openDialogs);
        }
    }

    // 带冲突列表的弹窗：先放说明(intro)，再逐行列出明细。
    private static Task ShowListAsync(
        XamlRoot xamlRoot, string title, string intro, IEnumerable<string> lines)
    {
        var all = new List<string> { intro, "", "明细:" };
        all.AddRange(lines);
        return ShowMessageAsync(xamlRoot, title, string.Join("\n", all), selectable: true);
    }

    // 通用错误提示：文案由调用方传入（标题也传入），用于 Settings 等外部错误。
    public static Task ShowErrorAsync(XamlRoot xamlRoot, string title, string detail) =>
        ShowMessageAsync(xamlRoot, title, detail, selectable: true);

    // 通用提示（标题 + 描述），供各业务场景自由使用。
    public static Task ShowInfoAsync(XamlRoot xamlRoot, string title, string message) =>
        ShowMessageAsync(xamlRoot, title, message);

    // FileWatcher 探测到图片文件从数据目录消失后提醒：本程序拖拽交给外部的是影子副本
    // （DragOutShadow），源文件不会被剪切走，此处针对外部程序或手动操作造成的变更。
    public static Task ShowImageMovedOutAsync(XamlRoot xamlRoot) =>
        ShowMessageAsync(xamlRoot,
            Localization.Get("Dialog_ImageMovedOut_Title"),
            Localization.Get("Dialog_ImageMovedOut_Message"));

    // 写入锁占用提示：当用户主动发起的写操作（导入/移动/删除）已有任务在跑时，
    // 新的写操作入口会先判断写入锁，命中则弹此模态提示并放弃本次操作。
    public static Task ShowWriteBusyAsync(XamlRoot xamlRoot) =>
        ShowMessageAsync(xamlRoot,
            Localization.Get("Batch_WriteBusy_Title"),
            Localization.Get("Batch_WriteBusy_Message"));

    // 确认对话框：带"主按钮 + 取消"，返回用户选择。主按钮文案由 primaryText 指定
    // （如"删除""确定"），用于删除确认等需要二选一的场景。
    public static async Task<ContentDialogResult> ConfirmAsync(
        XamlRoot xamlRoot, string title, string message,
        string primaryText = "", string closeText = "")
    {
        if (xamlRoot == null) return ContentDialogResult.None;
        Interlocked.Increment(ref _openDialogs);
        try
        {
            var content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            var dialog = new AppContentDialog
            {
                Title = title,
                Content = content,
                PrimaryButtonText = string.IsNullOrEmpty(primaryText) ? Localization.Get("Dialog_OK") : primaryText,
                CloseButtonText = string.IsNullOrEmpty(closeText) ? Localization.Get("Dialog_Cancel") : closeText,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                RequestedTheme = DialogTheme,
            };
            return await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Logger.Log($"[DialogHelper] 确认弹窗失败(title={title}): {ex.Message}");
            return ContentDialogResult.None;
        }
        finally
        {
            Interlocked.Decrement(ref _openDialogs);
        }
    }

    // 输入弹窗打开后,文本框光标/选区的初始形态。
    public enum PromptTextSelectionMode
    {
        CursorAtEnd, // 默认:光标停在文本末尾,方便在原名基础上追加
        SelectAll, // 全选原有文本
    }

    // 带输入框的提示弹窗：返回用户输入的文本（已 Trim）。
    // 用户点"取消"或关闭则返回 null；点"确定"即使为空/空白也返回对应字符串。
    // 确定按钮统一蓝色高亮（Primary + DefaultButton=Primary）。
    public static async Task<string?> PromptTextAsync(
        XamlRoot xamlRoot, string title, string placeholder, string? defaultText = null,
        PromptTextSelectionMode selectionMode = PromptTextSelectionMode.CursorAtEnd,
        int maxLength = 0,
        int maxUtf8Bytes = 0,
        Func<CancellationToken, Task<OcrResult>>? ocrRecognize = null,
        bool autoRunOcr = false,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null)
    {
        if (xamlRoot == null) return null;
        Interlocked.Increment(ref _openDialogs);
        using var ocrCts = new CancellationTokenSource();
        try
        {
            string ClampInput(string? raw)
            {
                var s = StripNewlines(raw);
                if (maxLength > 0) s = AppConstants.TruncateToMaxLength(s, maxLength);
                if (maxUtf8Bytes > 0) s = AppConstants.TruncateToMaxUtf8Bytes(s, maxUtf8Bytes);
                return s;
            }

            bool applyingProgrammatic = false;
            bool userEdited = false;
            bool dialogOpened = false;
            bool dialogClosed = false;
            bool initialSelectionApplied = false;

            var box = new TextBox
            {
                PlaceholderText = placeholder,
                Text = ClampInput(defaultText),
                AcceptsReturn = false,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = Math.Clamp(xamlRoot.Size.Height * 0.45, 160, 360),
                MaxLength = maxLength,
            };

            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            box.Paste += async (_, e) =>
            {
                e.Handled = true;
                userEdited = true;
                try
                {
                    var data = Clipboard.GetContent();
                    if (!data.Contains(StandardDataFormats.Text)) return;
                    var raw = await data.GetTextAsync();
                    var pasted = StripNewlines(raw);
                    var current = box.Text ?? string.Empty;
                    int selStart = Math.Clamp(box.SelectionStart, 0, current.Length);
                    int selLen = Math.Clamp(box.SelectionLength, 0, current.Length - selStart);
                    var prefix = current[..selStart];
                    var suffix = current[(selStart + selLen)..];
                    var merged = ClampInput(prefix + pasted + suffix);
                    applyingProgrammatic = true;
                    box.Text = merged;
                    box.SelectionStart = Math.Min(merged.Length, prefix.Length + pasted.Length);
                    applyingProgrammatic = false;
                }
                catch (Exception ex)
                {
                    applyingProgrammatic = false;
                    Logger.Log($"[DialogHelper] 粘贴文本处理失败: {ex.Message}");
                }
            };
            box.TextChanging += (sender, _) =>
            {
                if (!applyingProgrammatic)
                    userEdited = true;

                var current = sender.Text;
                var clamped = ClampInput(current);
                if (clamped == current) return;
                var caret = sender.SelectionStart;
                var beforeCaret = current.AsSpan(0, Math.Min(caret, current.Length));
                int removedBeforeCaret = 0;
                foreach (var ch in beforeCaret)
                {
                    if (ch is '\r' or '\n') removedBeforeCaret++;
                }
                applyingProgrammatic = true;
                sender.Text = clamped;
                sender.SelectionStart = Math.Clamp(caret - removedBeforeCaret, 0, clamped.Length);
                applyingProgrammatic = false;
            };

            object content = box;
            Button? ocrButton = null;
            TextBlock? ocrStatusText = null;
            TextBlock? ocrElapsedText = null;
            bool ocrRunning = false;

            static Brush? ResolveThemeBrush(string key) =>
                Application.Current?.Resources is { } res && res.TryGetValue(key, out var val) && val is Brush b
                    ? b
                    : null;

            void UpdateOcrStatusUi(OcrResult res)
            {
                if (ocrStatusText == null || ocrElapsedText == null) return;
                ocrStatusText.Visibility = Visibility.Visible;
                ocrElapsedText.Visibility = Visibility.Visible;
                ocrElapsedText.Text = string.Format(Localization.Get("Dialog_OcrElapsed_Format"), res.Elapsed.TotalSeconds);

                switch (res.Status)
                {
                    case OcrStatus.Success:
                        ocrStatusText.Text = Localization.Get("Dialog_OcrStatus_Success");
                        if (ResolveThemeBrush("SystemFillColorSuccessBrush") is { } okBrush)
                            ocrStatusText.Foreground = okBrush;
                        else
                            ocrStatusText.ClearValue(TextBlock.ForegroundProperty);
                        break;
                    case OcrStatus.Empty:
                        ocrStatusText.Text = Localization.Get("Dialog_OcrStatus_Empty");
                        ocrStatusText.ClearValue(TextBlock.ForegroundProperty);
                        break;
                    case OcrStatus.Failed:
                        ocrStatusText.Text = Localization.Get("Dialog_OcrStatus_Failed");
                        if ((ResolveThemeBrush("SystemFillColorCriticalBrush") ?? ResolveThemeBrush("SystemErrorTextColor")) is { } errBrush)
                            ocrStatusText.Foreground = errBrush;
                        else
                            ocrStatusText.ClearValue(TextBlock.ForegroundProperty);
                        break;
                }
            }

            bool removeSpaces = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveSpacesRule);
            bool removeEnglishPunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishPunctuationRule);
            bool removeChinesePunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveChinesePunctuationRule);
            bool removeEnglishLetters = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishLettersRule);
            bool removeDigits = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveDigitsRule);

            async Task RunOcrFillAsync(bool onlyIfUnmodified)
            {
                if (ocrRecognize == null || ocrRunning || dialogClosed) return;
                ocrRunning = true;
                if (ocrButton != null)
                {
                    ocrButton.IsEnabled = false;
                    ocrButton.Content = Localization.Get("Dialog_OcrFill_Running");
                }
                try
                {
                    var res = await ocrRecognize(ocrCts.Token);
                    if (dialogClosed) return;
                    UpdateOcrStatusUi(res);

                    if (res.Status != OcrStatus.Success || string.IsNullOrWhiteSpace(res.Text) || (onlyIfUnmodified && userEdited)) return;
                    var processed = OcrTextPostProcessor.Apply(
                        res.Text,
                        removeSpaces,
                        removeEnglishPunctuation,
                        removeChinesePunctuation,
                        removeEnglishLetters,
                        removeDigits);
                    var clamped = ClampInput(processed);

                    applyingProgrammatic = true;
                    box.Text = clamped;
                    box.Focus(FocusState.Programmatic);
                    box.SelectAll();
                    applyingProgrammatic = false;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Logger.Log($"[DialogHelper] OCR 识别失败: {ex.Message}");
                    if (!dialogClosed)
                        UpdateOcrStatusUi(new OcrResult(OcrStatus.Failed, string.Empty, TimeSpan.Zero, ex.Message));
                }
                finally
                {
                    applyingProgrammatic = false;
                    ocrRunning = false;
                    if (!dialogClosed && ocrButton != null)
                    {
                        ocrButton.IsEnabled = true;
                        ocrButton.Content = Localization.Get("Dialog_OcrFill_Button");
                    }
                }
            }

            if (ocrRecognize != null)
            {
                ocrButton = new Button
                {
                    Content = Localization.Get("Dialog_OcrFill_Button"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                ocrButton.Click += async (_, _) => await RunOcrFillAsync(onlyIfUnmodified: false);

                ocrStatusText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed,
                };
                ocrElapsedText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.75,
                    Visibility = Visibility.Collapsed,
                };

                CheckBox MakeRuleCheckBox(string key, bool initial, Action<bool> onChanged)
                {
                    var cb = new CheckBox
                    {
                        Content = Localization.Get(key),
                        IsChecked = initial,
                    };
                    cb.Checked += (_, _) => onChanged(true);
                    cb.Unchecked += (_, _) => onChanged(false);
                    return cb;
                }

                var rulesStack = new StackPanel { Spacing = 6 };
                rulesStack.Children.Add(MakeRuleCheckBox("Dialog_OcrRule_RemoveSpaces", removeSpaces, v => removeSpaces = v));
                rulesStack.Children.Add(MakeRuleCheckBox("Dialog_OcrRule_RemoveEnglishPunctuation", removeEnglishPunctuation, v => removeEnglishPunctuation = v));
                rulesStack.Children.Add(MakeRuleCheckBox("Dialog_OcrRule_RemoveChinesePunctuation", removeChinesePunctuation, v => removeChinesePunctuation = v));
                rulesStack.Children.Add(MakeRuleCheckBox("Dialog_OcrRule_RemoveEnglishLetters", removeEnglishLetters, v => removeEnglishLetters = v));
                rulesStack.Children.Add(MakeRuleCheckBox("Dialog_OcrRule_RemoveDigits", removeDigits, v => removeDigits = v));

                var rulesButton = new DropDownButton
                {
                    Content = Localization.Get("Dialog_OcrRules"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Flyout = new Flyout
                    {
                        Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
                        Content = rulesStack,
                    },
                };

                var topRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                };
                topRow.Children.Add(ocrButton);
                topRow.Children.Add(ocrStatusText);
                topRow.Children.Add(ocrElapsedText);

                var panel = new Grid { RowSpacing = 8 };
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                Grid.SetRow(box, 2);
                Grid.SetRow(rulesButton, 0);
                Grid.SetRow(topRow, 1);

                // ContentDialog 初始焦点按视觉树 Children 顺序查找首个可聚焦控件，
                // 因此将 box 置于 Children[0]（不设更大 TabIndex），同时用 Grid.Row 保持视觉上自上而下的布局。
                panel.Children.Add(box);
                panel.Children.Add(rulesButton);
                panel.Children.Add(topRow);
                content = panel;
            }

            var dialog = new AppContentDialog
            {
                Title = title,
                Content = content,
                PrimaryButtonText = Localization.Get("Dialog_OK"),
                CloseButtonText = Localization.Get("Dialog_Cancel"),
                XamlRoot = xamlRoot,
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = DialogTheme,
            };
            dialog.Closed += (_, _) =>
            {
                dialogClosed = true;
                ocrCts.Cancel();
            };

            void ApplyInitialSelection()
            {
                if (dialogClosed || userEdited || initialSelectionApplied) return;
                initialSelectionApplied = true;
                if (selectionMode == PromptTextSelectionMode.SelectAll)
                    box.SelectAll();
                else
                    box.SelectionStart = box.Text.Length;
            }

            void ScheduleInitialFocus()
            {
                if (!dialogOpened || !box.IsLoaded || dialogClosed || userEdited) return;
                dialog.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (dialogClosed || userEdited) return;
                    bool ok = box.Focus(FocusState.Programmatic);
                    if (ok || box.FocusState != FocusState.Unfocused)
                        ApplyInitialSelection();
                });
            }

            box.Loaded += (_, _) => ScheduleInitialFocus();
            box.GotFocus += (_, _) =>
            {
                if (box.FocusState != FocusState.Pointer)
                    ApplyInitialSelection();
            };

            // 光标/选区必须在对话框打开后设置（构造时控件未进视觉树、操作无效）。
            // 配合视觉树首位为 TextBox + (Opened && Loaded) 后 Low 优先级调度确保焦点和选区稳定落定（详见 docs/dev/dialog-focus.md）。
            dialog.Opened += (_, _) =>
            {
                dialogOpened = true;
                ScheduleInitialFocus();

                if (autoRunOcr && ocrRecognize != null)
                    _ = RunOcrFillAsync(onlyIfUnmodified: true);
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? StripNewlines(box.Text).Trim() : null;
        }
        catch (Exception ex)
        {
            Logger.Log($"[DialogHelper] 输入弹窗失败(title={title}): {ex.Message}");
            return null;
        }
        finally
        {
            Interlocked.Decrement(ref _openDialogs);
        }
    }

    private static string StripNewlines(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r", string.Empty).Replace("\n", string.Empty);

    // 截断标签，避免冲突列表过长
    public static string TruncateLabel(string s)
    {
        s = string.IsNullOrWhiteSpace(s) ? string.Empty : s.Trim();
        return s.Length > ConflictLabelMaxLen ? s.Substring(0, ConflictLabelMaxLen) + "..." : s;
    }

    // ---------- 语义化业务弹窗（文案集中在此） ----------

    // 剪贴板导入：非图片内容
    public static Task ShowClipboardNotImageAsync(XamlRoot xamlRoot) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_CannotImport_Title"), Localization.Get("Dialog_CannotImport_Message"));

    // 剪贴板导入(Ctrl+V)：当前分类已存在相同图片，展示已有冲突图片的标题
    public static Task ShowImageDuplicateAsync(XamlRoot xamlRoot, string category, string existingLabel) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_ImageExists_Title"),
            string.Format(Localization.Get("Dialog_ImageExists_Message"), category, existingLabel));

    // 移动图片失败：目标分类存在相同图片（hash 冲突）
    public static Task ShowMoveConflictAsync(
        XamlRoot xamlRoot, string targetCategory,
        IEnumerable<(string srcLabel, string dstLabel)> conflicts)
    {
        var lines = conflicts.Select(c => $"\"{c.srcLabel}\" -> \"{c.dstLabel}\"");
        return ShowListAsync(
            xamlRoot, Localization.Get("Dialog_MoveFailed_Title"),
            string.Format(Localization.Get("Dialog_MoveFailed_Intro"), targetCategory), lines);
    }

    // 新建/重命名分类时，目标分类名已存在
    public static Task ShowCategoryExistsAsync(XamlRoot xamlRoot, string category) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_CategoryExists_Title"),
            string.Format(Localization.Get("Dialog_CategoryExists_Message"), category));

    // 重命名分类失败（文件夹无法访问等）
    public static Task ShowRenameCategoryFailedAsync(XamlRoot xamlRoot) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_RenameFailed_Title"),
            Localization.Get("Dialog_RenameFailed_Message"));

    // 删除单个图片确认
    public static Task<ContentDialogResult> ConfirmDeleteMemeAsync(XamlRoot xamlRoot, string title) =>
        ConfirmAsync(xamlRoot, Localization.Get("Dialog_DeleteConfirm_Title"), string.Format(Localization.Get("Dialog_DeleteMeme_Message"), title), Localization.Get("Dialog_Delete"));

    // 删除批量图片确认
    public static Task<ContentDialogResult> ConfirmDeleteMemesAsync(XamlRoot xamlRoot, int count) =>
        ConfirmAsync(xamlRoot, Localization.Get("Dialog_DeleteConfirm_Title"), string.Format(Localization.Get("Dialog_DeleteMemes_Message"), count), Localization.Get("Dialog_Delete"));

    // 删除分类确认
    public static Task<ContentDialogResult> ConfirmDeleteCategoryAsync(XamlRoot xamlRoot, string name) =>
        ConfirmAsync(xamlRoot, Localization.Get("Dialog_DeleteCategory_Title"),
            string.Format(Localization.Get("Dialog_DeleteCategory_Message"), name), Localization.Get("Dialog_Delete"));

    // 点击设置里的"退出程序"按钮时弹窗
    public static Task<ContentDialogResult> ShowProgramExitNoticeAsync(XamlRoot xamlRoot) =>
        ConfirmAsync(xamlRoot, Localization.Get("Dialog_ProgramExit_Title"),
            string.Format(Localization.Get("Dialog_ProgramExit_Message")));

    // 新增分类输入
    public static Task<string?> PromptNewCategoryAsync(XamlRoot xamlRoot) =>
        PromptTextAsync(xamlRoot, Localization.Get("Dialog_NewCategory_Title"), Localization.Get("Dialog_NewCategory_Placeholder"),
            maxUtf8Bytes: AppConstants.MaxCategoryNameUtf8Bytes);

    // 重命名分类输入（预填当前名）
    public static Task<string?> PromptRenameCategoryAsync(XamlRoot xamlRoot, string current) =>
        PromptTextAsync(xamlRoot, Localization.Get("Dialog_RenameCategory_Title"), Localization.Get("Dialog_RenameCategory_Placeholder"), current,
            PromptTextSelectionMode.SelectAll, maxUtf8Bytes: AppConstants.MaxCategoryNameUtf8Bytes);

    // 重命名图片输入（预填当前名，可选提供 OCR 按钮与自动识别）
    public static Task<string?> PromptRenameMemeAsync(
        XamlRoot xamlRoot,
        string current,
        Func<CancellationToken, Task<OcrResult>>? ocrRecognize = null,
        bool autoRunOcr = false,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null) =>
        PromptTextAsync(xamlRoot, Localization.Get("Dialog_Rename_Title"), Localization.Get("Dialog_Rename_Placeholder"), current,
            PromptTextSelectionMode.SelectAll, maxLength: AppConstants.MaxMemeTitleLength,
            ocrRecognize: ocrRecognize, autoRunOcr: autoRunOcr, initialOcrRules: initialOcrRules);

    // 粘贴图片到分类输入（预填当前分类）
    public static Task<string?> PromptPasteCategoryAsync(XamlRoot xamlRoot, string current) =>
        PromptTextAsync(xamlRoot, Localization.Get("Dialog_PasteCategory_Title"), Localization.Get("Dialog_PasteCategory_Placeholder"), current,
            maxUtf8Bytes: AppConstants.MaxCategoryNameUtf8Bytes);

    // 路径不存在提示（SettingsPage 复用）
    public static Task ShowPathNotFoundAsync(XamlRoot xamlRoot, string path) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_PathNotFound_Title"),
            string.Format(Localization.Get("Dialog_PathNotFound_Message"), path));

    // 存放路径非法提示（相对路径等，SettingsPage 校验用）
    public static Task ShowStoragePathInvalidAsync(XamlRoot xamlRoot, string path) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_StoragePathInvalid_Title"),
            string.Format(Localization.Get("Dialog_StoragePathInvalid_Message"), path));

    // 分类名非法提示（超长单独提示，其余为 "."/".."、路径分隔符、设备名等）
    public static Task ShowInvalidCategoryNameAsync(XamlRoot xamlRoot, string name)
    {
        int utf8Bytes = Encoding.UTF8.GetByteCount(name);
        if (utf8Bytes > AppConstants.MaxCategoryNameUtf8Bytes)
        {
            return ShowMessageAsync(xamlRoot, Localization.Get("Dialog_NameTooLong_Title"),
                string.Format(Localization.Get("Dialog_CategoryNameTooLong_Message"),
                    utf8Bytes, AppConstants.MaxCategoryNameUtf8Bytes, name));
        }

        return ShowMessageAsync(xamlRoot, Localization.Get("Dialog_InvalidCategoryName_Title"),
            string.Format(Localization.Get("Dialog_InvalidCategoryName_Message"), name));
    }

    // 默认数据目录写入失败（无写权限等）：保证程序仍能启动，提示用户去设置里改目录。
    public static Task ShowDefaultDirWriteFailedAsync(XamlRoot xamlRoot, string dir, string detail) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_DefaultDirWriteFailed_Title"),
            string.Format(Localization.Get("Dialog_DefaultDirWriteFailed_Message"), dir, detail), selectable: true);

    // 启动时发现配置的数据目录不存在或不是文件夹，已回退默认路径。
    public static Task ShowBaseDirRevertedAsync(XamlRoot xamlRoot, string badPath, string defaultPath) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_BaseDirReverted_Title"),
            string.Format(Localization.Get("Dialog_BaseDirReverted_Message"), badPath, defaultPath));

    /// <summary>
    /// 启动时若配置文件发生损坏重置、版本不兼容重置或部分字段迁移丢弃，向用户弹出提示。
    /// </summary>
    public static Task ShowConfigLoadReportAsync(XamlRoot xamlRoot, ConfigLoadReport report)
    {
        var backupText = string.IsNullOrWhiteSpace(report.BackupPath)
            ? Localization.Get("Dialog_ConfigReset_NoBackup")
            : report.BackupPath;

        if (report.Status == ConfigLoadStatus.ResetCorrupted)
        {
            return ShowMessageAsync(
                xamlRoot,
                Localization.Get("Dialog_ConfigReset_Title"),
                string.Format(Localization.Get("Dialog_ConfigReset_Corrupted_Message"), backupText),
                selectable: true);
        }

        if (report.Status == ConfigLoadStatus.ResetUnsupportedVersion)
        {
            var versionLabel = report.SourceVersion.HasValue ? $"v{report.SourceVersion.Value}" : "?";
            return ShowMessageAsync(
                xamlRoot,
                Localization.Get("Dialog_ConfigReset_Title"),
                string.Format(Localization.Get("Dialog_ConfigReset_UnsupportedVersion_Message"), versionLabel, backupText),
                selectable: true);
        }

        var warningLines = string.Join("\n", report.Warnings.Select(w =>
            string.IsNullOrWhiteSpace(w.Detail) ? $"• {w.FieldKey}" : $"• {w.FieldKey} ({w.Detail})"));
        var fromVersion = report.SourceVersion ?? 0;
        return ShowMessageAsync(
            xamlRoot,
            Localization.Get("Dialog_ConfigMigrationWarning_Title"),
            string.Format(Localization.Get("Dialog_ConfigMigrationWarning_Message"), fromVersion, report.TargetVersion, warningLines),
            selectable: true);
    }

    // 拖拽重排失败：过滤视图与拖拽结果不再匹配（拖拽期间搜索词或数据发生变化）。
    // 调用方已把容器顺序回滚到拖拽前，这里提示原因并建议重试。
    public static Task ShowSortFailedAsync(XamlRoot xamlRoot, string reason) =>
        ShowMessageAsync(xamlRoot, Localization.Get("Dialog_SortFailed_Title"),
            string.Format(Localization.Get("Dialog_SortFailed_Message"), reason));

    // 通用安全弹窗：统一处理 XamlRoot 为空、模态计数与主题，供自定义内容弹窗（如关于框）复用，
    // 避免各调用方重复样板，并保证 IsModalOpen 计数一致（入口层据此拦截叠加）。
    public static async Task SafeShowAsync(ContentDialog dialog)
    {
        if (dialog.XamlRoot == null) return;
        Interlocked.Increment(ref _openDialogs);
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Logger.Log($"[DialogHelper] 弹窗失败(title={dialog.Title}): {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _openDialogs);
        }
    }
}
