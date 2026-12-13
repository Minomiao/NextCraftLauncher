using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NextCraftLauncher.Core.Launch;
using NextCraftLauncher.Core.Logging;
using NextCraftLauncher.Core.Minecraft;
using NextCraftLauncher.Core.Settings;
using NextCraftLauncher.Download.Minecraft;

namespace NextCraftLauncher.Download.Loaders;

public sealed class OptiFineInstallOptions
{
    public string JavaPath { get; init; } = string.Empty;
    public int JavaMajor { get; init; }

    /// <summary>安装后的版本名；为空时使用加载器生成的默认名称。</summary>
    public string? VersionName { get; init; }

    public IProgress<LoaderInstallProgress>? Progress { get; init; }
    public IProgress<string>? Log { get; init; }
    public DownloadClient? Client { get; init; }
}

/// <summary>
/// OptiFine 安装。旧版（1.13.2 及更早）复制原版 jar 并手写版本 JSON；
/// 新版（1.14+）在临时 home 中静默运行 <c>optifine.Installer</c>，再回拷产物。
/// </summary>
public static class OptiFineInstaller
{
    private static readonly JsonSerializerOptions JsonWriteOptions = new() { WriteIndented = true };

    /// <summary>1.14+ 与快照需要运行官方安装器。</summary>
    public static bool NeedsInstaller(string minecraftVersion)
        => minecraftVersion.Contains('w') || minecraftVersion.Contains('W') ||
           MinecraftVersionOrder.Compare(minecraftVersion, "1.14") >= 0;

