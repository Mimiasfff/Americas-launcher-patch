using AmericasLauncher.Services;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using DiscordRPC;
using DiscordRPC.IO;
using DiscordRPC.Logging;

SaveChecks.Run();
var sample = Path.Combine(Path.GetTempPath(), "Mimi-test-" + Guid.NewGuid().ToString("N") + ".txt");
try
{
    foreach (var text in new[] { "Driving around Vice City 🌴", "" })
    {
        DiscordMessage.Save(text, sample);
        var message = DiscordMessage.Load(sample);
        if (message != text) throw new Exception("Message round trip");
        var wire = new FakePipe();
        using var client = new DiscordRpcClient("1579582139551326421", client: new GameActivityPipe(wire, message));
        if (!client.Initialize()) throw new Exception("Init failed");
        client.SetPresence(new RichPresence { Timestamps = Timestamps.Now });
        var first = wire.Next();
        if (first?["name"]?.ToString() != "GTA VI" || first?["type"]?.ToString() != "0"
            || first?["timestamps"]?["start"] == null || first?.AsObject().Count != (text == "" ? 3 : 4)
            || (first?["details"]?.ToString() ?? "") != text)
            throw new Exception("Unexpected Discord activity");
        client.ClearPresence();
        if (wire.Next() != null) throw new Exception("Presence not cleared");
    }
    foreach (string bad in new[] {"a", new string('é', 65), "a\nb"})
    {
        try { DiscordMessage.Save(bad, sample); throw new Exception("Invalid message accepted"); }
        catch (ArgumentException) { }
    }
}
finally { File.Delete(sample); }
Console.WriteLine("PASS: title, timer, optional message, reset, explicit clear and validation.");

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
