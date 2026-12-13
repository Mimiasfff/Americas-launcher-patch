// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

public sealed class LaunchService
{
    internal static void ApplyVodkaResolution(Dictionary<string, string?> env, string resolution)
    {
        if (resolution == "default" || env.ContainsKey("LARP_RESOLUTION")) return;
        if (resolution == "ultrawide") env.TryAdd("LARP_ULTRAWIDE", "1");
        else env["LARP_RESOLUTION"] = resolution;
    }

    public async Task<Process> Launch(
        RunnerProfile p, string gameFolder, string gameExe, Action<string> log,
        Action? onExited = null, CancellationToken ct = default,
        RunnerLaunchOptions? options = null, string consoleMode = "x", string gpu = "amd", bool useRecommended = true,
        string resolution = "default", Action<RunProblem>? onProblem = null)
    {
        if (!RunnerService.UsesRelease(p) && await RunnerService.CustomSourceProblemAsync(p, ct) is { } problem)
            throw new InvalidOperationException(problem);
        var exe = RunnerService.ExePath(p);
        if (!File.Exists(exe)) throw new FileNotFoundException($"{p.Name} is not installed yet.", exe);
        if (!Directory.Exists(gameFolder)) throw new DirectoryNotFoundException("Game folder not found: " + gameFolder);
        if (!File.Exists(gameExe)) throw new FileNotFoundException("Game exe not found.", gameExe);

        var workDir = Path.GetDirectoryName(exe)!;

        if (AgilityService.Needed)
        {
            if (AgilityService.HasExports(exe))
                await AgilityService.EnsureRuntimeAsync(exe, log, ct);
            else
                log("WARNING: Windows 10 and this runner was built without the D3D12 Agility SDK: it will likely fail " +
                    "with \"the device supports SM 0x65 only\". Press Install / Update (or Build) to build it again.");
        }

        var applyRecommended = useRecommended && gpu != "off" && !string.Equals(p.Id, "nvidia", StringComparison.OrdinalIgnoreCase);
        var preset = applyRecommended ? p.PresetFor(gpu) : null;
        var runDir = RunnerService.RunDir(p);
        var linked = RunnerService.LinkedExe(p) != null;
        var userOptions = options;
        var merged = new RunnerLaunchOptions();
        if (preset != null)
        {
            foreach (var e in preset.Env)
            {
                var value = e.Value;
                if (linked && value.StartsWith("{sourceDir}", StringComparison.OrdinalIgnoreCase))
                {
                    value = value.Replace(@"{sourceDir}\target\release", workDir).Replace("{sourceDir}", runDir);
                    if (!File.Exists(value) && !Directory.Exists(value)) continue;
                }
                merged.Env[e.Name] = value;
            }
            merged.ExtraArgs = preset.Args ?? "";
        }
        if (options != null)
        {
            foreach (var (name, value) in options.Env) merged.Env[name] = value;
            if (!string.IsNullOrWhiteSpace(options.ExtraArgs))
                merged.ExtraArgs = (merged.ExtraArgs + " " + options.ExtraArgs).Trim();
        }
        options = merged;

        var env = LaunchOptionsService.ResolveEnv(options, runDir, gameFolder, gameExe, log);
        if (p.Id == "vodka") ApplyVodkaResolution(env, resolution);
        if (!env.ContainsKey("VICTORY_NO_WATCHDOG"))
            env["VICTORY_NO_WATCHDOG"] = "1";
        if (p.Id == "vodka" && (Paths.IsPortable || !string.IsNullOrWhiteSpace(RunnerService.VodkaRoot)))
        {
            if (!env.ContainsKey("LARP_CACHE_DIR")) env["LARP_CACHE_DIR"] = Path.Combine(RunnerService.VodkaRootDirectory, "cache");
            if (!env.ContainsKey("LARP_DATA_DIR")) env["LARP_DATA_DIR"] = Path.Combine(RunnerService.VodkaRootDirectory, "data");
        }
        if (p.Id == "vodka") UseLocalVodkaShaders(workDir, env, log);
        if (p.Id == "vodka" && !env.ContainsKey("LARP_MODS_DIR"))
            env["LARP_MODS_DIR"] = RunnerService.VodkaModsDirectory;
        if ((Paths.IsPortable || !string.IsNullOrWhiteSpace(RunnerService.CustomCacheRoot)) && !env.ContainsKey("VICTORY_CACHE_DIR"))
            env["VICTORY_CACHE_DIR"] = RunnerService.PipelineCacheDir;
        if (preset != null)
            log($"Recommended settings: {p.Name} / {(gpu == "nvidia" ? "Nvidia" : gpu == "amd" ? "AMD" : "any card")} ({preset.Env.Count} variable(s)" +
                (string.IsNullOrWhiteSpace(preset.Args) ? "" : $", arguments: {preset.Args}") + ")");
        else if (!useRecommended)
            log("Recommended settings are turned off (Settings).");
        if (userOptions is { IsEmpty: false })
            log($"Your launch options for {p.Name}: {userOptions.Env.Count} environment variable(s)" +
                (string.IsNullOrWhiteSpace(userOptions.ExtraArgs) ? "" : $", extra arguments: {userOptions.ExtraArgs.Trim()}"));

        ct.ThrowIfCancellationRequested();
        var args = FormatArgs(LaunchOptionsService.ComposeArgs(p.LaunchArgs, options), gameFolder, gameExe);
        var envConsole = (p.UsesConsoleEnv && consoleMode != "off")
            ? (consoleMode == "s" ? "lockhart" : "anaconda")
            : null;
        if (p.SupportsConsole && !p.UsesConsoleEnv && consoleMode != "off")
            args += consoleMode == "s" ? " --console series-s" : " --console series-x";
        if (p.SupportsConsole)
            log($"Console: {(consoleMode == "off" ? "OFF" : consoleMode == "s" ? "Xbox Series S" : "Xbox Series X")}");
        log($"> {args}");

        Directory.CreateDirectory(Path.GetDirectoryName(GameLogPath)!);
        try { File.WriteAllText(GameLogPath, ""); } catch {   }

        var psi = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = "/d /c \"\"%AL_EXE%\" %AL_ARGS% >>\"%AL_LOG%\" 2>&1\"",
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true
        };
        LaunchOptionsService.Apply(psi.Environment, env);
        psi.Environment["AL_EXE"] = exe;
        psi.Environment["AL_ARGS"] = args;
        psi.Environment["AL_LOG"] = GameLogPath;
        if (envConsole != null) psi.Environment["XCL_DEVICE_TYPE"] = envConsole;

