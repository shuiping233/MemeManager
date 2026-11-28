# 汇报纪律与单元测试

## 每个小任务完成后的汇报（必做）

每完成一个 Phase 里的小任务，必须使用 git commit 提交（一个 git commit 对应一个任务），然后向用户汇报时必须包含两段：

1. 做了什么：简述本次改动（文件 / 抽了什么 / 谁注入谁）。
2. 你需要测什么：明确告诉用户要手动验证哪些功能点；若本次改动纯属内部结构搬迁、对外部行为零影响（如仅把查询出口从 `_engine.Xxx` 换成 `ViewModel.Xxx`、未改任何可见逻辑），则明确写「不用测」，不要含糊。

目的：用户在跑 `dotnet build` 之外，知道该手动点哪块功能回归，避免漏测或过度测试。

判断“不用测”的底线：只有当 diff 不改变任何运行时行为（同一输入同一输出、无新增/删除调用、无 UI 文案/时序变化）时才能写“不用测”。凡涉及事件订阅、时序、异步、UI 文案、状态依赖的，都必须给出具体测试项。

## 单元测试补充（必做）

每次任务完成或 commit 后，检查新增内容是否属于非 UI 部分；非 UI 部分需补充对应单元测试并确保通过。

范围示例：`MemeManager.Core` 中的 `Infrastructure`（纯算法/工具）、`Services`、`Models` 可脱离 UI 与 WinRT 验证，测试放在 `MemeManager.Core.Tests/`；依赖 ViewModel 或 WinUI 类型的测试（如 `MainViewModel`、`SettingsViewModel`）放在 `MemeManager.Tests/`；UI 事件、视觉与时序行为仍以手动回归为准。全部单测均采用 xUnit 风格。