    /// <summary>安装器 jar 内 <c>optifine/Installer.class</c> 的 class 版本要求 Java 主版本 = 版本 - 44。</summary>
    public static int ReadRequiredJavaMajor(string installerPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(installerPath);
            var entry = archive.GetEntry("optifine/Installer.class");
            if (entry is null) return 8;

            using var stream = entry.Open();
            var header = new byte[8];
            var read = stream.Read(header, 0, header.Length);
            if (read < 8) return 8;
            if (header[0] != 0xCA || header[1] != 0xFE || header[2] != 0xBA || header[3] != 0xBE) return 8;

            var major = (header[6] << 8) | header[7];
            return Math.Clamp(major - 44, 8, 25);
        }
        catch (Exception exception)
        {
            LauncherLog.Warn($"读取 OptiFine 安装器 Java 版本失败：{exception.Message}");
            return 8;
        }
    }

    /// <summary>下载并校验安装器，返回本地路径；已存在有效文件时直接复用。</summary>
    public static async Task<string> EnsureInstallerAsync(
        OptiFineVersion version,
        IProgress<LoaderInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var name = $"optifine-{version.McVersion}-{version.Type}-{version.Patch}.jar";
        foreach (var invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '-');

        var path = Path.Combine(AppSettings.DataDirectory, "cache", "installers", name);
        if (IsValidInstaller(path)) return path;

        progress?.Report(new LoaderInstallProgress(
            $"正在下载 OptiFine {version.DisplayName} 安装器…", 0, MinecraftDownloadStage.Preparing));

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var lastTicks = 0L;
        var downloadProgress = new Progress<DownloadProgress>(report =>
        {
            var now = Environment.TickCount64;
            if (now - lastTicks < 120) return;
            lastTicks = now;

            var percent = report.TotalBytes is > 0
                ? report.BytesReceived * 100.0 / report.TotalBytes.Value
                : (double?)null;

            progress?.Report(new LoaderInstallProgress(
                $"正在下载 OptiFine {version.DisplayName} 安装器…", percent, MinecraftDownloadStage.Preparing)
            {
                BytesDownloaded = report.BytesReceived,
            });
        });

        await DownloadClient.Shared.DownloadFileAsync(
            new[] { OptiFineCatalog.BuildDownloadUrl(version) },
            path,
            progress: downloadProgress,
            cancellationToken: cancellationToken);

        if (!IsValidInstaller(path))
            throw new InvalidDataException($"OptiFine 安装器下载失败或文件无效：{version.FileName}");

        return path;
    }

    public static async Task<LoaderInstallResult> InstallAsync(
        string minecraftDirectory,
        string minecraftVersion,
        OptiFineVersion version,
        string installerPath,
        OptiFineInstallOptions options,
        CancellationToken cancellationToken)
    {
        var instanceName = VersionNaming.Normalize(options.VersionName ?? version.InstanceName);
        if (instanceName.Length == 0)
            throw new InvalidOperationException("OptiFine 版本名无效。");

        var versionDirectory = Path.Combine(minecraftDirectory, "versions", instanceName);
        if (Directory.Exists(versionDirectory))
            throw new InvalidOperationException($"版本 {instanceName} 已存在。");

        var vanillaDirectory = Path.Combine(minecraftDirectory, "versions", minecraftVersion);
        var vanillaJson = Path.Combine(vanillaDirectory, minecraftVersion + ".json");
        var vanillaJar = Path.Combine(vanillaDirectory, minecraftVersion + ".jar");
        if (!File.Exists(vanillaJson) || !File.Exists(vanillaJar))
            throw new FileNotFoundException($"缺少原版文件：{vanillaJson}");

        if (!NeedsInstaller(minecraftVersion))
        {
            await InstallLegacyAsync(
                minecraftDirectory, minecraftVersion, instanceName, version,
                vanillaJson, vanillaJar, installerPath, options, cancellationToken);

            options.Progress?.Report(new LoaderInstallProgress(
                $"OptiFine {version.DisplayName} 安装完成", 100, MinecraftDownloadStage.Finalizing));

            return new LoaderInstallResult(instanceName, versionDirectory);
        }

        var installedName = await InstallModernAsync(
            minecraftDirectory, minecraftVersion, version, installerPath,
            vanillaJson, vanillaJar, options, cancellationToken);

        // 安装器总是生成自己的名称；用户指定了别的名称时在这里统一重命名。
        if (!string.Equals(installedName, instanceName, StringComparison.OrdinalIgnoreCase))
        {
            installedName = VersionNaming.RenameInstalledVersion(
                minecraftDirectory, installedName, instanceName);
        }

        options.Progress?.Report(new LoaderInstallProgress(
            $"OptiFine {version.DisplayName} 安装完成", 100, MinecraftDownloadStage.Finalizing));

        return new LoaderInstallResult(
            installedName, Path.Combine(minecraftDirectory, "versions", installedName));
    }

    // ------------------------------------------------------------ 旧版

    private static async Task InstallLegacyAsync(
        string minecraftDirectory,
        string minecraftVersion,
        string instanceName,
        OptiFineVersion version,
        string vanillaJson,
        string vanillaJar,
        string installerPath,
        OptiFineInstallOptions options,
        CancellationToken cancellationToken)
    {
        options.Progress?.Report(new LoaderInstallProgress(
            "正在写入 OptiFine 版本…", 70, MinecraftDownloadStage.Finalizing));

        var versionDirectory = Path.Combine(minecraftDirectory, "versions", instanceName);
        Directory.CreateDirectory(versionDirectory);
        File.Copy(vanillaJar, Path.Combine(versionDirectory, instanceName + ".jar"), overwrite: true);

        var edition = Path.GetFileNameWithoutExtension(version.FileName)
            .Replace("OptiFine_", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("preview_", string.Empty, StringComparison.OrdinalIgnoreCase);

        var libraryDirectory = Path.Combine(
            minecraftDirectory, "libraries", "optifine", "OptiFine", edition);
        Directory.CreateDirectory(libraryDirectory);
        File.Copy(installerPath, Path.Combine(libraryDirectory, $"OptiFine-{edition}.jar"), overwrite: true);

        var vanillaText = await File.ReadAllTextAsync(vanillaJson, cancellationToken);
        var vanilla = JsonNode.Parse(vanillaText)!.AsObject();

        var json = new JsonObject
        {
            ["id"] = instanceName,
            ["inheritsFrom"] = minecraftVersion,
            ["type"] = "release",
            ["time"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["releaseTime"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["minimumLauncherVersion"] = 21,
            ["mainClass"] = "net.minecraft.launchwrapper.Launch",
            ["libraries"] = new JsonArray
            {
                new JsonObject { ["name"] = $"optifine:OptiFine:{edition}" },
                new JsonObject { ["name"] = "net.minecraft:launchwrapper:1.12" },
            },
        };

        if (vanilla["minecraftArguments"] is JsonValue arguments &&
            arguments.TryGetValue<string>(out var baseArguments))
        {
            json["minecraftArguments"] = baseArguments + " --tweakClass optifine.OptiFineTweaker";
        }
        else
        {
            json["arguments"] = new JsonObject
            {
                ["game"] = new JsonArray("--tweakClass", "optifine.OptiFineTweaker"),
            };
        }

        await File.WriteAllTextAsync(
            Path.Combine(versionDirectory, instanceName + ".json"),
            json.ToJsonString(JsonWriteOptions),
            cancellationToken);
    }

    // ------------------------------------------------------------ 新版

    private static async Task<string> InstallModernAsync(
        string minecraftDirectory,
        string minecraftVersion,
        OptiFineVersion version,
        string installerPath,
        string vanillaJson,
        string vanillaJar,
        OptiFineInstallOptions options,
        CancellationToken cancellationToken)
    {
        var home = Path.Combine(Path.GetTempPath(), "ncl-optifine-" + Guid.NewGuid().ToString("N"));
        var mcHome = Path.Combine(home, ".minecraft");

        try
        {
            var tempVanilla = Path.Combine(mcHome, "versions", minecraftVersion);
            Directory.CreateDirectory(tempVanilla);
            File.Copy(vanillaJson, Path.Combine(tempVanilla, minecraftVersion + ".json"), overwrite: true);
            File.Copy(vanillaJar, Path.Combine(tempVanilla, minecraftVersion + ".jar"), overwrite: true);
            File.WriteAllText(
                Path.Combine(mcHome, "launcher_profiles.json"),
                "{\"profiles\":{},\"settings\":{},\"version\":3}");

            options.Progress?.Report(new LoaderInstallProgress(
                "正在运行 OptiFine 安装器…", null, MinecraftDownloadStage.Files));

            var (exitCode, output) = await RunInstallerAsync(
                options.JavaPath, options.JavaMajor, installerPath, home, options.Log, cancellationToken);

            if (exitCode != 0 || (output.Count > 0 && output[output.Count - 1].Contains("at ", StringComparison.Ordinal)))
            {
                var detail = string.Join(Environment.NewLine, output.TakeLast(10));
                throw new InvalidOperationException(
                    $"OptiFine 安装器未完成安装（退出码 {exitCode}）。{Environment.NewLine}{detail}");
            }

            var tempVersions = Path.Combine(mcHome, "versions");
            var installed = Directory.GetDirectories(tempVersions)
                .Where(directory => !string.Equals(
                    Path.GetFileName(directory), minecraftVersion, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(directory =>
                    Path.GetFileName(directory).Contains("OptiFine", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();

            if (installed is null)
                throw new InvalidOperationException("OptiFine 安装器已结束，但没有生成版本目录。");

            var installedName = Path.GetFileName(installed);
            if (!File.Exists(Path.Combine(installed, installedName + ".json")))
                throw new InvalidDataException("OptiFine 安装器没有生成版本 JSON。");

            options.Progress?.Report(new LoaderInstallProgress(
                "正在写入 OptiFine 文件…", 92, MinecraftDownloadStage.Finalizing));

            CopyDirectory(
                installed,
                Path.Combine(minecraftDirectory, "versions", installedName));

            var tempLibraries = Path.Combine(mcHome, "libraries", "optifine");
            if (Directory.Exists(tempLibraries))
                CopyDirectory(tempLibraries, Path.Combine(minecraftDirectory, "libraries", "optifine"));

            return installedName;
        }
        finally
        {
            TryDeleteDirectory(home);
        }
    }

    private static async Task<(int ExitCode, IReadOnlyList<string> Output)> RunInstallerAsync(
        string javaPath,
        int javaMajor,
        string installerPath,
        string home,
        IProgress<string>? log,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(javaPath))
            throw new InvalidOperationException("运行 OptiFine 安装器需要 Java，但没有找到可用的 Java。");

        var startInfo = new ProcessStartInfo
        {
            FileName = javaPath,
            WorkingDirectory = home,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        var encoding = ProcessOutputEncoding.For(javaMajor);
        startInfo.StandardOutputEncoding = encoding;
        startInfo.StandardErrorEncoding = encoding;

        if (javaMajor >= 9)
        {
            startInfo.ArgumentList.Add("--add-exports");
            startInfo.ArgumentList.Add("cpw.mods.bootstraplauncher/cpw.mods.bootstraplauncher=ALL-UNNAMED");
        }

        startInfo.ArgumentList.Add($"-Duser.home={home}");
        startInfo.ArgumentList.Add("-cp");
        startInfo.ArgumentList.Add(installerPath);
        startInfo.ArgumentList.Add("optifine.Installer");

        // 安装器在 Windows 上通过 APPDATA 找 .minecraft；-Duser.home 覆盖其他平台。
        startInfo.Environment["APPDATA"] = home;
        startInfo.Environment["appdata"] = home;
        startInfo.Environment["HOME"] = home;

        using var process = new Process { StartInfo = startInfo };
        var output = new ConcurrentQueue<string>();

        void Append(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            output.Enqueue(line);
            while (output.Count > 80) output.TryDequeue(out _);
            LauncherLog.Installer(line);
            log?.Report(line);
        }

        process.OutputDataReceived += (_, args) => Append(args.Data);
        process.ErrorDataReceived += (_, args) => Append(args.Data);

        if (!process.Start())
            throw new InvalidOperationException("无法启动 OptiFine 安装器。");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // 进程可能已退出。
            }

            throw;
        }

        process.WaitForExit();
        return (process.ExitCode, output.ToArray());
    }

    private static bool IsValidInstaller(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            if (new FileInfo(path).Length < 300 * 1024) return false;

            using var archive = ZipFile.OpenRead(path);
            return archive.GetEntry("optifine/Installer.class") is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);

        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception)
        {
            // 临时目录被占用时留给系统清理。
        }
    }
}
