using System.Text.Json;
using System.Text.Json.Serialization;

namespace NextCraftLauncher.Core.Settings;

public sealed class AppSettings
{
    public string MinecraftDirectory { get; set; } = GetDefaultMinecraftDirectory();
    public List<string> GameDirectories { get; set; } = new();
    public List<string> HiddenVersions { get; set; } = new();

    /// <summary>每个游戏文件夹上次选中的版本（目录 → 版本 Id），重启后恢复。</summary>
    public Dictionary<string, string> LastVersions { get; set; } = new();

    /// <summary>每个版本的显示图标覆盖（版本目录 → 图标名）。</summary>
    public Dictionary<string, string> VersionIcons { get; set; } = new();
    public string? JavaPath { get; set; }

    /// <summary>离线账号列表，至少保留一个。</summary>
    public List<string> OfflineAccounts { get; set; } = new();

    /// <summary>当前选中的离线账号。</summary>
    public string? SelectedOfflineAccount { get; set; }

    /// <summary>上次使用的账号类型：<c>offline</c> 或 <c>microsoft</c>。</summary>
    public string AccountType { get; set; } = "offline";
    public int MemoryMb { get; set; } = 4096;

    /// <summary>Mod 下载完成后自动在文件管理器里打开所在文件夹并选中文件。</summary>
    public bool OpenFolderAfterModDownload { get; set; } = true;

    /// <summary>Mod 下载开始后切到下载任务页。</summary>
    public bool JumpToTasksAfterModDownload { get; set; }

    /// <summary>打开 Mod 详情页时默认选中「推荐」而不是「全部」。</summary>
    public bool ModDetailStartsWithRecommend { get; set; }

    /// <summary>材质包下载完成后自动在文件管理器里打开所在文件夹并选中文件。</summary>
    public bool OpenFolderAfterResourcePackDownload { get; set; } = true;

    /// <summary>材质包下载开始后切到下载任务页。</summary>
    public bool JumpToTasksAfterResourcePackDownload { get; set; }

    /// <summary>打开材质包详情页时默认选中「推荐」而不是「全部」。</summary>
    public bool ResourcePackDetailStartsWithRecommend { get; set; }

    /// <summary>下载光影完成后自动在文件管理器里打开所在文件夹并选中文件。</summary>
    public bool OpenFolderAfterShaderDownload { get; set; } = true;

    /// <summary>光影下载开始后切到下载任务页。</summary>
    public bool JumpToTasksAfterShaderDownload { get; set; }

    /// <summary>打开光影详情页时默认选中「推荐」而不是「全部」。</summary>
    public bool ShaderDetailStartsWithRecommend { get; set; }

    /// <summary>游戏版本列表 / 清单的获取源，同时用于游戏文件与 Java 下载（默认自动）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DownloadMirror GameMirror { get; set; } = DownloadMirror.Automatic;

    /// <summary>
    /// CurseForge API Key。为空时 Mod 搜索只用 Modrinth（与 PCL2 开源版一致）。
    /// 可通过环境变量 NCL_CURSEFORGE_API_KEY 提供。
    /// </summary>
    public string? CurseForgeApiKey { get; set; } =
        Environment.GetEnvironmentVariable("NCL_CURSEFORGE_API_KEY");

    /// <summary>外观主题色（<c>#RRGGBB</c>）；为空表示跟随系统强调色。</summary>
    public string? ThemeAccent { get; set; }

    /// <summary>界面深浅色模式；默认跟随系统。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;

    /// <summary>减弱动画效果：不再播放页面进场、轮播、标题栏与弹窗动画。</summary>
    public bool ReduceMotion { get; set; }

    /// <summary>在启动页显示正版 / 离线切换。</summary>
    public bool ShowAccountSwitch { get; set; }

    /// <summary>实验性：在启动页显示版本轮播与唱片装饰。</summary>
    public bool ShowLaunchDecorations { get; set; }

    /// <summary>启动页样式：默认简洁；丰富时显示上述装饰。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LaunchPageStyle LaunchPageStyle { get; set; } = LaunchPageStyle.Simple;

    /// <summary>启动页随机句子每次进入启动页时出现的频率。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LaunchTipFrequency LaunchTipFrequency { get; set; } = LaunchTipFrequency.Always;

    /// <summary>Forge 版本列表的获取源（仅影响显示，默认自动）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DownloadMirror ForgeMirror { get; set; } = DownloadMirror.Automatic;

    /// <summary>Fabric 版本列表的获取源（仅影响显示，默认自动）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DownloadMirror FabricMirror { get; set; } = DownloadMirror.Automatic;

    /// <summary>NeoForge 版本列表的获取源（仅影响显示，默认自动）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DownloadMirror NeoForgeMirror { get; set; } = DownloadMirror.Automatic;

    /// <summary>没有单独设置隔离方式的版本采用的默认策略。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DefaultIsolationMode DefaultIsolation { get; set; } = DefaultIsolationMode.All;

    /// <summary>游戏启动后启动器窗口的处理方式。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LauncherVisibilityAfterLaunch LauncherVisibility { get; set; } = LauncherVisibilityAfterLaunch.Keep;

    /// <summary>游戏进程优先级。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public GameProcessPriority GameProcessPriority { get; set; } = GameProcessPriority.Normal;

    /// <summary>游戏窗口大小模式。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public GameWindowSizeMode GameWindowSize { get; set; } = GameWindowSizeMode.Default;

    /// <summary>自定义窗口尺寸（仅在 <see cref="GameWindowSize"/> 为 Custom 时使用）。</summary>
    public int GameWindowWidth { get; set; } = 1280;

