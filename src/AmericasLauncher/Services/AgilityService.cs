// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace AmericasLauncher.Services;

public static class AgilityService
{
    public const int SdkVersion = 620;

    private const string PackageVersion = "1.620.2";

    private const string PackageSha256 = "70489669c2bbeaf318b62d72b0ac3e753d521387bfc848c9763791c4e920bfcc";

    private static readonly string PackageUrl =
        $"https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/{PackageVersion}/microsoft.direct3d.d3d12.{PackageVersion}.nupkg";

    private static readonly string[] RuntimeDlls = ["D3D12Core.dll", "d3d12SDKLayers.dll"];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    private const string ExportsSource = """
        #![no_std]
        #![allow(non_upper_case_globals)]
        #[no_mangle]
        #[used]
        pub static D3D12SDKVersion: u32 = 620;
        #[no_mangle]
        #[used]
        pub static D3D12SDKPath: &[u8; 9] = &[0x2E, 0x5C, 0x44, 0x33, 0x44, 0x31, 0x32, 0x5C, 0x00];
        """;

    private static string WorkDir => Path.Combine(Paths.Root, "agility");

    public static bool Needed
    {
        get
        {
            var forced = Environment.GetEnvironmentVariable("AMERICAS_AGILITY");
            if (forced == "1") return true;
            if (forced == "0") return false;
            return OperatingSystem.IsWindows() && Environment.OSVersion.Version.Build < 22000;
        }
    }

    public static async Task<IReadOnlyDictionary<string, string?>?> BuildEnvironmentAsync(
        Action<string> log, string? sourceDir = null, CancellationToken ct = default)
    {
        if (!Needed) return null;
        if (sourceDir != null && SourceDefinesExports(sourceDir))
        {
            log("[ok] Windows 10: this runner exports the D3D12 Agility SDK symbols itself; the launcher adds nothing.");
            return null;
        }
        var obj = Path.Combine(WorkDir, $"agility-exports-{SdkVersion}.obj");
        if (!File.Exists(obj))
        {
            Directory.CreateDirectory(WorkDir);
            var source = Path.Combine(WorkDir, "agility-exports.rs");
            await File.WriteAllTextAsync(source, ExportsSource, ct);
            log("[..] Windows 10: making the D3D12 Agility SDK exports for the runner");
            var code = await ProcessRunner.RunAsync(
                "rustc",
                "+stable-x86_64-pc-windows-msvc --edition 2021 --crate-type=lib --emit=obj " +
                $"-C codegen-units=1 -C opt-level=1 -C panic=abort \"{source}\" -o \"{obj}\"",
                WorkDir, log, ct);
            if (code != 0 || !File.Exists(obj))
            {
                log("[!!] Could not make the Agility SDK exports: the runner is built without Windows 10 support.");
                return null;
            }
        }

        var flags = string.Join('\u001f',
            $"-Clink-arg={obj}",
            "-Clink-arg=/EXPORT:D3D12SDKVersion,DATA",
            "-Clink-arg=/EXPORT:D3D12SDKPath,DATA");
        log("[ok] Windows 10: the runner is built with the D3D12 Agility SDK exports");
        return new Dictionary<string, string?> { ["CARGO_ENCODED_RUSTFLAGS"] = flags };
    }

    public static async Task<bool> EnsureRuntimeAsync(string exePath, Action<string> log, CancellationToken ct = default)
    {
        if (!Needed) return true;
        var exported = ExportedSdkVersion(exePath);
        if (exported is { } version && version != SdkVersion)
            return await EnsureRunnerRuntimeAsync(exePath, log, ct);
        return await EnsurePinnedRuntimeAsync(exePath, log, ct);
    }

