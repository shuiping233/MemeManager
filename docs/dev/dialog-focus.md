# WinUI 3 弹窗初始焦点与键盘行为规范

本备忘录总结 `ContentDialog`（`AppContentDialog`）及自定义模态浮层在初始焦点与键盘交互上的已知坑点，避免后续往弹窗增加按钮或调整控件顺序时破坏默认输入体验。

## 1. `ContentDialog.DefaultButton` 不控制初始键盘焦点

- `ContentDialog.DefaultButton = ContentDialogButton.Primary` **只负责**两件事：
  1. 给主按钮（如“确定”）加上强调色（蓝色）样式；
  2. 当当前持有焦点的控件不自行消费 `Enter` 时，按 `Enter` 触发主按钮。
- 只要 `ContentDialog.Content` 中存在任何可聚焦控件（`Button`、`DropDownButton`、`TextBox` 等），WinUI 3 `ContentDialog` 在打开流程中会自动把初始键盘焦点放到 `Content` 内**从上到下第一个可聚焦元素**，而不是 `PrimaryButton`。
- 只有当 `Content` 中没有任何可聚焦控件时（如纯 `TextBlock` 的 `ShowMessageAsync` / `ConfirmAsync`），初始焦点才会回退到 `DefaultButton`。

## 2. 辅助按钮不得抢占输入型弹窗的首焦点

- 在 `DialogHelper.PromptTextAsync` 等单文本框输入弹窗中，如果在 `TextBox` 上方追加了 `DropDownButton`、`Button` 等交互控件（例如 OCR 策略与识别按钮），框架默认会把焦点给到最上面的按钮。
- 一旦焦点落在 `Button` / `DropDownButton` 上，用户打开弹窗后不仅无法直接打字，按 `Enter` 或 `Space` 还会直接误触该按钮（如展开下拉菜单），而不是确认弹窗。
- 单文本框弹窗的初始焦点与选区（全选 / 光标置末）必须显式落到 `TextBox`（单行 `AcceptsReturn = false` 时，`TextBox` 持焦点按 `Enter` 仍会正常触发 `DefaultButton`）。

## 3. `ContentDialog.Opened` 中设置焦点的时机约束

- 在 `ContentDialog.Opened` 事件里**同步**调用 `target.Focus(FocusState.Programmatic)`，可能早于框架内部的模板/入场焦点初始化，导致焦点随后被框架拉回 `Content` 的第一个可聚焦控件。
- 若 `TextBox` 上方存在 `Button` / `DropDownButton` 等可聚焦控件，仅靠 `Opened` 中单次 `DispatcherQueuePriority.Low` 回调仍可能与 `ContentDialog` 入场过渡或前置 `MenuFlyout` 关闭时的焦点恢复发生竞态，导致焦点被拉回上方按钮。
- 显式指定弹窗初始焦点时，应：
  1. 使用 `Grid` 代替 `StackPanel` 承载 `Content`：视觉上仍用 `Grid.Row` 让辅助按钮在上方、`TextBox` 在下方，但在 `Children` 集合中把 `TextBox` 放在第一个（`Children[0]`），且不给上方按钮设置更小的 `TabIndex`，使框架的 `FindFirstFocusableElement` 始终优先命中 `TextBox`；
  2. 在 `dialog.Opened` 与 `TextBox.Loaded` 均已就绪后，通过 `DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ...)` 将焦点与选区落定到 `TextBox`（并在 `TextBox.GotFocus` 非指针聚焦时兜底补齐选区），避免 `Opened.Low` 早于 `Loaded` 执行导致 `Focus` 返回 `false`；
  3. 做好弹窗已关闭/用户已开始输入的保护（如 `if (dialogClosed || userEdited) return;`）。

## 4. 变更弹窗时的自查清单

每次新增 `ContentDialog` 或向已有弹窗 `Content` 顶部/中部增删可聚焦控件后，需实测以下交互：
1. 打开弹窗后不碰鼠标，初始焦点与文本选区是否落在预期控件上；
2. 直接按 `Enter` 是否按预期确认（而不是误触辅助按钮）；
3. 按 `Esc` 是否按预期取消；
4. 按 `Tab` / `Shift+Tab` 的焦点流转是否自然。