        var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("Failed to start the process.");
        }
        catch
        {
            process.Dispose();
            throw;
        }

        var diagnosis = new RunDiagnosis(gameExe);
        _ = Task.Run(() => FollowGameAsync(process, diagnosis, log, onExited, onProblem, ct));
        return process;
    }

    public static string GameLogPath => Path.Combine(Paths.Root, "logs", "game.log");

    private static async Task FollowGameAsync(Process process, RunDiagnosis diagnosis, Action<string> log,
        Action? onExited, Action<RunProblem>? onProblem, CancellationToken stopped)
    {
        using var stop = new CancellationTokenSource();
        var tail = TailAsync(GameLogPath, line =>
        {
            log(line);
            diagnosis.Watch(line);
        }, stop.Token);
        try
        {
            await process.WaitForExitAsync();
            stop.Cancel();
            try { await tail.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (TimeoutException) {   }
            log($"Process exited with code {process.ExitCode}.");
            if (!stopped.IsCancellationRequested && diagnosis.Finish(process.ExitCode) is { } problem)
                onProblem?.Invoke(problem);
        }
        catch {   }
        finally
        {
            stop.Cancel();
            try { onExited?.Invoke(); }
            catch {   }
        }
    }

    private static async Task TailAsync(string path, Action<string> log, CancellationToken stop)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line != null) { log(line); continue; }
                if (stop.IsCancellationRequested) break;
                try { await Task.Delay(250, stop); } catch (OperationCanceledException) { }
            }
        }
        catch {   }
    }

    private static void UseLocalVodkaShaders(string workDir, IDictionary<string, string?> env, Action<string> log)
    {
        const string key = "LARP_SHADER_REPLACE";
        if (env.ContainsKey(key) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key))) return;
        var target = Directory.GetParent(workDir);
        if (target?.Parent == null || !target.Name.Equals("target", StringComparison.OrdinalIgnoreCase)) return;
        const string name = "shader-replace";
        var fallback = Path.Combine(target.FullName, name);
        if (Directory.Exists(Path.Combine(workDir, name)) || Directory.Exists(Path.Combine(target.Parent.FullName, name))
            || !Directory.Exists(fallback)) return;
        try
        {
            if (!Directory.EnumerateFiles(fallback, "*.dxil").Any()) return;
            env[key] = fallback;
            log("Using replacement shaders from " + fallback);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("Could not check Vodka's replacement shaders: " + ex.Message);
        }
    }

    private static string FormatArgs(string template, string gameFolder, string gameExe) =>
        template
            .Replace("{gameFolder}", gameFolder.TrimEnd('\\', '/'))
            .Replace("{gameExe}", gameExe);
}
