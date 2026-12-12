# AGENTS.md

## 全局指令

尽量减少代码中的注释数量，保持严格的最低限度，请保证代码本身表达意图而不是注释。几乎不应添加任何注释，除非是在非平凡的代码、参数不自明的函数定义、以及类定义及其成员上。
如果你发现了某些非直觉的当前仓库代码无法表示的bug或者框架性问题, 允许留下注释并指明资料地址url, 若没有外部资料路径, 则注释可以引用 docs/dev/xxx 的文档, 并将详细注意事项和情况在docs/dev/ 形成文档, 而不是直接塞一大坨注释进代码上下文附近

除非注释与你正在修改的内容直接相关，否则不要删除已有注释。
若注释和代码实际表现不一致, 请立刻提出并提供注释修改请求和具体注释修改内容

## 工具

- 使用 `rg` 进行搜索，它比 `grep` 更快。
- 优先使用 `ast-grep`/`sg` 进行代码修改操作或者查询代码相关内容(尤其是操作代码部分), 可以和rg配合一起使用, 若此命令不存在, 请告诉用户并提醒他进行工具安装
- 在大型解决方案中搜索时，尽量通过 `--glob` 或路径参数缩小范围，避免盲目全仓库扫描。
- 对于 C# 代码，优先搜索标识符（类名、方法名、属性名）而非自由文本。

## 代码风格

- 遵循 .NET/C# 常规命名约定：PascalCase 用于类型和成员，camelCase 用于局部变量和参数，`_camelCase` 用于私有字段。
- CS / XAML 文件保持一致的缩进和属性顺序。
- 我们的风格指南禁止使用 emoji。

## 工作流程

- 提交消息使用祈使语气（英文前缀 + 中文标题）。
- 处理需求时, 请尽可能确保细节都符合需求和高可维护性和可读性以及性能需求, 若有细节未确定且未明确可以开始编写代码, 则请问清楚方向和确定足够细节再开始编写内容而不是直接开始编写内容
- 引用代码时，引用名称（类名、方法名、属性名）而非行号，因为行号会随代码变动而失效。
- 自行拆解任务, 大型任务自动分解成小任务, 每个小任务一个commit；做完事情后汇报“做了什么 + 报告你要测什么（或『不用测』）”；非 UI 逻辑补 xUnit：纯核心逻辑（不依赖 WinUI）补到 `MemeManager.Core.Tests/`，依赖 ViewModel / WinUI 类型的补到 `MemeManager.Tests/`，发现能写单测但是没有单测的必须报告并询问是否补上单测。
- 构建或覆盖 `MemeManager` 输出目录前，先检查是否有正在运行的 `MemeManager.exe`；若检测到运行中，先暂停并提醒用户关闭实例，再继续执行构建或测试，避免触发文件锁定重试阻塞。

## 架构相关

- 允许使用 community toolkit 的 UI 控件和类库，方便、能减少重复代码。
- 项目已拆分为纯核心库 `MemeManager.Core`（Models、除剪贴板外的 Services、纯逻辑 Infrastructure）与 WinUI 壳 `MemeManager`（Views、ViewModels、TrayIcon、ClipboardService、Localization），不要在 `MemeManager.Core` 中引入 WinUI / WinRT 依赖。
- `Views/` 保持同级平铺；大型页面若需拆分 code-behind，按 `MainPage.<Feature>.cs` 命名并与 `MainPage.xaml` 折叠关联，不另建子目录。

## 其余详细细节件

- 推荐用 `WeakReferenceMessenger` 单向消息做跨组件（VM↔Page、跨窗口/控件）能力调用与状态广播，判据与纪律见 `docs/dev/vm-to-page.md`。

- i18n (见 `MemeManager/Strings/README.zh-CN.md`（中文）/ `MemeManager/Strings/README.md`（English）)

- XAML 绑定（详见 `docs/dev/xaml-binding.md`）

- RelayCommand（详见 `docs/dev/relay-command.md`）

- VM → Page（详见 `docs/dev/vm-to-page.md`）

- 项级操作与 UI 生命周期（详见 `docs/dev/item-vm-and-lifecycle.md`）

- 依赖注入（详见 `docs/dev/di.md`）

- 重型 UI（详见 `docs/dev/heavy-ui.md`）

- 弹窗焦点与键盘交互（详见 `docs/dev/dialog-focus.md`）

- 单元测试：默认测试与 OCR 等可选测试的划分、命令与触发时机（详见 `docs/dev/testing.md`）
