using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NextCraftLauncher.Core.Java;
using NextCraftLauncher.Core.Launch;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Mods;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Core.Util;
using NextCraftLauncher.Download;
using NextCraftLauncher.Download.Minecraft;

namespace NextCraftLauncher.ViewModels;

/// <summary>版本设置页图标下拉的一项；<see cref="IconName"/> 为空表示「自动」。</summary>
public sealed record VersionIconOption(string Label, string? IconName)
{
    public bool HasIcon => IconName is not null;
}

public partial class MainViewModel
{
    private bool _loadingVersionSettings;
    private VersionItemViewModel? _versionInputTarget;

    public IReadOnlyList<VersionIconOption> VersionIconOptions { get; } = new VersionIconOption[]
    {
        new("自动", null),
        new("草方块", "grass"),
        new("泥土", "dirt"),
        new("圆石", "cobblestone"),
        new("金块", "gold"),
        new("命令方块", "command_block"),
        new("铁砧", "anvil"),
        new("高炉", "blast_furnace"),
        new("织布机", "loom"),
        new("红石", "redstone"),
        new("土径", "path"),
        new("红石灯（暗）", "lamp_off"),
        new("红石灯（亮）", "lamp_on"),
        new("Fabric", "fabric"),
        new("NeoForge", "neoforge"),
        new("蜜脾", "honeycomb"),
        new("Iris", "iris"),
    };

    [ObservableProperty] private int _selectedVersionIconIndex;

    /// <summary>收起状态下显示当前图标项的内容。</summary>
    public VersionIconOption SelectedVersionIcon =>
        SelectedVersionIconIndex >= 0 && SelectedVersionIconIndex < VersionIconOptions.Count
            ? VersionIconOptions[SelectedVersionIconIndex]
            : VersionIconOptions[0];

    /// <summary>收起状态下显示整合包图标：当前选「自动」且该版本带整合包图标。</summary>
    public bool ShowSelectedPackIcon =>
        SelectedVersionIconIndex == 0 && VersionSettingsVersion?.HasPackIcon == true;

    /// <summary>收起状态下显示方块 / 加载器图标。</summary>
    public bool ShowSelectedBlockIcon => !ShowSelectedPackIcon && SelectedVersionIcon.HasIcon;

    /// <summary>该版本游戏目录里的 Mod（mods 下的 jar）。</summary>
    public RangeObservableCollection<VersionContentItemViewModel> VersionMods { get; } = new();

    /// <summary>该版本游戏目录里的材质包（resourcepacks 下的 zip 与文件夹）。</summary>
    public RangeObservableCollection<VersionContentItemViewModel> VersionResourcePacks { get; } = new();

    /// <summary>该版本游戏目录里的光影包（shaderpacks 下的 zip 与文件夹）。</summary>
    public RangeObservableCollection<VersionContentItemViewModel> VersionShaders { get; } = new();

    public bool HasVersionMods => VersionMods.Count > 0;

    public bool HasVersionResourcePacks => VersionResourcePacks.Count > 0;

    public bool HasVersionShaders => VersionShaders.Count > 0;

    [ObservableProperty] private string _versionModsCountText = string.Empty;
    [ObservableProperty] private string _versionResourcePacksCountText = string.Empty;
    [ObservableProperty] private string _versionShadersCountText = string.Empty;

    [ObservableProperty] private bool _isVersionInputDialogOpen;

    [ObservableProperty] private string _versionInputTitle = string.Empty;

    [ObservableProperty] private string _versionInputValue = string.Empty;

    [ObservableProperty] private string? _versionInputError;

    public bool HasVersionInputError => !string.IsNullOrEmpty(VersionInputError);

    /// <summary>导出启动脚本时选择保存路径（建议文件名，默认目录）→ 完整路径。</summary>
    public Func<string, string, Task<string?>>? LaunchScriptSavePicker { get; set; }

