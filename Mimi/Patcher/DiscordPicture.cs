using AmericasLauncher.Services;
using System.Buffers.Binary;
using System.Net;

namespace Mimi;

static class DiscordPicture
{
    public const int Smallest = 512, Largest = 4096, MaxBytes = 8 << 20;
    const string TooBig = "The PNG is bigger than 8 MB. Save it smaller and upload it again.";

    internal sealed record Info(int Width, int Height, byte[] Data);

    public static Info Inspect(byte[] data, string? mediaType)
    {
        if (mediaType is { } type && (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("html", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("This link opens a web page, not the PNG itself. Open the picture, right-click it and choose Copy image address.");
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (data.Length < 33 || !data.AsSpan(0, 8).SequenceEqual(png) || !data.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException(Kind(data) is { } other
                ? $"This is a {other} picture, not a PNG. Save it as PNG and upload it again."
                : "This link does not lead to a PNG picture.");
        int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
        if (width != height)
            throw new InvalidDataException($"The PNG is {width} × {height}. It must be square, for example 1024 × 1024.");
        if (width < Smallest || width > Largest)
            throw new InvalidDataException($"The PNG is {width} × {height}. Use {Smallest} × {Smallest} to {Largest} × {Largest} pixels. 1024 × 1024 looks best.");
        return new(width, height, data);
    }

    static string? Kind(byte[] d) =>
        d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF ? "JPEG"
        : d.Length >= 6 && (d.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || d.AsSpan(0, 6).SequenceEqual("GIF89a"u8)) ? "GIF"
        : d.Length >= 12 && d.AsSpan(0, 4).SequenceEqual("RIFF"u8) && d.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? "WebP"
        : d.Length >= 12 && d.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? "AVIF or HEIC"
        : d.Length >= 2 && d[0] == 'B' && d[1] == 'M' ? "BMP" : null;

    public static async Task<Info> Fetch(string link, CancellationToken cancel, HttpMessageHandler? handler = null)
    {
        link = DiscordImage.Validate(link);
        if (link.Length == 0) throw new ArgumentException("Paste a link to your PNG first.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var client = new HttpClient(handler ?? new SocketsHttpHandler { MaxAutomaticRedirections = 5 }, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MimiPatcher/1.0");
        try
        {
            using var response = await client.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
                throw new IOException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"The host refused the download ({(int)response.StatusCode}). Discord needs a picture anyone can open without signing in."
                    : $"The link answered {(int)response.StatusCode} {response.ReasonPhrase}. Check that it opens in a private browser window.");
            if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException(TooBig);
            using var body = await response.Content.ReadAsStreamAsync(limit.Token);
            using var copy = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = await body.ReadAsync(buffer, limit.Token)) > 0;)
            {
                if (copy.Length + read > MaxBytes) throw new InvalidDataException(TooBig);
                copy.Write(buffer, 0, read);
            }
            return Inspect(copy.ToArray(), response.Content.Headers.ContentType?.MediaType);
        }
        catch (HttpRequestException e) { throw new IOException("Could not open the link. " + e.Message, e); }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new IOException("The link took too long to answer.", e); }
    }
}
