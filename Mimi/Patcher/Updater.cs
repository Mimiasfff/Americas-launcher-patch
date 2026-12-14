using System.Diagnostics;
using System.Net.Http;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mimi;

enum UpdateKind { Windows, Linux, Arch }

sealed record PatcherRelease(Version Version, string Tag, string Name, long Size, byte[] Hash, UpdateKind Kind)
{
    const string Repo = "Mimiasfff/Americas-launcher-patch";
    const long Limit = 256L * 1024 * 1024;
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(5) };
    static readonly Regex TagPattern = new(@"^v?([0-9]+\.[0-9]+\.[0-9]+)\z", RegexOptions.CultureInvariant);
    static string Executable => Environment.ProcessPath ?? throw new IOException("Cannot locate this patcher.");
    public static UpdateKind Platform => OperatingSystem.IsWindows() ? UpdateKind.Windows :
        Executable == "/opt/mimi-patcher/mimi-patcher" ? UpdateKind.Arch : UpdateKind.Linux;

    static PatcherRelease()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("Mimi-Patcher");
    }

    public static async Task<PatcherRelease?> Latest(string current, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await Client.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024).WaitAsync(timeout.Token);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
        return Parse(json.RootElement, Version.Parse(current), Platform);
    }

    internal static PatcherRelease? Parse(JsonElement release, Version current, UpdateKind kind)
    {
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        var match = TagPattern.Match(tag);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version))
            throw new InvalidDataException("The latest GitHub release has an invalid version tag.");
        if (version <= current) return null;
        string number = Regex.Escape(version.ToString());
        string pattern = kind switch
        {
            UpdateKind.Windows => @"^Mimi[.']s[. ]Americas[. ]Launcher[. ]Patcher\.exe\z",
            UpdateKind.Linux => $@"^Mimi-Patcher-{number}-linux-x64\.tar\.gz\z",
            _ => $@"^mimi-americas-launcher-patcher-bin-{number}-[0-9]+-x86_64\.pkg\.tar\.zst\z"
        };
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (!Regex.IsMatch(name, pattern, RegexOptions.CultureInvariant)) continue;
            long size = asset.GetProperty("size").GetInt64();
            string? digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (size <= 0 || size > Limit || digest == null || !Regex.IsMatch(digest, @"^sha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("GitHub has no usable size or SHA-256 for this update.");
            return new(version, tag, name, size, Convert.FromHexString(digest[7..]), kind);
        }
        throw new InvalidDataException($"Release {tag} has no matching patcher for this platform yet.");
    }

    internal async Task VerifyDownload(Stream input, Stream output, IProgress<int>? progress, CancellationToken token)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[131072];
        long total = 0;
        int last = -1;
        while (true)
        {
            int n = await input.ReadAsync(buffer, token);
            if (n == 0) break;
            total += n;
            if (total > Size) throw new InvalidDataException("Update exceeds its published size.");
            sha.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), token);
            int percent = (int)(100 * total / Size);
            if (last != percent) progress?.Report(last = percent);
        }
        if (total != Size || !sha.GetHashAndReset().SequenceEqual(Hash))
            throw new InvalidDataException("The download failed its SHA-256 or size check. Update cancelled.");
        await output.FlushAsync(token);
        output.Position = 0;
    }

    internal void Extract(Stream archive, Stream output)
    {
        using var gzip = new GZipStream(archive, CompressionMode.Decompress, true);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } file)
        {
            if (file.Name != $"Mimi-Patcher-{Version}-linux-x64/mimi-patcher") continue;
            if (file.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) ||
                file.Length <= 0 || file.Length > Limit || file.DataStream == null) break;
            file.DataStream.CopyTo(output);
            if (output.Length == file.Length) return;
            break;
        }
        throw new InvalidDataException("The Linux archive is missing its patcher executable.");
    }

    public async Task<string?> Install(IProgress<int> progress, CancellationToken token)
    {
        string exe = Executable;
        if (Kind != Platform || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use the published patcher to install updates.");
        var temp = Directory.CreateTempSubdirectory("mimi-update-");
        string download = Path.Combine(temp.FullName, Name);
        string stage = exe + "." + Guid.NewGuid().ToString("N") + (OperatingSystem.IsWindows() ? ".new.exe" : ".new");
        bool keep = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var url = $"https://github.com/{Repo}/releases/download/{Tag}/{Uri.EscapeDataString(Name)}";
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("A secure download is required.");
            await using (var file = new FileStream(download, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, true))
            {
                using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                await VerifyDownload(input, file, progress, timeout.Token);
                if (Kind == UpdateKind.Arch)
                {
                    keep = true;
                    return download;
                }
                using var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                if (Kind == UpdateKind.Linux) Extract(file, output);
                else await file.CopyToAsync(output, timeout.Token);
                output.Flush(true);
            }
            if (Kind == UpdateKind.Windows)
            {
                var info = FileVersionInfo.GetVersionInfo(stage);
                if (info.ProductName != "Mimi's Americas Launcher Patcher" ||
                    !System.Version.TryParse(info.ProductVersion?.Split('+')[0], out var product) || product != Version)
                    throw new InvalidDataException("The downloaded patcher does not match the release tag.");
            }
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(stage, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            await CheckStartup(stage, token);
            token.ThrowIfCancellationRequested();
            using var child = new Process
            {
                StartInfo = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false }
            };
            Replace(exe, stage, _ =>
            {
                if (!child.Start()) throw new IOException("Could not start the new patcher.");
            });
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(stage)) File.Delete(stage);
                if (!keep) temp.Delete(true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    async Task CheckStartup(string stage, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var probe = Process.Start(new ProcessStartInfo(stage, "--patcher-version")
        {
            WorkingDirectory = Path.GetDirectoryName(stage)!, UseShellExecute = false,
            RedirectStandardOutput = true, CreateNoWindow = true
        }) ?? throw new IOException("Could not start the downloaded patcher.");
        try
        {
            string? reported = await probe.StandardOutput.ReadLineAsync(timeout.Token);
            await probe.WaitForExitAsync(timeout.Token);
            if (probe.ExitCode != 0 || reported != Version.ToString())
                throw new InvalidDataException("The downloaded patcher did not report the expected version.");
        }
        finally
        {
            if (!probe.HasExited) probe.Kill();
        }
    }

    internal static void Replace(string exe, string stage, Action<string> start)
    {
        string backup = exe + ".previous";
        if (File.Exists(backup) || Directory.Exists(backup)) backup += "." + Guid.NewGuid().ToString("N");
        File.Move(exe, backup);
        try
        {
            File.Move(stage, exe);
            try { start(exe); }
            catch
            {
                File.Move(exe, stage);
                throw;
            }
        }
        catch
        {
            File.Move(backup, exe);
            throw;
        }
    }
}
