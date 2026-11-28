
## Curb 0.16.1 实测现状

`Curb` 格式化 C# 速度很快，[Directory.Build.props](../Directory.Build.props) 中原本预留了接入配置。

`0.7.3` 到 `0.16.1`（实测验证时最新版）均存在同一个 printer bug：当 **`//` 单行注释紧邻单行 `try { ... } catch { }`** 时，Curb 会漏掉注释后的换行并把 `try` 语句拼到 `//` 注释末尾，导致 token 往返校验失败：

```log
MemeManager\App.xaml.cs: formatting changed token 1335: 'try' became '}'
MemeManager\Services\ClipboardService.cs: formatting changed token 327: 'try' became '}'
```

把单行 `try { ... } catch { }` 改为多行块（或去掉紧邻的 `//` 注释）后即可通过；同时 `0.16.1` 已原生支持 `.editorconfig` 中的 `max_line_length` 折行，并会在 `Release` 构建下默认开启 `Curb_Check=true`。接入 [Directory.Build.props](../Directory.Build.props) 前需先处理上述两处单行 `try` 并确认与 `Release` / WinUI 生成代码兼容，目前暂保持注释禁用。

## dotnet format

运行较慢（全量约 20s），日常不作为默认格式化入口。
