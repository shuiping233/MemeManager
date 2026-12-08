using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using MemeManager.Models;

namespace MemeManager.Services;

/// <summary>
/// 配置文件加载与迁移结果状态。
/// </summary>
public enum ConfigLoadStatus
{
    CreatedDefault,
    Loaded,
    Migrated,
    ResetCorrupted,
    ResetUnsupportedVersion
}

/// <summary>
/// 配置迁移过程中可恢复的非致命告警类型。
/// </summary>
public enum ConfigLoadWarningCode
{
    FieldConversionFailed
}

/// <summary>
/// 单条配置字段迁移告警（用于 UI 层本地化展示，不阻断应用启动）。
/// </summary>
public sealed record ConfigLoadWarning(ConfigLoadWarningCode Code, string FieldKey, string? Detail = null);

/// <summary>
/// 配置加载与版本迁移报告，供主窗口在 UI 就绪后决定是否提示用户。
/// </summary>
public sealed record ConfigLoadReport(
    ConfigLoadStatus Status,
    int? SourceVersion,
    int TargetVersion,
    string? BackupPath = null,
    string? ErrorMessage = null,
    IReadOnlyList<ConfigLoadWarning>? Warnings = null)
{
    public IReadOnlyList<ConfigLoadWarning> Warnings { get; } = Warnings ?? [];

    public bool RequiresUserAttention =>
        Status is ConfigLoadStatus.ResetCorrupted or ConfigLoadStatus.ResetUnsupportedVersion
        || Warnings.Count > 0;
}

/// <summary>
/// 声明配置迁移器负责的相邻版本跨度，供注册与校验使用。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ConfigMigrationAttribute(int fromVersion, int toVersion) : Attribute
{
    public int FromVersion { get; } = fromVersion;
    public int ToVersion { get; } = toVersion;
}

/// <summary>
/// 单步增量配置迁移契约：在 JsonObject 上仅修改变更字段，未变更字段透传保留。
/// </summary>
public interface IConfigMigration
{
    /// <summary>
    /// 将单步源版本的配置 JSON 树原地升级到目标版本。
    /// </summary>
    void Apply(JsonObject root, IList<ConfigLoadWarning> warnings);
}

/// <summary>
/// v0（无 Version 字段）-> v1：将 ImportRenamePromptMode 拆分为单图/多图两个独立开关。
/// </summary>
[ConfigMigration(0, 1)]
internal sealed class ConfigMigrationV0ToV1 : IConfigMigration
{
    private const string LegacyPromptModeKey = "ImportRenamePromptMode";

    public void Apply(JsonObject root, IList<ConfigLoadWarning> warnings)
    {
        if (!root.TryGetPropertyValue(LegacyPromptModeKey, out var modeNode) || modeNode is null)
            return;

        if (TryParsePromptMode(modeNode, out var single, out var batch))
        {
            root[nameof(AppConfig.PromptRenameOnSingleImport)] = single;
            root[nameof(AppConfig.PromptBatchDialogOnMultiImport)] = batch;
        }
        else
        {
            warnings.Add(new ConfigLoadWarning(
                ConfigLoadWarningCode.FieldConversionFailed,
                LegacyPromptModeKey,
                modeNode.ToJsonString()));
        }

        root.Remove(LegacyPromptModeKey);
    }

    private static bool TryParsePromptMode(JsonNode node, out bool single, out bool batch)
    {
        single = true;
        batch = true;

        if (node is not JsonValue value)
            return false;

        if (value.TryGetValue<int>(out var intVal))
        {
            switch (intVal)
            {
                case 0: // Never
                    single = false;
                    batch = false;
                    return true;
                case 1: // SingleOnly
                    single = true;
                    batch = false;
                    return true;
                case 2: // SingleAndBatch
                    single = true;
                    batch = true;
                    return true;
                default:
                    return false;
            }
        }

        if (value.TryGetValue<string>(out var strVal) && !string.IsNullOrWhiteSpace(strVal))
        {
            switch (strVal.Trim().ToLowerInvariant())
            {
                case "never":
                    single = false;
                    batch = false;
                    return true;
                case "singleonly":
                    single = true;
                    batch = false;
                    return true;
                case "singleandbatch":
                    single = true;
                    batch = true;
                    return true;
                default:
                    return false;
            }
        }

        return false;
    }
}

/// <summary>
/// 配置版本识别与链式增量迁移引擎：先解析为 JsonObject 按版本逐步修改，最后统一反序列化为 AppConfig。
/// </summary>
public sealed class ConfigMigrator
{
    private readonly Dictionary<int, (int ToVersion, IConfigMigration Migration)> _migrations;