    partial void OnSelectedVersionIconIndexChanged(int value)
    {
        ApplyVersionIcon(value);
        OnPropertyChanged(nameof(SelectedVersionIcon));
        OnPropertyChanged(nameof(ShowSelectedPackIcon));
        OnPropertyChanged(nameof(ShowSelectedBlockIcon));
    }

    partial void OnVersionInputErrorChanged(string? value)
        => OnPropertyChanged(nameof(HasVersionInputError));

    private static string? VersionKey(VersionItemViewModel version)
        => AppSettings.NormalizePath(version.DirectoryPath);

    /// <summary>打开设置页时，把该版本当前的图标填进界面。</summary>
    private void LoadVersionSettingsState(VersionItemViewModel version)
    {
        var key = VersionKey(version);

        _loadingVersionSettings = true;
        try
        {
            var icon = key is not null && _settings.VersionIcons.TryGetValue(key, out var value) ? value : null;
            SelectedVersionIconIndex = Math.Max(0, IndexOfIcon(icon));
        }
        finally
        {
            _loadingVersionSettings = false;
        }

        _ = LoadVersionContentAsync(version);
    }

    /// <summary>读取该版本的 mods / resourcepacks / shaderpacks 目录；路径解析与文件扫描都在后台线程。</summary>
    private async Task LoadVersionContentAsync(VersionItemViewModel version)
    {
        List<VersionContentItemViewModel> mods;
        List<VersionContentItemViewModel> packs;
        List<VersionContentItemViewModel> shaders;

        try
        {
            (mods, packs, shaders) = await Task.Run(() => ReadVersionContent(version), _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"读取版本内容失败：{exception.Message}");
            return;
        }

        // 扫描期间可能已经切到别的版本，结果丢掉。
        if (VersionSettingsVersion?.Id != version.Id) return;

        VersionMods.ReplaceAll(mods);
        VersionResourcePacks.ReplaceAll(packs);
        VersionShaders.ReplaceAll(shaders);
        VersionModsCountText = $"共 {mods.Count} 个";
        VersionResourcePacksCountText = $"共 {packs.Count} 个";
        VersionShadersCountText = $"共 {shaders.Count} 个";
        OnPropertyChanged(nameof(HasVersionMods));
        OnPropertyChanged(nameof(HasVersionResourcePacks));
        OnPropertyChanged(nameof(HasVersionShaders));
    }

    private (List<VersionContentItemViewModel> Mods, List<VersionContentItemViewModel> Packs,
        List<VersionContentItemViewModel> Shaders) ReadVersionContent(VersionItemViewModel version)
    {
        var gameDirectory = ResolveGameDirectory(version);

        return (
            ReadMods(gameDirectory, version.Summary.Loader, version.Summary.ClientVersion),
            ReadPacks(gameDirectory, "resourcepacks", VersionContentKind.ResourcePack),
            ReadPacks(gameDirectory, "shaderpacks", VersionContentKind.ShaderPack));
    }

    /// <summary>该版本实际使用的游戏目录：隔离版本用版本目录，否则用 .minecraft。</summary>
    private string ResolveGameDirectory(VersionItemViewModel version)
    {
        var resolved = VersionResolver.Resolve(MinecraftDirectory, version.Id, _settings.DefaultIsolation);
        return resolved.Isolation.IsIsolated ? resolved.VersionDirectory : resolved.MinecraftDirectory;
    }

