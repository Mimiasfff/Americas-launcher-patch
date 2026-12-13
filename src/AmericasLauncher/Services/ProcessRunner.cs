// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Text;

namespace AmericasLauncher.Services;

public static class ProcessRunner
{
    public static void NoGitPrompts(IDictionary<string, string?> env)
    {
        env["GIT_TERMINAL_PROMPT"] = "0";
        env["GCM_INTERACTIVE"] = "never";
        env["GIT_ASKPASS"] = "echo";
        env["SSH_ASKPASS"] = "echo";
        var keep = 0;
        if (env.TryGetValue("GIT_CONFIG_COUNT", out var raw) && int.TryParse(raw, out var count) && count <= env.Count)
        {
            for (var i = 0; i < count; i++)
            {
                if (!env.TryGetValue($"GIT_CONFIG_KEY_{i}", out var key) || key == null || !IsGitNetworkSetting(key)
                    || !env.TryGetValue($"GIT_CONFIG_VALUE_{i}", out var value) || value == null) continue;
                env[$"GIT_CONFIG_KEY_{keep}"] = key;
                env[$"GIT_CONFIG_VALUE_{keep}"] = value;
                keep++;
            }
        }
        env[$"GIT_CONFIG_KEY_{keep}"] = "credential.helper";
        env[$"GIT_CONFIG_VALUE_{keep}"] = "";
        env["GIT_CONFIG_COUNT"] = (keep + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        env["GIT_CONFIG_NOSYSTEM"] = "1";
        env["GIT_CONFIG_GLOBAL"] = EmptyGitConfigFile();
    }

    public static string EmptyGitConfigFile(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmericasLauncher", "git");
        var file = Path.Combine(folder, "empty.gitconfig");
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length != 0)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(file, []);
            }
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "NUL";
        }
    }

    private static bool IsGitNetworkSetting(string key) =>
        key.StartsWith("http.", StringComparison.OrdinalIgnoreCase)
        && key[(key.LastIndexOf('.') + 1)..].ToLowerInvariant() is "proxy" or "sslcainfo" or "sslcapath" or "proxysslcainfo" or "proxysslcapath";

    public static void CleanPath(IDictionary<string, string?> env)
    {
        var key = env.Keys.FirstOrDefault(k => string.Equals(k, "PATH", StringComparison.OrdinalIgnoreCase));
        if (key == null || env[key] is not { } path || !path.Contains('"')) return;
        env[key] = CleanPathValue(path);
    }

    public static string CleanPathValue(string path) =>
        string.Join(';', path.Split(';').Select(entry => entry.Replace("\"", "").Trim()).Where(entry => entry.Length > 0));

    public static int QuotedPathEntries() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Count(entry => entry.Contains('"'));

    public static async Task<int> RunAsync(
        string fileName, string arguments, string? workingDirectory,
        Action<string> log, CancellationToken ct = default,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        if (GitInstallation.IsGit(fileName))
        {
            var git = await GitInstallation.FindAsync(ct);
            if (git == null)
            {
                log("[!!] Git is unavailable. Install Git for Windows and try again.");
                return -1;
            }
            fileName = git;
        }
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        if (environment != null) LaunchOptionsService.Apply(psi.Environment, environment);
        NoGitPrompts(psi.Environment);
        CleanPath(psi.Environment);

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) log(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) log(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch {   }
            throw;
        }
        return process.ExitCode;
    }

    public static async Task<string> RunAndCaptureAsync(
        string fileName, string arguments, string? workingDirectory,
        CancellationToken ct = default)
    {
        if (GitInstallation.IsGit(fileName))
        {
            var git = await GitInstallation.FindAsync(ct);
            if (git == null) return string.Empty;
            fileName = git;
        }
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        NoGitPrompts(psi.Environment);
        CleanPath(psi.Environment);

        try
        {
            using var process = new Process { StartInfo = psi };
            var sb = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0 ? sb.ToString() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static async Task<int> RunInteractiveAsync(
        string fileName, string arguments, string? workingDirectory,
        Action<string> log, Action<Action<string>?> setInputSender,
        CancellationToken ct = default,
        IReadOnlyDictionary<string, string?>? environment = null,
        bool closeInput = false,
        Action<string>? partial = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        if (environment != null) LaunchOptionsService.Apply(psi.Environment, environment);
        NoGitPrompts(psi.Environment);
        CleanPath(psi.Environment);

        using var process = new Process { StartInfo = psi };
        process.Start();

        var pumps = new[]
        {
            Task.Run(() => PumpAsync(process.StandardOutput, log, partial)),
            Task.Run(() => PumpAsync(process.StandardError, log))
        };

        if (closeInput)
        {
            try { process.StandardInput.Close(); } catch {   }
        }
        else
        {
            setInputSender(text =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.StandardInput.WriteLine(text);
                        process.StandardInput.Flush();
                    }
                }
                catch {   }
            });
        }

        try
        {
            await process.WaitForExitAsync(ct);
            await Task.WhenAny(Task.WhenAll(pumps), Task.Delay(2000, CancellationToken.None));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch {   }
            throw;
        }
        finally
        {
            if (!closeInput) setInputSender(null);
        }
        return process.ExitCode;
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> log, Action<string>? partial = null)
    {
        var line = new StringBuilder();
        var buffer = new char[1024];
        var lastProgress = DateTime.MinValue;
        var lastShown = "";
        var pendingCr = false;

        static string Tidy(string text, out string plain)
        {
            text = text.Trim();
            plain = TerminalText.StripControlSequences(text).Trim();
            var m = System.Text.RegularExpressions.Regex.Match(plain, @"^#+\s*([0-9.]+)%$");
            return m.Success ? $"download: {m.Groups[1].Value}%" : text;
        }

        void Progress()
        {
            var text = Tidy(line.ToString(), out var plain);
            line.Clear();
            if (plain.Length == 0 || plain == lastShown) return;
            if (DateTime.UtcNow - lastProgress < TimeSpan.FromSeconds(1)) return;
            lastProgress = DateTime.UtcNow;
            lastShown = plain;
            log("    " + text);
        }

        void EndLine()
        {
            log(Tidy(line.ToString(), out _));
            line.Clear();
            lastShown = "";
        }

        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    var c = buffer[i];
                    if (pendingCr)
                    {
                        pendingCr = false;
                        if (c == '\n') { EndLine(); continue; }
                        Progress();
                    }
                    if (c == '\r') pendingCr = true;
                    else if (c == '\n') EndLine();
                    else line.Append(c);
                }
                if (partial != null && line.Length > 0) partial(line.ToString());
            }
            if (line.Length > 0) log(Tidy(line.ToString(), out _));
        }
        catch {   }
    }
}