    public int GameWindowHeight { get; set; } = 720;

    /// <summary>启动器数据目录，固定位于启动器 exe 同级的 NCL 文件夹。</summary>
    public static string DataDirectory => Path.Combine(AppContext.BaseDirectory, "NCL");

    /// <summary>
    /// 玩家自备文件的目录：启动器只在这里读写，从不清理。
    /// 缓存都在 <c>NCL/cache</c>，那里可以被整体删除。
    /// </summary>
    public static string UserDirectory => Path.Combine(DataDirectory, "user");

    public static string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>确保 <see cref="UserDirectory"/> 存在；失败只影响该目录的使用，不影响启动。</summary>
    public static void EnsureUserDirectory()
    {
        try
        {
            Directory.CreateDirectory(UserDirectory);
        }
        catch (Exception)
        {
            // 建不出来不影响启动；真正用到时再报错。
        }
    }

    public static string GetDefaultMinecraftDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        ".minecraft");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                var fallback = new AppSettings();
                fallback.Normalize();
                fallback.Save();
                return fallback;
            }

            var json = File.ReadAllText(SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            var hadAccounts = settings.OfflineAccounts is { Count: > 0 };
            var previousSelected = settings.SelectedOfflineAccount;
            settings.Normalize();
            if (!hadAccounts || !string.Equals(previousSelected, settings.SelectedOfflineAccount, StringComparison.Ordinal))
                settings.Save();
            return settings;
        }
        catch (Exception)
        {
            var fallback = new AppSettings();
            fallback.Normalize();
            return fallback;
        }
    }

    /// <summary>补齐字段、规范化路径并确保当前游戏目录在文件夹列表中。</summary>
    public void Normalize()
    {
        MinecraftDirectory = NormalizePath(MinecraftDirectory) ?? GetDefaultMinecraftDirectory();

        GameMirror = NormalizeMirror(GameMirror);
        ForgeMirror = NormalizeMirror(ForgeMirror);
        FabricMirror = NormalizeMirror(FabricMirror);
        NeoForgeMirror = NormalizeMirror(NeoForgeMirror);

        GameWindowWidth = Math.Clamp(GameWindowWidth, 320, 7680);
        GameWindowHeight = Math.Clamp(GameWindowHeight, 240, 4320);

        var directories = new List<string>();

        foreach (var path in GameDirectories ?? new List<string>())
        {
            var normalized = NormalizePath(path);
            if (normalized is null) continue;
            if (!directories.Any(item => string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase)))
                directories.Add(normalized);
        }

        if (!directories.Any(item => string.Equals(item, MinecraftDirectory, StringComparison.OrdinalIgnoreCase)))
            directories.Insert(0, MinecraftDirectory);

        GameDirectories = directories;

        var hiddenVersions = new List<string>();
        foreach (var path in HiddenVersions ?? new List<string>())
        {
            var normalized = NormalizePath(path);
            if (normalized is null) continue;
            if (!hiddenVersions.Any(item => string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase)))
                hiddenVersions.Add(normalized);
        }

        HiddenVersions = hiddenVersions;

        VersionIcons = NormalizeVersionMap(VersionIcons);

        var accounts = new List<string>();
        foreach (var account in OfflineAccounts ?? new List<string>())
        {
            var trimmed = account?.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (accounts.Any(item => string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))) continue;
            accounts.Add(trimmed);
        }

        if (accounts.Count == 0) accounts.Add(DefaultPlayerNames.Create());
        OfflineAccounts = accounts;

        SelectedOfflineAccount = accounts.FirstOrDefault(item =>
            string.Equals(item, SelectedOfflineAccount, StringComparison.OrdinalIgnoreCase)) ?? accounts[0];

        if (!Enum.IsDefined(typeof(LaunchTipFrequency), LaunchTipFrequency))
            LaunchTipFrequency = LaunchTipFrequency.Always;

        ThemeAccent = NormalizeAccent(ThemeAccent);
    }

    private static Dictionary<string, string> NormalizeVersionMap(Dictionary<string, string>? map)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in map ?? new Dictionary<string, string>())
        {
            var normalized = NormalizePath(key);
            if (normalized is null || string.IsNullOrWhiteSpace(value)) continue;
            result[normalized] = value;
        }

        return result;
    }

    /// <summary>主题色只接受 <c>#RRGGBB</c>；其他写法一律当作跟随系统。</summary>
    private static string? NormalizeAccent(string? accent)
    {
        if (accent is null) return null;

        var text = accent.Trim();
        if (text.Length != 7 || text[0] != '#') return null;

        for (var index = 1; index < text.Length; index++)
        {
            if (!Uri.IsHexDigit(text[index])) return null;
        }

        return text.ToUpperInvariant();
    }

    /// <summary>旧配置或手工编辑可能写入未定义的枚举值，回退到自动。</summary>
    private static DownloadMirror NormalizeMirror(DownloadMirror mirror)
        => Enum.IsDefined(typeof(DownloadMirror), mirror) ? mirror : DownloadMirror.Automatic;

    /// <summary>转为完整路径，并去掉目录末尾的斜杠（根目录除外）。</summary>
    public static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            var fullPath = Path.GetFullPath(path.Trim());
            var root = Path.GetPathRoot(fullPath);
            if (root is not null && fullPath.Length > root.Length)
                fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            return fullPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true,
            }));
        }
        catch (Exception)
        {
            // 配置写入失败不应打断启动流程。
        }
    }
}