    private static List<VersionContentItemViewModel> ReadMods(
        string gameDirectory, string? loader, string? minecraftVersion)
    {
        var modsDirectory = Path.Combine(gameDirectory, "mods");
        var disabledDirectory = DisabledContentDirectory(gameDirectory, "mods");
        MigrateLegacyDisabledMods(modsDirectory, disabledDirectory);

        var entries = new List<(string Path, bool Disabled)>();

        void Collect(string directory, bool disabled)
        {
            if (!Directory.Exists(directory)) return;

            foreach (var path in Directory.EnumerateFiles(directory))
            {
                if (!IsModFile(path)) continue;
                var isDisabled = disabled || path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                entries.Add((path, isDisabled));
            }
        }

        try
        {
            Collect(modsDirectory, disabled: false);
            Collect(disabledDirectory, disabled: true);
            // 旧目录迁移失败时仍然能读到里面的 Mod。
            Collect(LegacyDisabledModsDirectory(modsDirectory), disabled: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LauncherLog.Warn($"读取 Mod 列表失败：{exception.Message}");
        }

        // Sinytra Connector 让 Fabric / Quilt Mod 能跑在 Forge / NeoForge 上。
        // 它的外层 jar 没有可识别的 mods.toml（元数据在 jarjar 里），按文件名识别。
        var connectorPresent = entries.Any(static entry =>
            !entry.Disabled &&
            Path.GetFileName(entry.Path).Contains("connector", StringComparison.OrdinalIgnoreCase));

        var items = new List<VersionContentItemViewModel>(entries.Count);
        foreach (var (path, disabled) in entries)
        {
            var item = VersionContentItemViewModel.ForMod(path, disabled);
            var metadata = ModMetadataReader.Read(path);
            item.IsIncompatible = !ModCompatibility.IsCompatible(
                metadata, loader, minecraftVersion, connectorPresent);
            items.Add(item);
        }

        items.Sort((left, right) => NaturalStringComparer.Instance.Compare(left.Name, right.Name));
        return items;
    }

    private static List<VersionContentItemViewModel> ReadPacks(
        string gameDirectory, string folder, VersionContentKind kind)
    {
        var items = new List<VersionContentItemViewModel>();

        void Collect(string directory, bool disabled)
        {
            if (!Directory.Exists(directory)) return;

            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (entry is FileInfo file)
                {
                    if (!IsPackFile(file.Name)) continue;
                    var isDisabled = disabled || file.Name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                    items.Add(VersionContentItemViewModel.ForPack(entry, kind, isDisabled));
                }
                else
                {
                    items.Add(VersionContentItemViewModel.ForPack(entry, kind, disabled));
                }
            }
        }

        try
        {
            Collect(Path.Combine(gameDirectory, folder), disabled: false);
            Collect(DisabledContentDirectory(gameDirectory, folder), disabled: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LauncherLog.Warn($"读取 {folder} 列表失败：{exception.Message}");
        }

        items.Sort((left, right) => NaturalStringComparer.Instance.Compare(left.Name, right.Name));
        return items;
    }

    /// <summary>
    /// 禁用中的内容统一放在游戏目录的 <c>NCL/disabled/{mods,resourcepacks,shaderpacks}</c>。
    /// 游戏只扫描各目录第一层，移出原目录即等于禁用，移回第一层即恢复；三类内容共用外层 NCL。
    /// </summary>
    private static string DisabledContentDirectory(string gameDirectory, string contentFolder)
        => Path.Combine(gameDirectory, "NCL", "disabled", contentFolder);

    private static string LegacyDisabledModsDirectory(string modsDirectory)
        => Path.Combine(modsDirectory, "ncl", "disabled");

    /// <summary>旧版本把禁用的 Mod 放在 mods/ncl/disabled，读到后搬到共享的 NCL/disabled/mods。</summary>
    private static void MigrateLegacyDisabledMods(string modsDirectory, string disabledDirectory)
    {
        var legacy = LegacyDisabledModsDirectory(modsDirectory);
        if (!Directory.Exists(legacy)) return;

        try
        {
            Directory.CreateDirectory(disabledDirectory);

            foreach (var path in Directory.EnumerateFiles(legacy))
            {
                var destination = UniquePath(Path.Combine(disabledDirectory, Path.GetFileName(path)));
                File.Move(path, destination);
            }

            if (!Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy);

            if (Path.GetDirectoryName(legacy) is { } legacyRoot &&
                Directory.Exists(legacyRoot) &&
                !Directory.EnumerateFileSystemEntries(legacyRoot).Any())
            {
                Directory.Delete(legacyRoot);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LauncherLog.Warn($"迁移禁用 Mod 目录失败：{exception.Message}");
        }
    }

    private static bool IsModFile(string path) =>
        path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);

    private static bool IsPackFile(string name) =>
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".zip.disabled", StringComparison.OrdinalIgnoreCase);

