using Mimi;
using System.Buffers.Binary;
using System.Net;

static class PictureChecks
{
    sealed class Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => answer(request, cancel);
    }

    sealed class Zeros(long length) : Stream
    {
        long left = length;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, left);
            Array.Clear(buffer, offset, n);
            left -= n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    static byte[] Png(int width, int height)
    {
        var data = new byte[64];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(data, 0);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), 13);
        "IHDR"u8.CopyTo(data.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20), height);
        return data;
    }

    static byte[] Padded(ReadOnlySpan<byte> start)
    {
        var data = new byte[64];
        start.CopyTo(data);
        return data;
    }

    static void Rejects<T>(Action check, string expect) where T : Exception
    {
        try { check(); }
        catch (T e) when (e.Message.Contains(expect)) { return; }
        throw new Exception("Not rejected: " + expect);
    }

    static Task<DiscordPicture.Info> Fetch(string link, Func<HttpResponseMessage> answer, CancellationToken cancel = default) =>
        DiscordPicture.Fetch(link, cancel, new Fake((_, _) => Task.FromResult(answer())));

    static HttpResponseMessage Answer(HttpContent content, string type, HttpStatusCode status = HttpStatusCode.OK)
    {
        content.Headers.ContentType = new(type);
        return new HttpResponseMessage(status) { Content = content };
    }

    static void Fails<T>(Func<Task> check, string expect) where T : Exception =>
        Rejects<T>(() => check().GetAwaiter().GetResult(), expect);

    public static void Run()
    {
        foreach (int size in new[] { 512, 1024, 4096 })
            if (DiscordPicture.Inspect(Png(size, size), "image/png").Width != size) throw new Exception("Valid PNG refused");
        if (DiscordPicture.Inspect(Png(1024, 1024), null).Height != 1024) throw new Exception("PNG without a type refused");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(1024, 768), "image/png"), "must be square");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(256, 256), "image/png"), "Use 512");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(8192, 8192), "image/png"), "Use 512");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(-5, -5), "image/png"), "Use 512");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Padded([0xFF, 0xD8, 0xFF, 0xE0]), "image/jpeg"), "JPEG picture, not a PNG");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Padded("GIF89a"u8), "image/gif"), "GIF picture");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Padded("RIFF\0\0\0\0WEBP"u8), "image/webp"), "WebP picture");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Padded("<!doctype html>"u8), "text/html"), "web page");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(1024, 1024), "text/html"), "web page");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Padded("hello"u8), "application/octet-stream"), "does not lead to a PNG");
        Rejects<InvalidDataException>(() => DiscordPicture.Inspect(Png(1024, 1024)[..20], "image/png"), "does not lead to a PNG");

        const string link = "https://i.example.com/vice.png";
        var ok = Fetch(link, () => Answer(new ByteArrayContent(Png(1024, 1024)), "image/png")).GetAwaiter().GetResult();
        if (ok.Width != 1024 || ok.Data.Length != 64) throw new Exception("Fetch failed");
        Fails<IOException>(() => Fetch(link, () => Answer(new ByteArrayContent([]), "text/html", HttpStatusCode.Forbidden)), "refused the download (403)");
        Fails<IOException>(() => Fetch(link, () => Answer(new ByteArrayContent([]), "text/html", HttpStatusCode.NotFound)), "404");
        Fails<InvalidDataException>(() => Fetch(link, () => Answer(new ByteArrayContent(new byte[DiscordPicture.MaxBytes + 1]), "image/png")), "bigger than 8 MB");
        Fails<InvalidDataException>(() => Fetch(link, () => Answer(new StreamContent(new Zeros(DiscordPicture.MaxBytes + 4096)), "image/png")), "bigger than 8 MB");
        Fails<InvalidDataException>(() => Fetch(link, () => Answer(new ByteArrayContent(Padded("<html>"u8)), "text/html")), "web page");
        Fails<ArgumentException>(() => Fetch("http://i.example.com/vice.png", () => throw new Exception("Requested")), "https://");
        Fails<ArgumentException>(() => Fetch(" ", () => throw new Exception("Requested")), "Paste a link");
        Fails<IOException>(() => DiscordPicture.Fetch(link, default, new Fake((_, _) => throw new HttpRequestException("No such host"))), "Could not open the link");
        using var stop = new CancellationTokenSource(200);
        Fails<OperationCanceledException>(() => DiscordPicture.Fetch(link, stop.Token, new Fake(async (_, cancel) => { await Task.Delay(-1, cancel); return null!; })), "");
        Console.WriteLine("PASS: Discord picture PNG rules, link checks, size limit and cancel.");
    }
}
