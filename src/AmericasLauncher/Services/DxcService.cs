// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;

namespace AmericasLauncher.Services;

public static class DxcService
{
    private static string KitsBin => Path.Combine(DependencyService.WindowsKitsRoot(), "bin");

    public static async Task<string?> FindCompatibleAsync(Action<string> log, CancellationToken ct)
    {
        var dxc = await FirstCompatibleAsync(ct);
        if (dxc != null) { log($"[ok] Shader compiler: {dxc}"); return dxc; }

        log("[..] No installed shader compiler (dxc.exe) accepts HLSL 2021. Installing Windows SDK 10.0.22621 (it includes one)...");
        try
        {
            await ProcessRunner.RunAsync("winget",
                "install --id Microsoft.WindowsSDK.10.0.22621 --exact --accept-package-agreements --accept-source-agreements --silent",
                null, log, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log("[!!] winget could not install the Windows SDK: " + ex.Message);
        }

        dxc = await FirstCompatibleAsync(ct);
        if (dxc != null) { log($"[ok] Shader compiler: {dxc}"); return dxc; }
        log("[!!] No shader compiler that accepts HLSL 2021 is available. Install the Windows SDK 10.0.22621 (or newer) and try again.");
        return null;
    }

    private static List<string> Candidates()
    {
        var list = new List<string>();
        try
        {
            if (Directory.Exists(KitsBin))
            {
                list.AddRange(Directory.EnumerateDirectories(KitsBin)
                    .Select(v => (Dir: v, Version: Version.TryParse(Path.GetFileName(v), out var ver) ? ver : new Version(0, 0)))
                    .OrderByDescending(v => v.Version)
                    .Select(v => Path.Combine(v.Dir, "x64", "dxc.exe"))
                    .Where(File.Exists));
            }
        }
        catch {   }
        list.Add("dxc");
        return list;
    }

    private static async Task<string?> FirstCompatibleAsync(CancellationToken ct)
    {
        foreach (var dxc in Candidates())
        {
            if (await SupportsHlsl2021Async(dxc, ct)) return dxc;
        }
        return null;
    }

    private static async Task<bool> SupportsHlsl2021Async(string dxc, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "AmericasLauncher-dxc");
        try
        {
            Directory.CreateDirectory(dir);
            var source = Path.Combine(dir, "probe.hlsl");
            var output = Path.Combine(dir, "probe.dxil");
            await File.WriteAllTextAsync(source, "[numthreads(1,1,1)] void main() { }\n", ct);
            var psi = new ProcessStartInfo(dxc, $"-nologo -T cs_6_0 -E main -HV 2021 \"{source}\" -Fo \"{output}\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var drain = Task.WhenAll(proc.StandardOutput.ReadToEndAsync(), proc.StandardError.ReadToEndAsync());
            await proc.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(30), ct);
            await drain;
            return proc.ExitCode == 0;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
        finally
        {
            try { Directory.Delete(dir, true); } catch {   }
        }
    }
}

public static class VodkaShaderFix
{
    private static readonly System.Text.RegularExpressions.Regex Declaration =
        new(@"ByteAddressBuffer\s+matrix\s*=", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex Name =
        new(@"\bmatrix\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static int Apply(string sourceDir, Action<string> log)
    {
        var replace = Path.Combine(sourceDir, "shaders", "replace");
        if (!Directory.Exists(replace)) return 0;
        var changed = 0;
        foreach (var file in Directory.EnumerateFiles(replace, "*.hlsl"))
        {
            var text = File.ReadAllText(file);
            if (!Declaration.IsMatch(text)) continue;
            File.WriteAllText(file, Name.Replace(text, "mtx"));
            changed++;
        }
        if (changed > 0)
            log($"[..] Renamed the HLSL variable 'matrix' to 'mtx' in {changed} replacement shader(s) (HLSL reserves 'matrix').");
        return changed;
    }
}
