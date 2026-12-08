using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;

namespace MemeManager.Services;

// 应用配置管理（从 MemeDataEngine 拆出）：持有 AppConfig、负责配置文件的加载/保存与打补丁持久化。
// 与“图片数据/元数据”解耦——本类不碰任何 meme 缓存，仅管应用设置（StoragePath / 主题 / 热键 / 语言等）。
// 数据目录（_baseDir）的解析与元数据重载仍属 MemeDataEngine 职责，不在本类。
public class ConfigService
{
    private readonly string _configPath;
    private readonly ConfigMigrator _migrator;

    public ConfigService() : this(null, null) { }

    internal ConfigService(string? configPath, ConfigMigrator? migrator = null)
    {
        _configPath = string.IsNullOrWhiteSpace(configPath) ? AppConstants.ConfigPath : configPath;
        _migrator = migrator ?? ConfigMigrator.Default;
    }

    private static JsonSerializerOptions JsonOptions => AppConstants.JsonOptions;

    public AppConfig Config { get; set; } = new();

    /// <summary>
    /// 最近一次 LoadConfig() 的加载与版本迁移报告。
    /// </summary>
    public ConfigLoadReport LastLoadReport { get; private set; } =
        new(ConfigLoadStatus.CreatedDefault, null, AppConfig.CurrentVersion);

    // 配置文件固定保存在 %LOCALAPPDATA% 下（与数据目录解耦），否则迁移数据目录后二次启动读不到配置
    private string ConfigDir => Path.GetDirectoryName(_configPath) ?? AppConstants.AppDataDirPath;
    private string ConfigPath => _configPath;

    /// <summary>
    /// 读取并按版本号链式迁移配置文件；若发生迁移则立即将新版本配置写回磁盘。
    /// </summary>
    public void LoadConfig()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);

            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var (cfg, report) = _migrator.MigrateAndDeserialize(json, JsonOptions, BackupConfigFile);
                    Config = cfg;
                    LastLoadReport = report;
                }
                else
                {
                    Config = new AppConfig();
                    LastLoadReport = new ConfigLoadReport(
                        ConfigLoadStatus.CreatedDefault, null, AppConfig.CurrentVersion);
                }
            }
            else
            {
                Config = new AppConfig();
                LastLoadReport = new ConfigLoadReport(
                    ConfigLoadStatus.CreatedDefault, null, AppConfig.CurrentVersion);
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"[Config] 读取配置失败: {ex.Message}");
            var backup = BackupConfigFile();
            Config = new AppConfig();
            LastLoadReport = new ConfigLoadReport(
                ConfigLoadStatus.ResetCorrupted, null, AppConfig.CurrentVersion, backup, ex.Message);
        }

        if (string.IsNullOrWhiteSpace(Config.StoragePath))
            Config.StoragePath = AppConstants.DefaultMemeDataStoragePath();

        Config.OcrPostProcessRules = OcrTextPostProcessor.EnsureDefaultRules(Config.OcrPostProcessRules);

        if (LastLoadReport.Status == ConfigLoadStatus.Migrated)
        {
            Logger.Log($"[Config] 配置已从 v{LastLoadReport.SourceVersion} 迁移至 v{LastLoadReport.TargetVersion}");
            TryWriteConfigSync();
        }
        else if (LastLoadReport.Status is ConfigLoadStatus.ResetCorrupted or ConfigLoadStatus.ResetUnsupportedVersion)
        {
            Logger.Log($"[Config] 配置异常已重置为默认 (status={LastLoadReport.Status}, backup={LastLoadReport.BackupPath})");
            TryWriteConfigSync();
        }

        _lastWrittenConfig = Config with { };
    }

    private string? BackupConfigFile()
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return null;

            var backupPath = Path.Combine(
                ConfigDir,
                $"config.backup.{DateTime.Now:yyyyMMdd_HHmmss_fff}.json");
            File.Copy(ConfigPath, backupPath, overwrite: true);
            return backupPath;
        }
        catch (Exception ex)
        {
            Logger.Log($"[Config] 备份异常配置文件失败: {ex.Message}");
            return null;
        }
    }

    private void TryWriteConfigSync()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            var json = JsonSerializer.Serialize(Config, JsonOptions);
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Config] 同步写回配置失败: {ex.Message}");
        }
    }

    private AppConfig? _lastWrittenConfig;

    public async Task SaveConfigAsync()
    {
        if (_lastWrittenConfig != null && Config == _lastWrittenConfig)
            return;

        try
        {
            Directory.CreateDirectory(ConfigDir);
            var json = JsonSerializer.Serialize(Config, JsonOptions);
            await File.WriteAllTextAsync(ConfigPath, json);
            _lastWrittenConfig = Config with { };
        }
        catch (Exception ex)
        {
            Logger.Log($"[Config] 保存配置失败: {ex.Message}");
        }
    }

    public async Task UpdateConfigAsync(Action<AppConfig> patch)
    {
        patch(Config);
        await SaveConfigAsync();
    }
}
