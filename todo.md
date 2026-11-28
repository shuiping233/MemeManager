# MemeManager 架构与待办

## 当前项目结构

```
MemeManager.Core/                        ← 纯核心类库（net10.0-windows，无 WinUI / WinRT 依赖）
├── Models/                              ← MemeModel / MemeDataCache / SearchModels / CategoryMetadata / CategoryOrderMetadata / CategoryKind / AppConfig / BatchTypes / ClipboardContentKind / UIMessage
├── Services/                            ← 业务服务（无 UI 依赖，通过接口/回调解耦弹窗）
│   ├── ConfigService.cs                 ← 配置持久化（与 MemeDataEngine 解耦）
│   ├── SearchService.cs                 ← 按分类 + 关键词查询
│   ├── ImportExportService.cs           ← 导入/导出/粘贴导入 + 写锁守卫（IImportExportUi）
│   ├── MemeOperationService.cs          ← 删除/移动/冲突守卫（IMemeOperationUi）
│   ├── CategoryService.cs               ← 分类增删改 + 计数计算
│   └── UpdateService.cs / Clients       ← GitHub / CNB Release 更新检查
└── Infrastructure/                      ← 数据层与纯核心基础设施
    ├── MemeDataEngine.cs                ← 数据访问层（Repository/DAO，单例）
    ├── FileWatcher.cs / SearchMatcher.cs / SafePath.cs / FileNameValidator.cs / VersionString.cs
    ├── DragOutShadow.cs / Debounce.cs / MemoryDiagnostics.cs
    ├── BackgroundMemoryReclaimer.cs / ScrollIdleReclaimer.cs
    └── AppConstants.cs / CoreLocalization.cs / Logger.cs / EcoQos.cs / HotKey.cs / StartupManager.cs / NativeMethods.cs / Utils.cs

MemeManager/                             ← WinUI 3 应用壳（Views / ViewModels / 系统适配）
├── App.xaml / .cs                       ← 入口；DI 容器（App.GetService<T>()）、主题与托盘接入
├── Views/                               ← XAML + code-behind + UI 辅助（平铺，无子目录）
│   ├── MainWindow.xaml / .cs            ← 窗口壳；标题栏、模式切换、键盘/拖入转发、隐藏/退出生命周期
│   ├── MainPage.xaml / .cs              ← 完整模式页面（初始化与刷新）
│   ├── MainPage.Categories.cs           ← 分类栏、分类搜索与分类拖拽
│   ├── MainPage.Grid.cs                 ← 表情网格容器生命周期、选择与快捷键
│   ├── MainPage.DragAndDrop.cs          ← 表情拖入/拖出/重排
│   ├── MainPage.Preview.cs              ← 悬停预览浮窗
│   ├── MainPage.BatchAndContextMenu.cs  ← 批量操作、右键菜单与信息栏
│   ├── MiniPage.xaml / .cs              ← Mini 模式页面（分类 ComboBox + Picker 浮窗）
│   ├── SettingsPage.xaml / .cs          ← 设置页（DI 单例，作为设置浮窗内容；整棵树常驻，无 x:Load）
│   ├── AboutPage.cs                     ← 关于页（代码构建）
│   ├── ThumbnailImageHelper.cs          ← 虚拟化容器缩略图加载/释放（Mini 与 Main 共用）
│   ├── PopupPlacementHelper.cs          ← 预览浮窗防裁切定位计算
│   ├── TextHighlightHelper.cs           ← 搜索命中区间 TextBlock 高亮渲染（预览与分类栏共用）
│   ├── DialogHelper.cs                  ← 确认/输入/提示弹窗（需 XamlRoot）
│   ├── ImageDragHelper.cs               ← View 层拖拽适配器（static）
│   ├── ImageBatchOperationRunner.cs     ← 批量操作编排（后台化 + 进度条 + 写锁 + UI 收尾）
│   ├── BatchProgressHelper.cs           ← 顶部 InfoBar 进度条封装
│   ├── PickerHelper.cs                  ← 文件/文件夹选择器
│   ├── LocalizedToggleSwitch.xaml / .cs ← 带 i18n 的 ToggleSwitch
│   └── IExternalDropPage / IImageReleasablePage
├── ViewModels/
│   ├── MainViewModel.cs                 ← 主 VM（ObservableObject + RelayCommand，单例；引用 Microsoft.UI.Input）
│   ├── MemeViewModel.cs                 ← 表情项 VM（引用 Microsoft.UI.Xaml.Media / BitmapImage）
│   ├── CategoryViewModel.cs / SettingsViewModel.cs / MiniViewModel.cs
├── Services/
│   └── ClipboardService.cs              ← 复制剪贴板 / 发到外部窗口（依赖 Windows.ApplicationModel.DataTransfer）
└── Infrastructure/
    ├── Localization.cs / LangHelper.cs / TrayIcon.cs

MemeManager.Core.Tests/                  ← 纯核心 xUnit 单测（无 WinUI / WindowsAppRuntime 依赖，224 用例）
MemeManager.Tests/                       ← ViewModel 与纯几何 UI 辅助 xUnit 单测（40 用例）
```

