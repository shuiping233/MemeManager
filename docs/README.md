# 文档目录

`docs` 下有两类文档，面向的读者不同：

- `dev/`：面向仓库维护者和贡献者的开发文档，记录架构约定、WinUI 生命周期、绑定/依赖注入规范等。不参与文档站构建。
- `wiki/`：面向用户的公开文档站源码，基于 Rspress，中英文双语。构建后部署到 <https://mmm.hxshy233.download/>。

## 开发文档（dev）

修改代码或排查 WinUI / MVVM 相关问题时按需查阅：

| 文档 | 内容 |
| --- | --- |
| [di.md](dev/di.md) | 依赖注入（DI）约定 |
| [formater.md](dev/formater.md) | Curb / dotnet format 与构建期格式化 |
| [heavy-ui.md](dev/heavy-ui.md) | 频繁开关的重型 UI 如何卸载与复用 |
| [item-vm-and-lifecycle.md](dev/item-vm-and-lifecycle.md) | 项级 ViewModel 与 UI 生命周期 |
| [preview-fade-storyboard.md](dev/preview-fade-storyboard.md) | 预览浮层淡入淡出 Storyboard |
| [relay-command.md](dev/relay-command.md) | RelayCommand 使用约定 |
| [reporting.md](dev/reporting.md) | 汇报纪律与单元测试 |
| [version_history.md](dev/version_history.md) | 版本演进总结 |
| [vm-to-page.md](dev/vm-to-page.md) | VM → Page 的消息/事件约定 |
| [xaml-binding.md](dev/xaml-binding.md) | XAML 绑定规范（x:Bind 优先） |

代码风格、构建和测试的总入口见仓库根目录的 [AGENTS.md](../AGENTS.md)。

## 用户文档站（wiki）

- 线上地址：<https://mmm.hxshy233.download/>
- 维护说明：[wiki/README.md](wiki/README.md)
- 构建输出：`docs/wiki/dist`
- 部署：推送到 `main` 且改动 `docs/wiki/**` 时，由 `.github/workflows/deploy-docs.yml` 构建并触发部署 webhook。

本地开发推荐使用 [Vite+](https://viteplus.dev/)（`vp`），CI 也使用 `vp`：

```bash
cd docs/wiki
vp i        # 等同 vp install
vp run dev
```

没有安装 Vite+ 时，可用 pnpm 等价命令：

```bash
cd docs/wiki
pnpm install
pnpm dev
```

常用命令对照：`vp i` / `pnpm install`、`vp run dev` / `pnpm dev`、`vp run build` / `pnpm build`、`vp run preview` / `pnpm preview`。

wiki 使用仓库根目录 `image` 中的截图，通过 `docs/wiki/docs/public/images` 这个 git symlink 暴露为 `/images/<文件名>`。
