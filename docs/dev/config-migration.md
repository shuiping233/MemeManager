# 配置文件版本控制与链式增量迁移设计

## 1. 设计目标

1. **单一最新强类型模型**：整个工程只维护一份最新的 `AppConfig`（位于 `MemeManager.Core/Models/AppConfig.cs`），不再为历史版本复制多份全量结构体，也不在 `AppConfig` 中长期堆积废弃字段。
2. **链式增量升级**：任何旧版本配置文件都能从自身版本号一路按相邻步骤迁移到 `AppConfig.CurrentVersion`。
3. **非破坏性容错**：单个字段转换失败不阻断启动；文件损坏或遇到未知高版本时，先备份原文件再回退默认配置，并在主窗口就绪后弹窗告知用户。

---

## 2. 版本号判断与加载流程

相关实现位于：
- `MemeManager.Core/Models/AppConfig.cs`（`CurrentVersion`、`Version`）
- `MemeManager.Core/Services/ConfigMigration.cs`（`ConfigMigrator`、`IConfigMigration`、`ConfigMigrationAttribute`、`ConfigLoadReport`）
- `MemeManager.Core/Services/ConfigService.cs`（`LoadConfig()`、`LastLoadReport`）

### 2.1 版本识别规则

读取 `config.json` 时，**先用 `JsonNode.Parse` 解析为 `JsonObject`**，而不是直接反序列化为 `AppConfig`：

| 情况 | 判定结果 | 后续动作 |
| :--- | :--- | :--- |
| 文件不存在或内容为空 | `CreatedDefault` | 使用 `new AppConfig()` 初始化 |
| JSON 语法损坏或根节点不是 JSON 对象 | `ResetCorrupted` | 备份原文件为 `config.backup.<时间戳>.json`，重置为默认配置并写回 |
| 无 `Version` 字段（或为 `null`） | 视为 `v0` | 从 `v0` 开始执行链式迁移 |
| `Version` 非整数、`< 0` 或 `> AppConfig.CurrentVersion` | `ResetUnsupportedVersion` | 备份原文件并重置为默认配置 |
| `0 <= Version < AppConfig.CurrentVersion` | `Migrated` | 按 `v -> v+1` 逐跳执行迁移器，写回最新 JSON |
| `Version == AppConfig.CurrentVersion` | `Loaded` | 直接反序列化为 `AppConfig` |

### 2.2 为什么用 `JsonObject` 链式增量修改？

在 `JsonObject` 树上操作时，**所有未发生结构变化的字段都会原封不动地透传到最后一步**。每个迁移器只需要处理发生改名、拆分、合并或类型变更的那几个键，并在完成后删除废弃键、推进 `Version`。

### 2.3 异常与部分字段丢弃策略

- **单字段转换失败**：迁移器在 `Apply(JsonObject root, IList<ConfigLoadWarning> warnings)` 中向 `warnings` 追加一条 `ConfigLoadWarning(ConfigLoadWarningCode.FieldConversionFailed, fieldKey, detail)`，同时移除该失效旧键，使后续反序列化 `AppConfig` 时该字段自动使用 C# 默认值，其余配置保持完好。
- **UI 启动提示**：`MemeManager.Core` 不直接弹 UI；`MainWindow_Loaded`（仅 `Full` 模式、`RootFrame.XamlRoot` 就绪后）检查 `ConfigService.LastLoadReport.RequiresUserAttention`，必要时调用 `DialogHelper.ShowConfigLoadReportAsync(...)` 弹窗提示用户。无损迁移（`Migrated` 且 `Warnings.Count == 0`）静默完成，不打扰用户。

---

## 3. 如何新增一个配置版本（例如 `v1 -> v2`）

按以下 4 步即可完成新版本接入：

1. **更新 `AppConfig`（`MemeManager.Core/Models/AppConfig.cs`）**
   - 将 `AppConfig.CurrentVersion` 递增（例如 `1 -> 2`）。
   - 直接修改 `AppConfig` 上的属性（新增/重命名/删除旧属性）。

2. **编写单步迁移器（`MemeManager.Core/Services/ConfigMigration.cs`）**
   - 新建一个实现 `IConfigMigration` 的类（如 `ConfigMigrationV1ToV2`），并在类上标注特性 `[ConfigMigration(1, 2)]`：
     ```csharp
     [ConfigMigration(1, 2)]
     internal sealed class ConfigMigrationV1ToV2 : IConfigMigration
     {
         public void Apply(JsonObject root, IList<ConfigLoadWarning> warnings)
         {
             // 1. 用 root.TryGetPropertyValue(...) 读取旧键（旧键可能不存在，不存在时直接 return）
             // 2. 计算并写入新键到 root[...]
             // 3. 若旧值非法，往 warnings 添加 ConfigLoadWarning，不要抛异常阻断启动
             // 4. 调用 root.Remove("OldKey") 清理废弃键
         }
     }
     ```
   - 不需要在 `Apply` 里手动写 `root["Version"] = 2`，`ConfigMigrator` 会在每一步完成后自动更新 `Version`。

3. **注册迁移器（`MemeManager.Core/Services/ConfigMigration.cs`）**
   - 将新迁移器实例加入 `ConfigMigrator.Default` 的构造列表中：
     ```csharp
     public static ConfigMigrator Default { get; } = new(
     [
         new ConfigMigrationV0ToV1(),
         new ConfigMigrationV1ToV2()
     ]);
     ```
   - `ConfigMigrator` 构造时会校验 `[ConfigMigration(from, to)]` 特性存在性、`ToVersion > FromVersion` 以及起始版本不重复。

4. **补充单元测试（`MemeManager.Core.Tests/ConfigMigrationTests.cs`）**
   - 至少覆盖：`v1 -> v2` 正常迁移、`v0 -> v1 -> v2` 跨版本连续迁移、旧键缺失、旧值非法告警。

### 注意事项

- **不要跳过中间版本**：`CurrentVersion` 从 `N` 升到 `N+1` 时，必须同步提供并注册 `FromVersion = N, ToVersion = N+1` 的迁移器；否则遇到旧配置会触发断链保护（`ResetUnsupportedVersion`）。
- **迁移器只碰变更字段**：不要在迁移器里假设所有配置键都存在；老配置可能省略过默认值字段，`TryGetPropertyValue` 读不到时应安全跳过。
- **枚举兼容**：`AppConstants.JsonOptions` 启用了 `JsonStringEnumConverter`，但手改文件或更早配置可能是数字，解析旧枚举字段时建议同时兼容整数与字符串。
