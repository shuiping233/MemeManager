# 从源码构建

## 环境准备

- Windows 10 1809 及以上，或 Windows 11
- Visual Studio，安装 WinUI 3 / Windows App SDK 开发所需的工作负载
- .NET 10 SDK

开发环境搭建可以参考微软官方文档：[WinUI 3 应用开发入门](https://learn.microsoft.com/zh-cn/windows/apps/get-started/start-here?tabs=visual-studio)。

## 编译运行

1. 克隆仓库
2. 使用 Visual Studio 打开根目录的 `MemeManager.sln`
3. 选择启动项目 `MemeManager`，编译并运行

解决方案包含以下项目：

- `MemeManager`：WinUI 3 应用外壳，包含 Views、ViewModels、托盘图标、剪贴板与本地化
- `MemeManager.Core`：纯核心库，包含 Models、Services 和纯逻辑 Infrastructure，不引用 WinUI / WinRT
- `MemeManager.Core.Tests` / `MemeManager.Tests`：xUnit 测试项目

## 运行测试

在 Visual Studio 的测试资源管理器中运行测试，或使用 `dotnet test` 运行对应测试项目。

- 纯核心逻辑测试放在 `MemeManager.Core.Tests`
- 依赖 ViewModel / WinUI 类型的测试放在 `MemeManager.Tests`

## 文档站

文档站位于 `docs/wiki`，基于 Rspress。推荐使用 [Vite+](https://viteplus.dev/)（`vp`），CI 同样使用 `vp`：

```bash
cd docs/wiki
vp i
vp run dev
```

构建静态站点：

```bash
vp run build
```

预览生产构建：

```bash
vp run preview
```

如果本机没有 Vite+，可以使用 pnpm 等价命令：`pnpm install`、`pnpm dev`、`pnpm build`、`pnpm preview`。

输出目录为 `docs/wiki/dist`。

## 国际化

应用语言由 `MemeManager/Strings/` 下的资源文件驱动。新增或维护语言的说明见：

- [Strings/README.zh-CN.md](https://github.com/shuiping233/MemeManager/blob/main/MemeManager/Strings/README.zh-CN.md)
- [Strings/README.md](https://github.com/shuiping233/MemeManager/blob/main/MemeManager/Strings/README.md)

## 仓库

- GitHub：<https://github.com/shuiping233/MemeManager>
- 问题反馈：<https://github.com/shuiping233/MemeManager/issues>
