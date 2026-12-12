# 单元测试：默认测试与可选测试

## 测试项目

- `MemeManager.Core.Tests`：纯核心逻辑，不依赖 WinUI。
- `MemeManager.Tests`：ViewModel / WinUI 相关测试。
- 两者都是 xUnit v3（`xunit.v3` 4.0.4）+ Microsoft.Testing.Platform。仓库根 `global.json` 已指定：

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

不要给测试项目重新添加 `Microsoft.NET.Test.Sdk` 或 `xunit.runner.visualstudio`。它们会让项目被识别为 VSTest，与 `global.json` 的 MTP 配置冲突，`dotnet test` 会报“所有项目都必须使用该测试运行器”。

## 默认测试（日常与 CI）

所有普通的 `[Fact]` / `[Theory]`。CI（`.github/workflows/test.yml`）只跑这些。

```powershell
dotnet test --project MemeManager.Core.Tests/MemeManager.Core.Tests.csproj -p:Platform=x64 --nologo
dotnet test --project MemeManager.Tests/MemeManager.Tests.csproj -p:Platform=x64 --nologo
```

只改 Core 时跑第一条；只改 WinUI / ViewModel 时跑第二条。提交前至少保证对应项目全绿。

## 可选测试（Explicit）

耗时、依赖真实模型、性能或内存基准等测试，标记为：

```csharp
[Fact(Explicit = true)]
[Trait("Category", "OcrIntegration")]
public async Task Recognize_ChineseText_ReturnsExpectedKeywords()
{
}
```

- 默认 `dotnet test` 不会执行这些用例，只显示为 skipped / not run；CI 也不跑。
- 当前约定的 Category：
  - `OcrIntegration`：真实加载模型并推理的能力回归。
  - `OcrBenchmark`：加载耗时、预热后 ×N 吞吐、内存占用与卸载回收；只打印指标，不写脆弱的毫秒阈值。
- 新增可选测试时必须同时设置 `Explicit = true` 与 `Category`，并在下表补充“何时跑”。

### 运行命令

运行某一类可选测试：

```powershell
dotnet test --project MemeManager.Core.Tests/MemeManager.Core.Tests.csproj -p:Platform=x64 --nologo -- --explicit only --filter-trait "Category=OcrIntegration"
```

- `--explicit on`：普通测试和显式测试都跑。
- `--explicit only`：只跑显式测试。
- `--filter-trait` 是 MTP 的参数语法；老式的 `-trait` 只在直接运行测试 exe 的原生 runner 下有效。

基准测试建议直接运行测试 exe，便于查看 `ITestOutputHelper` 的输出：

```powershell
dotnet build MemeManager.Core.Tests/MemeManager.Core.Tests.csproj -c Release -p:Platform=x64
.\MemeManager.Core.Tests\bin\x64\Release\net10.0-windows\MemeManager.Core.Tests.exe -explicit only -trait "Category=OcrBenchmark" -showLiveOutput
```

注意两套参数写法：`dotnet test` 后面跟 MTP 参数用双横线（`--explicit` / `--filter-trait`）；直接运行测试 exe 时用 xUnit 原生 runner 的单横线（`-explicit` / `-trait`）。

### OCR 测试图片

- 位置：`MemeManager.Core.Tests/TestData/Ocr/`，构建时复制到输出目录的 `TestData/Ocr/`。
- 生成脚本：`scripts/ocr-testdata/render.ps1`。它用 HTML+SVG 排版，通过无头 Edge/Chrome 截图，再自动保留 PNG / JPEG 中体积更小的一个。
- 重新生成：`pwsh scripts/ocr-testdata/render.ps1`。生成后的图片直接提交，测试运行时不再依赖浏览器、字体或图像生成库。
- 解码：`TestImageDecoder` 使用 `System.Drawing.Common`（仅测试项目依赖）读取 PNG/JPEG，输出 `Bgr24` 像素。
- 断言分档：
  - 硬断言只覆盖白底黑字、水平单行：`hello world`、`你好世界`、`ABC你好123`。
  - 环形、U 形、15°/30°/45° 斜排、90°/180°/270° 旋转、深色、低对比、噪点、极小图、超宽/超高图、空白图只断言 `Status != Failed`，识别文本仅打印，不因内容不匹配而失败。

### 什么时候追加跑

| 改动范围 | 需要追加 |
| --- | --- |
| OCR 服务、像素解码、标题归一化 | `Category=OcrIntegration` |
| OCR 测试图片或生成脚本 | `Category=OcrIntegration` |
| 升级 `Sdcb.SimdPaddleOCR` 或模型包 | `OcrIntegration` + `OcrBenchmark`，记录升级前后数据 |
| 内存回收、模型卸载相关逻辑 | `OcrBenchmark` |
| 其它新增的可选测试 | 按该测试的 Category |

原则：可选测试不进入日常 `dotnet test` 和 CI；只有改到对应模块时才显式跑。

## 约定

- 可选测试不要被默认测试间接触发（例如通过公共 helper 加载模型），否则默认单测会变慢。
- 性能测试只打印数据，不做严格的毫秒断言；内存只验证“卸载后明显回落、无持续增长”。
- OCR 结果断言用关键词或子串，不做逐字全等，避免模型小版本更新导致误报。
- 所有接受 `CancellationToken` 的调用传 `TestContext.Current.CancellationToken`（xUnit1051）。

## CI 与 IDE

- CI 只跑默认测试；目前没有自动运行可选测试的 job。
- MTP 的 Test Explorer 需要 VS 2022 17.14+ 或 VS 2026；当前解决方案使用 VS 18。