**分层边界**：

- `MemeManager.Core` = 纯核心模型、服务、数据访问与通用基础设施，不引用任何 WinUI / WinRT 类型；`MemeDataCache` 统一托管内存集合、索引与计数不变量。
- `MemeManager/Services/ClipboardService` 与 `MemeManager/Infrastructure/TrayIcon`、`Localization`、`LangHelper` = 依赖 Windows Runtime / WinUI / Win32 托盘的壳层服务。
- `MemeManager/ViewModels` = 视图状态与命令（`RelayCommand`）；其中 `MemeViewModel` 承载 `BitmapImage` 预览源与 `Stretch`，`MainViewModel` 使用 `VirtualKey` 判定按键。
- `MemeManager/Views` = 纯 UI 接线（事件、弹窗、Popup、拖拽视觉、虚拟化容器图片生命周期），通过命令、消息与委托属性与 VM 通信。

---

# 单元测试覆盖现状

> 现状：合计 **264** 用例（[MemeManager.Core.Tests](file:///c:/programing/csharp/MemeManager/MemeManager.Core.Tests) **224** 用例 + [MemeManager.Tests](file:///c:/programing/csharp/MemeManager/MemeManager.Tests) **40** 用例）。
> 已覆盖：`SearchMatcher`、`MemeDataCache`、`MemeDataEngine`（初始化/导入/导出/重排/移动/重命名/删改/切目录）、`MemeOperationService`、`ImportExportService`、`FileWatcher` 匹配规则、`SafePath`、`FileNameValidator`、`MemeModel`、`MemoryDiagnostics`、`BackgroundMemoryReclaimer`、`ScrollIdleReclaimer`、`Debouncer`、`DragOutShadow`、`Utils`（`DirectorySize`、`FilteredReorder`）、`UpdateService`、`VersionString`、`MainViewModel`（分类过滤、删除分类、重命名分类、重命名表情）、`SettingsViewModel` 消息发送、`PopupPlacementHelper`。

## 明确不测

| 模块 | 原因 |
| --- | --- |
| `ClipboardService` / `TrayIcon` / `Views` 页面与拖拽代码 | 剪贴板、托盘、拖拽、XAML——UI/系统级 |
| `NativeMethods` / `HotKey` / `EcoQos` | P/Invoke + 线程/进程 API |
| `StartupManager` | 读写系统注册表（HKCU Run） |
| `Logger` / `Localization` / `LangHelper` / `AppConstants` | 静态配置、本地化资源加载或强耦合系统语言 API |
| `SearchService` / `CategoryService` / `ConfigService` / `MainViewModel` 其余 1~3 行透传命令 / `CategoryViewModel` / `MiniViewModel` / 纯记录枚举 | 薄转发包装或简单配置读写 |

---

# 后续功能规划

- **复杂多选导出子窗口**（分类多选 + 跨分类 meme 批量导出，待评估未开始）：
  - 背景：在主界面联动"分类三态复选框 ↔ 跨分类选中 ↔ 批量操作"会导致状态过度耦合（切虚拟分类「全部表情」时语义难处理）。
  - 方案：新增独立子窗口承载复杂多选导出，子窗口内多选分类 → 预览/勾选 meme → 导出，状态完全隔离，不污染主界面多选态与 `CurrentCategory`。
  - 待定：入口位置、分类多选交互、预览是否支持二次勾选、导出参数、虚拟分类排除规则。
