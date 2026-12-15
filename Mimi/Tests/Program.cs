using AmericasLauncher.Services;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using DiscordRPC;
using DiscordRPC.IO;
using DiscordRPC.Logging;

ModChecks.Run();
if (args is ["--live-mods"])
{
    var mods = await ModCatalog.LoadAsync(default);
    Console.WriteLine($"Loaded {mods.Count} Portwatch mods across {mods.Select(m => m.Category).Distinct().Count()} categories.");
    foreach (var mod in mods) Console.WriteLine($"{mod.Id} {mod.Name} {mod.Version} {mod.Repo}");
    return;
}
SaveChecks.Run();
RunnerChecks.Run();
PictureChecks.Run();
await UpdateChecks.Run();
var sample = Path.Combine(Path.GetTempPath(), "Mimi-test-" + Guid.NewGuid().ToString("N") + ".txt");
var pictureFile = Path.Combine(Path.GetTempPath(), "Mimi-test-" + Guid.NewGuid().ToString("N") + ".txt");
const string vice = "https://i.example.com/vice.png";
try
{
    foreach (var (text, image) in new[] { ("Driving around Vice City 🌴", ""), ("", ""), ("", vice), ("Sunset drive", vice) })
    {
        DiscordMessage.Save(text, sample);
        DiscordImage.Save(image, pictureFile);
        var message = DiscordMessage.Load(sample);
        var picture = DiscordImage.Load(pictureFile);
        if (message != text || picture != image) throw new Exception("Message round trip");
        var wire = new FakePipe();
        using var client = new DiscordRpcClient("1579582139551326421", client: new GameActivityPipe(wire, message, picture));
        if (!client.Initialize()) throw new Exception("Init failed");
        client.SetPresence(new RichPresence { Timestamps = Timestamps.Now });
        var first = wire.Next();
        if (first?["name"]?.ToString() != "GTA VI" || first?["type"]?.ToString() != "0"
            || first?["timestamps"]?["start"] == null || first?.AsObject().Count != 3 + (text == "" ? 0 : 1) + (image == "" ? 0 : 1)
            || (first?["details"]?.ToString() ?? "") != text
            || (first?["assets"]?["large_image"]?.ToString() ?? "") != image
            || (image != "" && (first?["assets"]?["large_text"]?.ToString() != "GTA VI" || first?["assets"]?.AsObject().Count != 2)))
            throw new Exception("Unexpected Discord activity");
        client.ClearPresence();
        if (wire.Next() != null) throw new Exception("Presence not cleared");
    }
    foreach (string bad in new[] {"a", new string('é', 65), "a\nb"})
    {
        try { DiscordMessage.Save(bad, sample); throw new Exception("Invalid message accepted"); }
        catch (ArgumentException) { }
    }
    foreach (string bad in new[] { "http://i.example.com/vice.png", "ftp://i.example.com/vice.png", @"C:\Pictures\vice.png", "https://",
        "https://user:pass@i.example.com/vice.png", "https://i.example.com/vice city.png", "https://i.example.com/" + new string('a', 103) + ".png", "/vice.png" })
    {
        try { DiscordImage.Save(bad, pictureFile); throw new Exception("Invalid picture link accepted: " + bad); }
        catch (ArgumentException) { }
    }
    DiscordImage.Save("https://i.example.com/" + new string('a', 102) + ".png", pictureFile);
    if (DiscordImage.Load(pictureFile).Length != DiscordImage.MaxLength) throw new Exception("Longest link refused");
    File.WriteAllText(pictureFile, "http://i.example.com/vice.png");
    if (DiscordImage.Load(pictureFile) != "") throw new Exception("Tampered picture link used");
}
finally { File.Delete(sample); File.Delete(pictureFile); }
Console.WriteLine("PASS: title, timer, optional message, optional picture, reset, explicit clear and validation.");

sealed class FakePipe : INamedPipeClient
{
    readonly ConcurrentQueue<PipeFrame> replies = new();
    readonly BlockingCollection<string> packets = new();
    public ILogger Logger { get; set; } = null!;
    public bool IsConnected { get; private set; }
    public int ConnectedPipe => 0;
    public bool Connect(int pipe) => IsConnected = true;
    public bool ReadFrame(out PipeFrame frame) => replies.TryDequeue(out frame);
    public bool WriteFrame(PipeFrame frame)
    {
        if (frame.Opcode == Opcode.Handshake)
            replies.Enqueue(new PipeFrame { Opcode = Opcode.Frame,
                Message = """{"cmd":"DISPATCH","evt":"READY","data":{"v":1,"config":{"cdn_host":"cdn.discordapp.com","environment":"production","api_endpoint":"//discord.com/api"},"user":{"id":"123456789012345678","username":"test","discriminator":"0001","avatar":null}}}""" });
        if (frame.Opcode == Opcode.Frame) packets.Add(frame.Message);
        return true;
    }
    public JsonNode? Next()
    {
        if (!packets.TryTake(out var msg, 5000)) throw new Exception("No packet");
        Console.WriteLine(msg);
        var packet = JsonNode.Parse(msg)!;
        if (packet["cmd"]?.ToString() != "SET_ACTIVITY" || packet["args"]?["pid"] == null)
            throw new Exception("Invalid packet");
        return packet["args"]!["activity"];
    }
    public void Close() => IsConnected = false;
    public void Dispose() => Close();
}