    private static string ContentFolder(VersionContentKind kind) => kind switch
    {
        VersionContentKind.ResourcePack => "resourcepacks",
        VersionContentKind.ShaderPack => "shaderpacks",
        _ => "mods",
    };

    private static string ContentLabel(VersionContentKind kind) => kind switch
    {
        VersionContentKind.ResourcePack => "材质包",
        VersionContentKind.ShaderPack => "光影",
        _ => "Mod",
    };

    /// <summary>启用 / 禁用一项本地内容：在原目录与 NCL/disabled 对应子目录之间移动。</summary>
    [RelayCommand]
    private async Task ToggleVersionContentAsync(VersionContentItemViewModel? item)
    {
        if (item is null || VersionSettingsVersion is not { } version) return;

        var enable = item.IsDisabled;
        string destination;

        try
        {
            destination = await Task.Run(() => MoveContent(version, item, enable), _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"{(enable ? "启用" : "禁用")}{ContentLabel(item.Kind)} 失败（{item.Name}）：{exception.Message}");
            var message = "操作失败：文件可能正被游戏占用";
            switch (item.Kind)
            {
                case VersionContentKind.ResourcePack:
                    VersionResourcePacksCountText = message;
                    break;
                case VersionContentKind.ShaderPack:
                    VersionShadersCountText = message;
                    break;
                default:
                    VersionModsCountText = message;
                    break;
            }
            return;
        }

        // 只更新这一项：重建列表会重推进场动画，也会丢掉当前选中行。
        item.ApplyMove(destination, disabled: !enable);
    }

    private string MoveContent(VersionItemViewModel version, VersionContentItemViewModel item, bool enable)
    {
        var gameDirectory = ResolveGameDirectory(version);
        var folder = ContentFolder(item.Kind);
        var rootDirectory = Path.Combine(gameDirectory, folder);
        var targetDirectory = enable ? rootDirectory : DisabledContentDirectory(gameDirectory, folder);

        Directory.CreateDirectory(targetDirectory);

        var name = Path.GetFileName(item.FilePath);
        if (!item.IsDirectory && name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            name = name[..^".disabled".Length];

        var destination = UniquePath(Path.Combine(targetDirectory, name));
        if (item.IsDirectory) Directory.Move(item.FilePath, destination);
        else File.Move(item.FilePath, destination);
        return destination;
    }

    private static bool EntryExists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>目标重名时依次加 (1)、(2)…，不覆盖已有文件或文件夹。</summary>
    private static string UniquePath(string path)
    {
        if (!EntryExists(path)) return path;

        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var index = 1; ; index++)
        {
            var candidate = Path.Combine(directory, $"{name} ({index}){extension}");
            if (!EntryExists(candidate)) return candidate;
        }
    }


    private int IndexOfIcon(string? icon)
    {
        if (icon is null) return 0;

        for (var index = 0; index < VersionIconOptions.Count; index++)
        {
            if (string.Equals(VersionIconOptions[index].IconName, icon, StringComparison.OrdinalIgnoreCase))
                return index;
        }

        return 0;
    }