    internal static async Task<bool> EnsurePinnedRuntimeAsync(string exePath, Action<string> log, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(Path.GetDirectoryName(exePath)!, "D3D12");
            CheckDirectory(target);
            var missing = RuntimeDlls.Where(d => !Present(Path.Combine(target, d))).ToArray();
            if (missing.Length == 0) return true;

            using var package = await OpenPackageAsync(log, ct);
            using var zip = new ZipArchive(package, ZipArchiveMode.Read);
            CheckDirectory(target);
            Directory.CreateDirectory(target);
            var staged = new List<(string Temp, string Final)>();
            var added = new List<string>();
            try
            {
                foreach (var dll in missing)
                {
                    var entry = zip.GetEntry($"build/native/bin/x64/{dll}");
                    if (entry == null || entry.Length == 0) throw new InvalidDataException($"{dll} is missing from the package");
                    CheckDirectory(target);
                    var temp = Path.Combine(target, $".{Guid.NewGuid():N}.part");
                    await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                    staged.Add((temp, Path.Combine(target, dll)));
                    using var input = entry.Open();
                    await input.CopyToAsync(output, ct);
                    if (output.Length != entry.Length) throw new InvalidDataException($"Incomplete {dll}");
                }

                CheckDirectory(target);
                foreach (var (temp, final) in staged)
                {
                    ct.ThrowIfCancellationRequested();
                    File.Move(temp, final);
                    added.Add(final);
                }
                if (!RuntimeDlls.All(d => Present(Path.Combine(target, d))))
                    throw new IOException("The D3D12 runtime changed. Try again.");
            }
            catch
            {
                foreach (var path in added) TryDelete(path);
                throw;
            }
            finally
            {
                foreach (var (temp, _) in staged) TryDelete(temp);
            }

            log($"[ok] D3D12 Agility SDK {PackageVersion} installed in {target}");
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            log($"[!!] Could not install the D3D12 Agility SDK: {e.Message}");
            return false;
        }
    }

    private static void CheckDirectory(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.LinkTarget != null || File.Exists(dir.FullName) ||
                (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Cannot install through a file or linked folder: " + dir.FullName);
    }

    private static bool Present(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget != null || Directory.Exists(path) ||
            (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new IOException("Cannot replace a linked file or folder: " + path);
        if (file.Exists && file.Length == 0) throw new IOException("Empty runtime file: " + path);
        return file.Exists;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<FileStream?> OpenVerifiedAsync(string path, CancellationToken ct)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        try
        {
            if (await HashMatchesAsync(file, ct))
            {
                file.Position = 0;
                return file;
            }
        }
        catch { file.Dispose(); throw; }
        file.Dispose();
        return null;
    }

    private static async Task<bool> HashMatchesAsync(Stream stream, CancellationToken ct) =>
        string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)), PackageSha256, StringComparison.OrdinalIgnoreCase);

    private static async Task<FileStream> OpenPackageAsync(Action<string> log, CancellationToken ct)
    {
        CheckDirectory(WorkDir);
        Directory.CreateDirectory(WorkDir);
        var path = Path.Combine(WorkDir, $"microsoft.direct3d.d3d12.{PackageVersion}.nupkg");
        if (new FileInfo(path).LinkTarget != null || Directory.Exists(path))
            throw new IOException("Invalid package cache path: " + path);
        if (File.Exists(path) && await OpenVerifiedAsync(path, ct) is { } cached) return cached;

        log($"[..] Downloading the D3D12 Agility SDK {PackageVersion} (nuget.org)");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Http.Timeout);
        var token = timeout.Token;
        var owned = false;
        try
        {
            await using var body = await Http.GetStreamAsync(PackageUrl, token);
            CheckDirectory(WorkDir);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                owned = true;
                var buffer = new byte[81920];
                int count;
                while ((count = await body.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Length + count > 64L * 1024 * 1024) throw new InvalidDataException("The Agility SDK download is too large.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                }
                output.Position = 0;
                if (!await HashMatchesAsync(output, token)) throw new InvalidDataException("The Agility SDK package SHA-256 differs.");
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
            owned = false;
            return await OpenVerifiedAsync(path, ct) ?? throw new InvalidDataException("The cached Agility SDK package changed.");
        }
        finally { if (owned) TryDelete(temp); }
    }

    public static bool SourceDefinesExports(string sourceDir)
    {
        try
        {
            if (!Directory.Exists(sourceDir)) return false;
            var skip = new[] { "target", ".git", "node_modules", "docs", "tests" };
            var pending = new Stack<string>();
            pending.Push(sourceDir);
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (!skip.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                        (File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) pending.Push(sub);
                }
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is not (".rs" or ".c" or ".cc" or ".cpp" or ".h" or ".def")) continue;
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 4 * 1024 * 1024) continue;
                    if (File.ReadAllText(file).Contains("D3D12SDKVersion", StringComparison.Ordinal)) return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    public static int? ExportedSdkVersion(string exePath) => AgilityVersion.Read(exePath);

    public static async Task<bool> EnsureRunnerRuntimeAsync(string exePath, Action<string> log, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(exePath)!;
        var core = Path.Combine(dir, "D3D12", "D3D12Core.dll");
        if (File.Exists(core)) return true;
        try
        {
            log("[..] Windows 10: the runner asks for its own D3D12 runtime version; running its 'get-d3d12'");
            var code = await ProcessRunner.RunAsync(exePath, "get-d3d12", dir, log, ct);
            if (code == 0 && File.Exists(core)) return true;
            log("[!!] 'get-d3d12' did not finish. Run it yourself: " + exePath + " get-d3d12");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            log($"[!!] Could not run 'get-d3d12': {e.Message}");
        }
        return false;
    }

    public static void CopyRuntimeFolder(string fromExe, string toExe, Action<string> log)
    {
        try
        {
            var from = Path.Combine(Path.GetDirectoryName(fromExe)!, "D3D12");
            var to = Path.Combine(Path.GetDirectoryName(toExe)!, "D3D12");
            if (!File.Exists(Path.Combine(from, "D3D12Core.dll")) || File.Exists(Path.Combine(to, "D3D12Core.dll"))) return;
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
            log($"[ok] Windows 10: D3D12 runtime copied to {to}");
        }
        catch (Exception e)
        {
            log($"[!!] Could not copy the D3D12 runtime: {e.Message}");
        }
    }

    public static bool HasExports(string exePath) => ExportedSdkVersion(exePath).HasValue;
}
