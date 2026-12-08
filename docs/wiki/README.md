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
- `docs/zh/changelog.md`：构建时由 `docs/zh/changelog` 下的版本源文件自动聚合生成，已加入 `.gitignore`
- `docs/en/changelog.md`：英文站入口，指向中文更新记录
- `changelog/zh/`：每个版本一个 `v*.md` 源文件，带 `date` / `url` frontmatter
- `docs/zh/dev/`：不加入侧边栏的隐藏参考页

## 本地开发

推荐使用 [Vite+](https://viteplus.dev/)（`vp`），CI 同样使用 `vp`：

```bash
cd docs/wiki
vp i        # 等同 vp install
vp run dev
```

`vp run dev` 会启动本地开发服务器。修改 Markdown 或 `rspress.config.ts` 后页面会自动刷新。

构建并预览生产版本：

```bash
vp run build
vp run preview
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

## 更新记录

- `changelog/zh/v*.md`：每个版本一个源文件，frontmatter 中存 `tag` / `date` / `url`，正文保留该版本的更新内容
- `docs/zh/changelog.md`：Rspress 启动时由 `scripts/build-changelog.ts` 读取源文件并聚合成单个页面，已加入 `.gitignore`
- `docs/en/changelog.md`：英文站入口，指向中文更新记录
- `docs/zh/dev/version-history.md`：从 `docs/dev/version_history.md` 复制过来的隐藏页，不加入侧边栏
- 发版时 `release.yml` 的 `sync-changelog` job 会调用 `scripts/sync_wiki_changelog.py` 更新源文件，并主动 dispatch 一次文档部署
- 源文件生成时会截掉 release 正文中 `## 下载选择` 及其后面的内容

本地回填或预览生成结果时，设置 GitHub token 后运行：

```bash
GITHUB_TOKEN=... python scripts/sync_wiki_changelog.py
```

PowerShell：

```powershell
$env:GITHUB_TOKEN="..."; python scripts/sync_wiki_changelog.py
```

## 部署

推送到 `main` 分支且改动 `docs/wiki/**` 时，GitHub Actions 工作流 `.github/workflows/deploy-docs.yml` 会：

1. 安装依赖并执行 `vp run build`
2. 上传 `docs/wiki/dist` 构建产物
3. 触发部署 webhook

部署完成后访问 <https://mmm.hxshy233.download/> 查看。

### EdgeOne 缓存刷新

文档部署完成后，`deploy-docs.yml` 会调用 EdgeOne 的 `CreatePurgeTask` 刷新 `mmm.hxshy233.download` 的节点缓存。需要配置：

- Secrets：`TENCENTCLOUD_SECRET_ID`、`TENCENTCLOUD_SECRET_KEY`
- Variables：`EDGEONE_ZONE_ID`、`EDGEONE_DOMAIN`（例如 `mmm.hxshy233.download`）
- 可选 Variables：`EDGEONE_API_ENDPOINT`（默认 `teo.tencentcloudapi.com`，国际站用 `teo.intl.tencentcloudapi.com`）、`EDGEONE_PURGE_DELAY_SECONDS`（默认 `10`）

未配置 `EDGEONE_ZONE_ID` / `EDGEONE_DOMAIN` 时该步骤会跳过；配置了变量但缺少密钥时也会跳过并输出提示。

更稳的做法是同时在 EdgeOne 把 HTML 的缓存规则设为不缓存或短 TTL，静态资源仍使用长缓存；API 刷缓存作为兜底。