    private void ApplyVersionIcon(int index)
    {
        if (_loadingVersionSettings) return;

        var version = VersionSettingsVersion;
        var key = version is null ? null : VersionKey(version);
        if (version is null || key is null) return;
        if (index < 0 || index >= VersionIconOptions.Count) return;

        var icon = VersionIconOptions[index].IconName;
        if (icon is null) _settings.VersionIcons.Remove(key);
        else _settings.VersionIcons[key] = icon;

        _settings.Save();

        _settings.VersionIcons.TryGetValue(key, out var effective);
        version.ApplyIcon(effective);
    }

    [RelayCommand]
    private void BeginRenameVersion()
    {
        var version = VersionSettingsVersion;
        if (version is null) return;

        _versionInputTarget = version;
        VersionInputTitle = "修改版本名";
        VersionInputValue = version.Id;
        VersionInputError = null;
        IsVersionInputDialogOpen = true;
    }

    [RelayCommand]
    private void CancelVersionInput()
    {
        IsVersionInputDialogOpen = false;
        VersionInputError = null;
        _versionInputTarget = null;
    }

    [RelayCommand]
    private async Task ConfirmVersionInputAsync()
    {
        var version = _versionInputTarget;
        if (version is null) return;

        var newId = VersionInputValue.Trim();
        if (string.Equals(newId, version.Id, StringComparison.Ordinal))
        {
            IsVersionInputDialogOpen = false;
            _versionInputTarget = null;
            return;
        }

        var error = ValidateVersionName(newId);
        if (error is not null)
        {
            VersionInputError = error;
            return;
        }

        IsVersionInputDialogOpen = false;
        await RenameVersionAsync(version, newId);
    }