    public static ConfigMigrator Default { get; } = new(
    [
        new ConfigMigrationV0ToV1()
    ]);

    public ConfigMigrator(IEnumerable<IConfigMigration> migrations)
    {
        _migrations = new Dictionary<int, (int ToVersion, IConfigMigration Migration)>();
        foreach (var migration in migrations)
        {
            var attr = migration.GetType().GetCustomAttribute<ConfigMigrationAttribute>()
                ?? throw new InvalidOperationException(
                    $"迁移器 {migration.GetType().Name} 缺少 [ConfigMigration(from, to)] 特性。");

            if (attr.ToVersion <= attr.FromVersion)
                throw new InvalidOperationException(
                    $"迁移器 {migration.GetType().Name} 的目标版本 ({attr.ToVersion}) 必须大于源版本 ({attr.FromVersion})。");

            if (!_migrations.TryAdd(attr.FromVersion, (attr.ToVersion, migration)))
                throw new InvalidOperationException(
                    $"重复注册了起始版本为 v{attr.FromVersion} 的配置迁移器。");
        }
    }

    /// <summary>
    /// 解析配置 JSON，按版本号链式执行增量迁移并反序列化为最新 AppConfig；
    /// 遇到损坏 JSON、未知高版本或断链时调用备份回调并回退到默认配置。
    /// </summary>
    public (AppConfig Config, ConfigLoadReport Report) MigrateAndDeserialize(
        string json,
        JsonSerializerOptions options,
        Func<string?> backupOriginalFile)
    {
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject;
        }
        catch (Exception ex)
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetCorrupted,
                SourceVersion: null,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: ex.Message));
        }

        if (root is null)
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetCorrupted,
                SourceVersion: null,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: "Config root is not a JSON object."));
        }

        if (!TryReadVersion(root, out var sourceVersion))
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetUnsupportedVersion,
                SourceVersion: null,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: "Invalid Version field."));
        }

        if (sourceVersion < 0 || sourceVersion > AppConfig.CurrentVersion)
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetUnsupportedVersion,
                SourceVersion: sourceVersion,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: $"Unsupported config version v{sourceVersion}."));
        }

        var warnings = new List<ConfigLoadWarning>();
        var currentVersion = sourceVersion;
        while (currentVersion < AppConfig.CurrentVersion)
        {
            if (!_migrations.TryGetValue(currentVersion, out var step))
            {
                var backup = backupOriginalFile();
                return (new AppConfig(), new ConfigLoadReport(
                    ConfigLoadStatus.ResetUnsupportedVersion,
                    SourceVersion: sourceVersion,
                    TargetVersion: AppConfig.CurrentVersion,
                    BackupPath: backup,
                    ErrorMessage: $"Missing migration step from v{currentVersion}.",
                    Warnings: warnings));
            }

            step.Migration.Apply(root, warnings);
            currentVersion = step.ToVersion;
            root[nameof(AppConfig.Version)] = currentVersion;
        }

        AppConfig? config;
        try
        {
            config = root.Deserialize<AppConfig>(options);
        }
        catch (Exception ex)
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetCorrupted,
                SourceVersion: sourceVersion,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: ex.Message,
                Warnings: warnings));
        }

        if (config is null)
        {
            var backup = backupOriginalFile();
            return (new AppConfig(), new ConfigLoadReport(
                ConfigLoadStatus.ResetCorrupted,
                SourceVersion: sourceVersion,
                TargetVersion: AppConfig.CurrentVersion,
                BackupPath: backup,
                ErrorMessage: "Deserialized config is null.",
                Warnings: warnings));
        }

        config.Version = AppConfig.CurrentVersion;
        var status = sourceVersion < AppConfig.CurrentVersion
            ? ConfigLoadStatus.Migrated
            : ConfigLoadStatus.Loaded;

        return (config, new ConfigLoadReport(
            status,
            SourceVersion: sourceVersion,
            TargetVersion: AppConfig.CurrentVersion,
            Warnings: warnings));
    }

    private static bool TryReadVersion(JsonObject root, out int version)
    {
        if (!root.TryGetPropertyValue(nameof(AppConfig.Version), out var versionNode) || versionNode is null)
        {
            version = 0;
            return true;
        }

        if (versionNode is JsonValue jsonValue && jsonValue.TryGetValue<int>(out var parsed))
        {
            version = parsed;
            return true;
        }

        version = 0;
        return false;
    }
}
