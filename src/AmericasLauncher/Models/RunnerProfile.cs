// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace AmericasLauncher.Models;

public enum RunnerHealthState
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    Broken,
    Installed
}

public sealed class Dependency
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    [JsonPropertyName("wingetId")] public string WingetId { get; set; } = "";

    [JsonPropertyName("check")] public string Check { get; set; } = "";

    [JsonPropertyName("wingetOverride")] public string? WingetOverride { get; set; }
}

public sealed class RecommendedSetting
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("desc")] public string Description { get; set; } = "";
}

public sealed class RecommendedPreset
{
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";

    [JsonPropertyName("args")] public string Args { get; set; } = "";

    [JsonPropertyName("env")] public List<RecommendedSetting> Env { get; set; } = new();
}

public sealed class RunnerProfile : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private RunnerHealthState _healthState = RunnerHealthState.NotInstalled;

    [JsonIgnore]
    public RunnerHealthState HealthState
    {
        get => _healthState;
        set
        {
            if (_healthState == value) return;
            _healthState = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HealthState)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusColor)));
        }
    }

    [JsonIgnore]
    public string StatusColor => HealthState switch
    {
        RunnerHealthState.Installed => "#94A3B8",
        RunnerHealthState.UpToDate => "#4ADE80",
        RunnerHealthState.Broken => "#F87171",
        RunnerHealthState.UpdateAvailable => "#F0C850",
        _ => "#0F172A"
    };
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    private string _name = "";

    [JsonPropertyName("name")]
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    [JsonIgnore]
    public bool IsCustom => Id.StartsWith("custom", StringComparison.OrdinalIgnoreCase);
    private bool _isFavorite;

    [JsonIgnore]
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
        }
    }

    public const string AddCustomItemId = "__add_custom";

    [JsonIgnore] public bool IsAddItem => Id == AddCustomItemId;

    [JsonIgnore] public bool IsPageRunner => Id.Equals("nvidia", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("foxhound", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("revictory", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("minixs", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore] public string Author { get; set; } = "";

    [JsonPropertyName("isNew")] public bool IsNew { get; set; }
    [JsonPropertyName("gitUrl")] public string GitUrl { get; set; } = "";
    [JsonPropertyName("branch")] public string? Branch { get; set; }
    [JsonPropertyName("dependencies")] public List<Dependency> Dependencies { get; set; } = new();

    [JsonPropertyName("buildCommands")] public List<string> BuildCommands { get; set; } = new();

    [JsonPropertyName("exe")] public string Exe { get; set; } = "";

    [JsonPropertyName("recommended")] public Dictionary<string, RecommendedPreset> Recommended { get; set; } = new();

    public RecommendedPreset? PresetFor(string gpu) =>
        Recommended.TryGetValue(gpu, out var p) ? p : Recommended.TryGetValue("both", out var b) ? b : null;

    [JsonIgnore] public string DefaultGpu =>
        (Notes ?? "").Contains("Nvidia", StringComparison.OrdinalIgnoreCase) ? "nvidia" : "amd";
   
    [JsonPropertyName("launchArgs")] public string LaunchArgs { get; set; } = "";

    [JsonIgnore] public bool SupportsConsole => UsesConsoleEnv || LaunchArgs.Contains("--execute");

    [JsonIgnore] public bool UsesConsoleEnv => string.Equals(Id, "xcl", StringComparison.OrdinalIgnoreCase);

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    public override string ToString() => Name;
}