    private string? ValidateVersionName(string newId)
    {
        if (string.IsNullOrWhiteSpace(newId)) return "版本名不能为空";
        if (newId is "." or "..") return "版本名无效";
        if (newId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "版本名包含无效字符";

        var target = Path.Combine(MinecraftDirectory, "versions", newId);
        if (Directory.Exists(target) || File.Exists(target)) return "已存在同名版本文件夹";
        return null;
    }

    /// <summary>把版本文件夹、JSON、JAR 以及 JSON 里的 id 一起改成新名字。</summary>
    private async Task RenameVersionAsync(VersionItemViewModel version, string newId)
    {
        if (IsBusy || IsLaunching)
        {
            ShowLaunchNotice("正在扫描或启动游戏，暂时不能修改版本名。", "修改失败");
            return;
        }

        var oldId = version.Id;
        var gameDir = MinecraftDirectory;
        var oldDir = AppSettings.NormalizePath(version.DirectoryPath);
        var newDir = AppSettings.NormalizePath(Path.Combine(gameDir, "versions", newId));
        if (oldDir is null || newDir is null || !Directory.Exists(oldDir)) return;

        var wasSelected = ReferenceEquals(SelectedVersion, version);

        // 等当前版本的解析读完文件，避免重命名时碰到正在读取的 JSON。
        await _detailsTask;

        IsBusy = true;
        Status = $"正在重命名版本 {oldId}...";
        try
        {
            await Task.Run(() => RenameVersionDirectory(oldDir, newDir, oldId, newId), _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            LauncherLog.Error($"版本重命名失败：{oldId} → {newId}", exception);
            ShowLaunchNotice($"重命名版本失败：{exception.Message}", "修改失败");
            return;
        }
        finally
        {
            IsBusy = false;
        }

        MoveVersionMetadata(oldDir, newDir, oldId, newId, gameDir);

        await RefreshCoreAsync(refreshJava: false);

        var renamed = Versions.FirstOrDefault(item =>
            string.Equals(item.Id, newId, StringComparison.OrdinalIgnoreCase));

        if (renamed is not null)
        {
            if (wasSelected) SelectedVersion = renamed;

            VersionSettingsVersion = renamed;
            LoadVersionSettingsState(renamed);
        }

        Status = $"版本已改名为 {newId}";
        LauncherLog.Info($"版本重命名：{oldId} → {newId}");
    }

    private static void RenameVersionDirectory(string oldDir, string newDir, string oldId, string newId)
    {
        Directory.Move(oldDir, newDir);

        var newJsonPath = Path.Combine(newDir, newId + ".json");
        var oldJsonPath = Path.Combine(newDir, oldId + ".json");
        if (!File.Exists(oldJsonPath))
        {
            oldJsonPath = Directory.EnumerateFiles(newDir, "*.json").FirstOrDefault()
                          ?? throw new FileNotFoundException("找不到版本 JSON。");
        }

        if (!string.Equals(oldJsonPath, newJsonPath, StringComparison.OrdinalIgnoreCase))
            File.Move(oldJsonPath, newJsonPath);

        var newJarPath = Path.Combine(newDir, newId + ".jar");
        var oldJarPath = Path.Combine(newDir, oldId + ".jar");
        if (!File.Exists(oldJarPath))
            oldJarPath = Directory.EnumerateFiles(newDir, "*.jar").FirstOrDefault();

        if (oldJarPath is not null && File.Exists(oldJarPath) &&
            !string.Equals(oldJarPath, newJarPath, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(oldJarPath, newJarPath);
        }

        var node = JsonNode.Parse(File.ReadAllText(newJsonPath))
                   ?? throw new InvalidDataException("无法解析版本 JSON。");
        node["id"] = newId;
        File.WriteAllText(newJsonPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>改名后把设置里以旧目录为键的记录迁到新目录。</summary>
    private void MoveVersionMetadata(string oldDir, string newDir, string oldId, string newId, string gameDir)
    {
        if (_settings.VersionIcons.Remove(oldDir, out var icon))
            _settings.VersionIcons[newDir] = icon;

        var hidden = _settings.HiddenVersions.FindIndex(item =>
            string.Equals(item, oldDir, StringComparison.OrdinalIgnoreCase));
        if (hidden >= 0) _settings.HiddenVersions[hidden] = newDir;

        var gameKey = AppSettings.NormalizePath(gameDir);
        if (gameKey is not null &&
            _settings.LastVersions.TryGetValue(gameKey, out var lastId) &&
            string.Equals(lastId, oldId, StringComparison.OrdinalIgnoreCase))
        {
            _settings.LastVersions[gameKey] = newId;
        }

        _settings.Save();
    }

    [RelayCommand]
    private Task OpenVersionFolder() => OpenVersionDirectoryAsync(null);

    [RelayCommand]
    private Task OpenSavesFolder() => OpenVersionDirectoryAsync("saves");

    [RelayCommand]
    private Task OpenModsFolder() => OpenVersionDirectoryAsync("mods");

    [RelayCommand]
    private Task OpenScreenshotsFolder() => OpenVersionDirectoryAsync("screenshots");

    private async Task OpenVersionDirectoryAsync(string? subfolder)
    {
        var version = VersionSettingsVersion;
        if (version is null) return;

        try
        {
            var resolved = await Task.Run(
                () => VersionResolver.Resolve(MinecraftDirectory, version.Id, _settings.DefaultIsolation),
                _lifetime.Token);

            var path = subfolder is null
                ? resolved.VersionDirectory
                : Path.Combine(
                    resolved.Isolation.IsIsolated ? resolved.VersionDirectory : resolved.MinecraftDirectory,
                    subfolder);

            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"打开版本文件夹失败：{exception.Message}");
            ShowLaunchNotice($"打开文件夹失败：{exception.Message}", "打开失败");
        }
    }

    [RelayCommand]
    private async Task ExportLaunchScriptAsync()
    {
        var version = VersionSettingsVersion;
        if (version is null) return;

        if (LaunchScriptSavePicker is null)
        {
            ShowLaunchNotice("当前窗口不支持选择保存位置。", "导出失败");
            return;
        }

        try
        {
            var resolved = await Task.Run(
                () => VersionResolver.Resolve(MinecraftDirectory, version.Id, _settings.DefaultIsolation),
                _lifetime.Token);

            var java = SelectedJava is { } selected && selected.MajorVersion >= resolved.RequiredJavaMajor
                ? selected
                : JavaLocator.SelectBest(JavaRuntimes, resolved.RequiredJavaMajor);

            if (java is null)
            {
                ShowLaunchNotice(
                    $"没有可用的 Java {resolved.RequiredJavaMajor}+，无法导出启动脚本。",
                    "导出失败");
                return;
            }

            var (width, height, fullscreen) = ResolveGameWindow();

            // 导出脚本不写入任何账号令牌：按离线模式生成。
            var options = new LaunchOptions(
                PlayerName, MemoryMb, resolved.Isolation.IsIsolated, width, height, fullscreen);
            var plan = LaunchPlanBuilder.Build(resolved, java, options);

            var path = await LaunchScriptSavePicker($"{version.Id}.bat", resolved.VersionDirectory);
            if (string.IsNullOrWhiteSpace(path)) return;

            await File.WriteAllTextAsync(path, BuildLaunchScript(plan), _lifetime.Token);

            RevealFile(path);
            Status = $"已导出启动脚本：{path}";
        }
        catch (Exception exception)
        {
            LauncherLog.Error($"导出启动脚本失败：{version.Id}", exception);
            ShowLaunchNotice($"导出启动脚本失败：{exception.Message}", "导出失败");
        }
    }

    private static string BuildLaunchScript(LaunchPlan plan)
    {
        var builder = new StringBuilder();
        builder.AppendLine("@echo off");
        builder.Append("cd /d \"").Append(plan.WorkingDirectory).AppendLine("\"");
        builder.Append(QuoteArgument(plan.JavaPath));

        foreach (var argument in plan.Arguments)
            builder.Append(' ').Append(QuoteArgument(argument));

        builder.AppendLine();
        builder.AppendLine("pause");
        return builder.ToString();
    }

    private static string QuoteArgument(string value)
    {
        if (value.Length == 0) return "\"\"";
        if (!value.Any(ch => char.IsWhiteSpace(ch) || ch is '"' or '&' or '|' or '<' or '>' or '^'))
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    [RelayCommand]
    private async Task RepairVersionFilesAsync()
    {
        var version = VersionSettingsVersion;
        if (version is null) return;

        var task = TryCreateTask($"{version.Id} 补全文件", DownloadTaskKind.Version, $"repair:{version.Id}");
        if (task is null) return;

        CurrentPage = AppPage.Download;
        EnterTaskSection(leaveVersionDetail: true);
        task.StatusText = "正在检查版本文件...";

        try
        {
            var resolved = await Task.Run(
                () => VersionResolver.Resolve(MinecraftDirectory, version.Id, _settings.DefaultIsolation),
                task.Token);

            if (resolved.IsComplete)
            {
                task.Percent = 100;
                FinishTask(task, DownloadTaskState.Completed, "版本文件完整");
                Status = $"{version.Id} 文件完整";
                return;
            }

            var baseId = resolved.Merged.InheritsFrom ?? version.Id;
            var entry = await FindRemoteEntryAsync(baseId, task.Token)
                        ?? throw new InvalidOperationException($"找不到原版版本 {baseId} 的信息。");

            var lastUiTicks = 0L;
            var progress = new Progress<MinecraftVersionDownloadProgress>(report =>
            {
                var now = Environment.TickCount64;
                var isFinal = report.Percent is >= 100;
                if (!isFinal && now - lastUiTicks < 100) return;
                lastUiTicks = now;

                task.Percent = report.Percent ?? 0;
                task.StatusText = report.CurrentFile is { Length: > 0 } file
                    ? $"{report.CompletedFiles}/{report.TotalFiles} 个文件 · {file}"
                    : "正在补全版本文件...";
            });

            var options = new MinecraftVersionDownloadOptions
            {
                Mirror = ResolveGameMirror(),
                DownloadAssets = true,
                TargetVersionId = resolved.Merged.InheritsFrom is null ? version.Id : null,
            };

            await MinecraftVersionDownloader.DownloadAsync(
                MinecraftDirectory, entry, progress, options, task.Token);

            if (options.TargetVersionId is { } target)
                EnsureVersionJsonId(Path.Combine(MinecraftDirectory, "versions", target), target);

            await DownloadMissingLibrariesAsync(version.Id, task);

            var check = await Task.Run(
                () => VersionResolver.Resolve(MinecraftDirectory, version.Id, _settings.DefaultIsolation),
                task.Token);

            if (check.MissingFiles.Count > 0)
            {
                task.Percent = 100;
                FinishTask(task, DownloadTaskState.Failed, $"仍有 {check.MissingFiles.Count} 个文件缺失");
                Status = $"{version.Id} 仍有 {check.MissingFiles.Count} 个文件缺失";
                return;
            }

            task.Percent = 100;
            FinishTask(task, DownloadTaskState.Completed, "版本文件已补全");
            Status = $"{version.Id} 文件已补全";
            LauncherLog.Info($"版本文件补全完成：{version.Id}");

            await RefreshCoreAsync(refreshJava: false);
        }
        catch (OperationCanceledException)
        {
            FinishTask(task, DownloadTaskState.Canceled, "补全已取消");
        }
        catch (Exception exception)
        {
            LauncherLog.Error($"补全版本文件失败：{version.Id}", exception);
            ShowDownloadError("补全版本文件", exception);
            FinishTask(task, DownloadTaskState.Failed, "补全失败");
        }
    }

    private async Task<MinecraftVersionEntry?> FindRemoteEntryAsync(string versionId, CancellationToken cancellationToken)
    {
        var local = _allRemoteVersions.FirstOrDefault(item =>
            string.Equals(item.Id, versionId, StringComparison.OrdinalIgnoreCase));
        if (local is not null) return local.Entry;

        try
        {
            var result = await MinecraftVersionCatalog.LoadAsync(
                mirror: ResolveGameMirror(),
                cancellationToken: cancellationToken);
            return result.Versions.FirstOrDefault(entry =>
                string.Equals(entry.Id, versionId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"获取原版版本信息失败：{versionId}：{exception.Message}");
            return null;
        }
    }

    /// <summary>原版下载覆盖不到的加载器依赖，按已解析的地址逐个补。</summary>
    private async Task DownloadMissingLibrariesAsync(string versionId, DownloadTaskViewModel task)
    {
        var resolved = await Task.Run(
            () => VersionResolver.Resolve(MinecraftDirectory, versionId, _settings.DefaultIsolation),
            task.Token);

        var missing = resolved.Libraries
            .Concat(resolved.NativeLibraries)
            .Where(library => !File.Exists(library.Path) && !string.IsNullOrWhiteSpace(library.Url))
            .ToList();

        for (var index = 0; index < missing.Count; index++)
        {
            var library = missing[index];
            var directory = Path.GetDirectoryName(library.Path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            await DownloadClient.Shared.DownloadFileAsync(
                new[] { library.Url! },
                library.Path,
                expectedSha1: null,
                expectedSize: null,
                progress: null,
                cancellationToken: task.Token);

            task.StatusText = $"已补 {index + 1}/{missing.Count} 个依赖库";
        }
    }

    /// <summary>补全文件可能重写版本 JSON；重命名过的版本要把 id 改回来。</summary>
    private static void EnsureVersionJsonId(string versionDirectory, string versionId)
    {
        var path = Path.Combine(versionDirectory, versionId + ".json");
        if (!File.Exists(path)) return;

        var node = JsonNode.Parse(File.ReadAllText(path));
        if (node is null) return;
        if (string.Equals((string?)node["id"], versionId, StringComparison.Ordinal)) return;

        node["id"] = versionId;
        File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
