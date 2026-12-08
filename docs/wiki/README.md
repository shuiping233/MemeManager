# 文档站（wiki）

`docs/wiki` 是 MemeManager 的公开用户文档站源码，基于 [Rspress](https://rspress.dev/) 构建，中英文双语。它只包含使用指南，不包含应用代码或内部开发文档。

- 线上地址：<https://mmm.hxshy233.download/>
- 内部开发文档：见 [../dev](../dev)
- 文档目录说明：见 [../README.md](../README.md)

## 目录

- `docs/zh`：中文文档，默认语言，路由不带语言前缀
- `docs/en`：English 文档，路由以 `/en` 开头
- `docs/public`：静态资源；其中 `images` 是指向仓库根目录 `image` 的 git symlink，文档里使用 `/images/<文件名>` 引用
- `styles/index.css`：站点样式与图片尺寸约束
- `rspress.config.ts`：导航、侧边栏与双语配置

## 本地开发

推荐使用 [Vite+](https://viteplus.dev/)（`vp`），CI 同样使用 `vp`：

```bash
cd docs/wiki
vp i        # 等同 vp install
vp dev
```

`vp dev` 会启动本地开发服务器。修改 Markdown 或 `rspress.config.ts` 后页面会自动刷新。

构建并预览生产版本：

```bash
vp build
vp preview
```

如果本机没有 Vite+，可以用 pnpm 等价命令：

```bash
cd docs/wiki
pnpm install
pnpm dev
pnpm build
pnpm preview
```

构建输出目录为 `docs/wiki/dist`。

## 新增页面

1. 在 `docs/zh/guide` 和 `docs/en/guide` 添加同名 Markdown 文件
2. 在 `rspress.config.ts` 对应语言的 `sidebar` 中登记
3. 图片放到仓库根目录 `image`，文档中用 `/images/<文件名>` 引用

中文页面的内部链接用 `/guide/<页面>`，英文页面用 `/en/guide/<页面>`。

## 部署

推送到 `main` 分支且改动 `docs/wiki/**` 时，GitHub Actions 工作流 `.github/workflows/deploy-docs.yml` 会：

1. 安装依赖并执行 `vp build`（工作流中使用 `vp run build`）
2. 上传 `docs/wiki/dist` 构建产物
3. 触发部署 webhook

部署完成后访问 <https://mmm.hxshy233.download/> 查看。
