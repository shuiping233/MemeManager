using System.Text.Json;
using System.Text.Json.Nodes;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public sealed class ConfigMigrationTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _configPath;

    public ConfigMigrationTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "MemeManager_ConfigMigration_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootDir);
        _configPath = Path.Combine(_rootDir, "config.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("\"Never\"", false, false)]
    [InlineData("\"SingleOnly\"", true, false)]
    [InlineData("\"SingleAndBatch\"", true, true)]
    [InlineData("0", false, false)]
    [InlineData("1", true, false)]
    [InlineData("2", true, true)]
    public void LoadConfig_V0WithImportRenamePromptMode_MigratesToV1AndPersists(
        string rawModeValue, bool expectedSingle, bool expectedBatch)
    {
        var v0Json = $$"""
            {
                "Theme": "Dark",
                "StoragePath": "D:\\Memes",
                "ImportRenamePromptMode": {{rawModeValue}}
            }
            """;
        File.WriteAllText(_configPath, v0Json);

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.Migrated, service.LastLoadReport.Status);
        Assert.Equal(0, service.LastLoadReport.SourceVersion);
        Assert.Equal(AppConfig.CurrentVersion, service.LastLoadReport.TargetVersion);
        Assert.False(service.LastLoadReport.RequiresUserAttention);
        Assert.Equal(AppConfig.CurrentVersion, service.Config.Version);
        Assert.Equal(ThemeMode.Dark, service.Config.Theme);
        Assert.Equal("D:\\Memes", service.Config.StoragePath);
        Assert.Equal(expectedSingle, service.Config.PromptRenameOnSingleImport);
        Assert.Equal(expectedBatch, service.Config.PromptBatchDialogOnMultiImport);

        var persisted = JsonNode.Parse(File.ReadAllText(_configPath))!.AsObject();
        Assert.Equal(AppConfig.CurrentVersion, persisted["Version"]!.GetValue<int>());
        Assert.False(persisted.ContainsKey("ImportRenamePromptMode"));
        Assert.Equal(expectedSingle, persisted["PromptRenameOnSingleImport"]!.GetValue<bool>());
        Assert.Equal(expectedBatch, persisted["PromptBatchDialogOnMultiImport"]!.GetValue<bool>());
    }

    [Fact]
    public void LoadConfig_V0WithoutLegacyPromptKey_MigratesWithDefaultBooleans()
    {
        File.WriteAllText(_configPath, """{ "EcoMode": false }""");

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.Migrated, service.LastLoadReport.Status);
        Assert.False(service.Config.EcoMode);
        Assert.False(service.Config.PromptRenameOnSingleImport);
        Assert.True(service.Config.PromptBatchDialogOnMultiImport);
    }

    [Fact]
    public void LoadConfig_V0WithInvalidPromptMode_DropsFieldAndRecordsWarning()
    {
        File.WriteAllText(_configPath, """
            {
                "WindowWidth": 1200,
                "ImportRenamePromptMode": "UnknownMode"
            }
            """);

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.Migrated, service.LastLoadReport.Status);
        Assert.True(service.LastLoadReport.RequiresUserAttention);
        var warning = Assert.Single(service.LastLoadReport.Warnings);
        Assert.Equal(ConfigLoadWarningCode.FieldConversionFailed, warning.Code);
        Assert.Equal("ImportRenamePromptMode", warning.FieldKey);
        Assert.Equal(1200, service.Config.WindowWidth);
        Assert.False(service.Config.PromptRenameOnSingleImport);
        Assert.True(service.Config.PromptBatchDialogOnMultiImport);
    }

    [Theory]
    [InlineData("{ not valid json")]
    [InlineData("[1, 2, 3]")]
    public void LoadConfig_CorruptedJson_BackupsOriginalAndResetsToDefault(string badContent)
    {
        File.WriteAllText(_configPath, badContent);

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.ResetCorrupted, service.LastLoadReport.Status);
        Assert.True(service.LastLoadReport.RequiresUserAttention);
        Assert.NotNull(service.LastLoadReport.BackupPath);
        Assert.True(File.Exists(service.LastLoadReport.BackupPath));
        Assert.Equal(badContent, File.ReadAllText(service.LastLoadReport.BackupPath!));
        Assert.Equal(AppConfig.CurrentVersion, service.Config.Version);
    }

    [Theory]
    [InlineData("""{ "Version": 999, "Theme": "Light" }""")]
    [InlineData("""{ "Version": -1 }""")]
    [InlineData("""{ "Version": "v1" }""")]
    public void LoadConfig_UnsupportedVersion_BackupsOriginalAndResetsToDefault(string json)
    {
        File.WriteAllText(_configPath, json);

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.ResetUnsupportedVersion, service.LastLoadReport.Status);
        Assert.True(service.LastLoadReport.RequiresUserAttention);
        Assert.NotNull(service.LastLoadReport.BackupPath);
        Assert.True(File.Exists(service.LastLoadReport.BackupPath));
        Assert.Equal(AppConfig.CurrentVersion, service.Config.Version);
    }

    [Fact]
    public void LoadConfig_CurrentVersion_LoadsDirectlyWithoutMigration()
    {
        var original = new AppConfig
        {
            StoragePath = _rootDir,
            PromptRenameOnSingleImport = false,
            PromptBatchDialogOnMultiImport = true
        };
        File.WriteAllText(_configPath, JsonSerializer.Serialize(original, AppConstants.JsonOptions));

        var service = new ConfigService(_configPath);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.Loaded, service.LastLoadReport.Status);
        Assert.Equal(AppConfig.CurrentVersion, service.LastLoadReport.SourceVersion);
        Assert.False(service.LastLoadReport.RequiresUserAttention);
        Assert.False(service.Config.PromptRenameOnSingleImport);
        Assert.True(service.Config.PromptBatchDialogOnMultiImport);
    }

    [Fact]
    public void ConfigMigrator_MissingChainStep_BackupsAndResets()
    {
        var incompleteMigrator = new ConfigMigrator([]);
        File.WriteAllText(_configPath, """{ "Theme": "Dark" }""");

        var service = new ConfigService(_configPath, incompleteMigrator);
        service.LoadConfig();

        Assert.Equal(ConfigLoadStatus.ResetUnsupportedVersion, service.LastLoadReport.Status);
        Assert.NotNull(service.LastLoadReport.BackupPath);
    }
}
