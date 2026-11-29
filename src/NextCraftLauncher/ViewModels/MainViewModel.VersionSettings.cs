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
using NextCraftLauncher.Core.Settings;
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
    private enum VersionInputMode
    {
        Rename,
        Description,
    }

    private bool _loadingVersionSettings;
    private VersionInputMode _versionInputMode;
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
    };

    [ObservableProperty] private int _selectedVersionIconIndex;

    [ObservableProperty] private bool _isVersionFavorite;

    public string VersionFavoriteButtonText => IsVersionFavorite ? "移出收藏夹" : "加入收藏夹";

    [ObservableProperty] private bool _isVersionInputDialogOpen;

    [ObservableProperty] private string _versionInputTitle = string.Empty;

    [ObservableProperty] private string _versionInputValue = string.Empty;

    [ObservableProperty] private string? _versionInputError;

    public bool HasVersionInputError => !string.IsNullOrEmpty(VersionInputError);

    /// <summary>导出启动脚本时选择保存路径（建议文件名，默认目录）→ 完整路径。</summary>
    public Func<string, string, Task<string?>>? LaunchScriptSavePicker { get; set; }

    partial void OnIsVersionFavoriteChanged(bool value)
        => OnPropertyChanged(nameof(VersionFavoriteButtonText));

    partial void OnSelectedVersionIconIndexChanged(int value)
        => ApplyVersionIcon(value);

    partial void OnVersionInputErrorChanged(string? value)
        => OnPropertyChanged(nameof(HasVersionInputError));

    private static string? VersionKey(VersionItemViewModel version)
        => AppSettings.NormalizePath(version.DirectoryPath);

    private bool IsFavoriteVersion(string key)
        => _settings.FavoriteVersions.Any(item =>
            string.Equals(item, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>打开设置页时，把该版本当前的图标 / 收藏状态填进界面。</summary>
    private void LoadVersionSettingsState(VersionItemViewModel version)
    {
        var key = VersionKey(version);

        _loadingVersionSettings = true;
        try
        {
            var icon = key is not null && _settings.VersionIcons.TryGetValue(key, out var value) ? value : null;
            SelectedVersionIconIndex = Math.Max(0, IndexOfIcon(icon));
            IsVersionFavorite = key is not null && IsFavoriteVersion(key);
        }
        finally
        {
            _loadingVersionSettings = false;
        }

        OnPropertyChanged(nameof(VersionFavoriteButtonText));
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
        ApplyVersionMetadata(version);
    }

    private void ApplyVersionMetadata(VersionItemViewModel version)
    {
        var key = VersionKey(version);
        if (key is null)
        {
            version.ApplyMetadata(null, null, false);
            return;
        }

        _settings.VersionIcons.TryGetValue(key, out var icon);
        _settings.VersionDescriptions.TryGetValue(key, out var description);
        version.ApplyMetadata(icon, description, IsFavoriteVersion(key));
    }

    [RelayCommand]
    private void ToggleVersionFavorite()
    {
        var version = VersionSettingsVersion;
        var key = version is null ? null : VersionKey(version);
        if (version is null || key is null) return;

        var index = _settings.FavoriteVersions.FindIndex(item =>
            string.Equals(item, key, StringComparison.OrdinalIgnoreCase));

        if (index >= 0) _settings.FavoriteVersions.RemoveAt(index);
        else _settings.FavoriteVersions.Add(key);

        _settings.Save();

        IsVersionFavorite = index < 0;
        ApplyVersionMetadata(version);
    }

    [RelayCommand]
    private void BeginRenameVersion()
    {
        var version = VersionSettingsVersion;
        if (version is null) return;

        _versionInputMode = VersionInputMode.Rename;
        _versionInputTarget = version;
        VersionInputTitle = "修改版本名";
        VersionInputValue = version.Id;
        VersionInputError = null;
        IsVersionInputDialogOpen = true;
    }

    [RelayCommand]
    private void BeginEditVersionDescription()
    {
        var version = VersionSettingsVersion;
        var key = version is null ? null : VersionKey(version);
        if (version is null || key is null) return;

        _versionInputMode = VersionInputMode.Description;
        _versionInputTarget = version;
        VersionInputTitle = "修改版本描述";
        VersionInputValue = _settings.VersionDescriptions.TryGetValue(key, out var description)
            ? description
            : string.Empty;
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

        if (_versionInputMode == VersionInputMode.Description)
        {
            ApplyVersionDescription(version, VersionInputValue.Trim());
            IsVersionInputDialogOpen = false;
            _versionInputTarget = null;
            return;
        }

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

    private void ApplyVersionDescription(VersionItemViewModel version, string description)
    {
        var key = VersionKey(version);
        if (key is null) return;

        if (description.Length == 0) _settings.VersionDescriptions.Remove(key);
        else _settings.VersionDescriptions[key] = description;

        _settings.Save();
        ApplyVersionMetadata(version);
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

        if (_settings.VersionDescriptions.Remove(oldDir, out var description))
            _settings.VersionDescriptions[newDir] = description;

        var favorite = _settings.FavoriteVersions.FindIndex(item =>
            string.Equals(item, oldDir, StringComparison.OrdinalIgnoreCase));
        if (favorite >= 0) _settings.FavoriteVersions[favorite] = newDir;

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
