// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Models;

public sealed record LauncherCheck(DateTimeOffset CheckedAt, string Version, bool UpdateAvailable)
{
    public bool CanReuse(DateTimeOffset now, string version, bool autoUpdate) =>
        Version == version && now >= CheckedAt && now - CheckedAt < TimeSpan.FromHours(10)
        && !(UpdateAvailable && autoUpdate);
}

public sealed class AppConfig
{
    public string NvidiaFolder { get; set; } = "";

    public string FoxHoundTag { get; set; } = "";
    public string ReVIctoryTag { get; set; } = "";
    public string CnfTag { get; set; } = "";
    public string CnfCommunityTag { get; set; } = "";
    public LarpCityHdr? CommunityHdr { get; set; }
    public string CnfAmdTag { get; set; } = "";
    public string CnfGimzzyTag { get; set; } = "";
    public List<string> CnfConfigurePending { get; set; } = new();
    public string CnfFixTag { get; set; } = "";
    public string CnfFolder { get; set; } = "";
    public string CnfCommunityFolder { get; set; } = "";
    public string CnfAmdFolder { get; set; } = "";
    public string CnfSelected { get; set; } = "";

    public bool SidebarCollapsed { get; set; }
    public List<string> SeenNewTags { get; set; } = new();

    public bool LaunchMenuCollapsed { get; set; }
    public string ReVIctoryFolder { get; set; } = "";

    public string MiniXsFolder { get; set; } = "";

    public string MiniXsLinkedDir { get; set; } = "";

    public Dictionary<string, string> LinkedRunners { get; set; } = new();
    public string FoxHoundFolder { get; set; } = "";

    public string NvidiaTag { get; set; } = "";



    public Dictionary<string, string> CustomRunnerNames { get; set; } = new();

    public List<string> AddedCustomRunners { get; set; } = new();

    public List<string> FavoriteRunnerIds { get; set; } = new();

    public string OneClickRunnerId { get; set; } = "";

    public string GameFolder { get; set; } = "";
    public string GameExe { get; set; } = "";

    public bool GameSearchDone { get; set; }
    public string SelectedRunnerId { get; set; } = "nvidia";
    public bool UseRecommended { get; set; } = true;
    public bool AutoUpdate { get; set; } = false;
    public bool LimitStartupChecks { get; set; }
    public LauncherCheck? LastLauncherCheck { get; set; }

    public bool DiscordRpcEnabled { get; set; } = true;
    public bool DiscordRpcShowBuild { get; set; } = true;
    public bool ShowPreLaunchTips { get; set; } = true;
    public bool SteamShowGameName { get; set; }
    public string SteamGameName { get; set; } = "Grand Theft Auto 6";

    public bool EnableControllerNavigation { get; set; } = true;

    public string Language { get; set; } = "en";

    public double UiScale { get; set; } = 100;
    public bool StartMaximized { get; set; }

    public bool ReviewBeforeBuild { get; set; } = true;
    public string? PendingUpdateNotes { get; set; }
    public string? PendingUpdateVersion { get; set; }
    public string CustomRunnersDir { get; set; } = "";
    public string CustomCacheDir { get; set; } = "";
    public string VodkaRoot { get; set; } = "";
    public string CustomRunnerGitUrl { get; set; } = "";
    public string OneClickCnfConsole { get; set; } = "";
    public string CnfCommunityPlatform { get; set; } = "Windows-Nvidia";
    public string CustomRunner2GitUrl { get; set; } = "";
    public string CustomRunner3GitUrl { get; set; } = "";

    public Dictionary<string, bool> SeriesS { get; set; } = new();

    public Dictionary<string, string> ConsoleMode { get; set; } = new();

    public Dictionary<string, string> Resolution { get; set; } = new();

    public Dictionary<string, string> RunnerGpu { get; set; } = new();

    public Dictionary<string, string> InstalledVersions { get; set; } = new();

    public Dictionary<string, string> AutoSaveInstalled { get; set; } = new();

    public bool SaveBackupAuto { get; set; } = true;

    public int SaveBackupIntervalMinutes { get; set; } = 10;

    public string SaveBackupPick { get; set; } = "progress";

    public List<string> SaveBackupFolders { get; set; } = new();

    public Dictionary<string, string> WorldSmithInstalled { get; set; } = new();
    public Dictionary<string, string> MfgUnlockerInstalled { get; set; } = new();

    public Dictionary<string, string> AchievementsInstalled { get; set; } = new();

    public Dictionary<string, string> RadioInstalled { get; set; } = new();

    public Dictionary<string, PlayTimeEntry> PlayTime { get; set; } = new();
}

public sealed class PlayTimeEntry
{
    public string Name { get; set; } = "";
    public long Seconds { get; set; }
    public DateTime? LastPlayed { get; set; }
}
