// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace AmericasLauncher.Services;

public static class ReleaseDownload
{
    public static async Task DownloadAsync(HttpClient http, string url, string file,
        Action<long, long?>? progress = null, CancellationToken ct = default)
    {
        var part = file + ".part";
        try
        {
            using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength;
                await using var input = await resp.Content.ReadAsStreamAsync(ct);
                await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                if (progress == null)
                {
                    await input.CopyToAsync(output, ct);
                }
                else
                {
                    var buffer = new byte[1 << 16];
                    long read = 0;
                    int n;
                    while ((n = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, n), ct);
                        read += n;
                        progress(read, total);
                    }
                }
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
        }
    }

    public static void UnpackInto(string zip, string root, Func<string, bool> isRoot, string notFound,
        Func<string, bool>? keepFromOld = null)
    {
        var staging = root + ".new." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        var carried = new List<string>();
        try
        {
            ZipFile.ExtractToDirectory(zip, staging, overwriteFiles: true);

            if (!isRoot(staging))
            {
                var inner = Directory.GetDirectories(staging).FirstOrDefault(isRoot)
                            ?? throw new InvalidOperationException(notFound);
                foreach (var entry in Directory.GetFileSystemEntries(inner))
                    Directory.Move(entry, Path.Combine(staging, Path.GetFileName(entry)));
                Directory.Delete(inner);
            }

            if (keepFromOld != null) KeepFromOld(root, staging, keepFromOld, carried);
            FolderSwap.Replace(staging, root, ".old", keepAside: false);
        }
        catch (Exception error)
        {
            try
            {
                foreach (var name in carried)
                    Directory.Move(Path.Combine(staging, name), Path.Combine(root, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("The release was not installed and some of your files could not be put back. " +
                                      "They are in " + staging, new AggregateException(error, ex));
            }
            try { if (Directory.Exists(staging)) RunnerService.DeleteDirectorySafe(staging); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {   }
            throw;
        }
    }

    private static void KeepFromOld(string oldRoot, string newRoot, Func<string, bool> keep, List<string> moved)
    {
        if (!Directory.Exists(oldRoot)) return;
        foreach (var entry in Directory.GetFileSystemEntries(oldRoot))
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(newRoot, name);
            if (!keep(name) || File.Exists(target) || Directory.Exists(target)) continue;
            Directory.Move(entry, target);
            moved.Add(name);
        }
    }
}
