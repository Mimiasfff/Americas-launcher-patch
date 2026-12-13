// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Models;

public sealed class RunnerLaunchOptions
{
    private Dictionary<string, string> _env = new(StringComparer.OrdinalIgnoreCase);
    private string _extraArgs = "";

    public Dictionary<string, string> Env { get => _env; set => _env = value ?? new(StringComparer.OrdinalIgnoreCase); }

    public string ExtraArgs { get => _extraArgs; set => _extraArgs = value ?? ""; }

    public bool IsEmpty => Env.Count == 0 && string.IsNullOrWhiteSpace(ExtraArgs);
}
