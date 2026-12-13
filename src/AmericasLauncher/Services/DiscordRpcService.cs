// SPDX-License-Identifier: GPL-2.0-only
using DiscordRPC;
using DiscordRPC.IO;
using DiscordRPC.Logging;
using System.Text.Json.Nodes;

namespace AmericasLauncher.Services;

public static class DiscordRpcService
{
    private const string AppId = "1579582139551326421";
    private static DiscordRpcClient? _client;
    private static Timestamps? _started;
    private static bool _enabled;

    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Update();
    }

    public static void GameStarted()
    {
        _started = Timestamps.Now;
        Update();
    }

    public static void GameEnded()
    {
        _started = null;
        Update();
    }

    public static void Shutdown() => GameEnded();

    private static void Update()
    {
        if (!_enabled || _started == null)
        {
            Disconnect();
            return;
        }

        try
        {
            if (_client == null)
            {
                _client = new DiscordRpcClient(AppId, client: new GameActivityPipe(new ManagedNamedPipeClient(), DiscordMessage.Load(), DiscordImage.Load()));
                if (!_client.Initialize()) { Disconnect(); return; }
            }
            _client.SetPresence(new RichPresence { Timestamps = _started });
        }
        catch { Disconnect(); }
    }

    private static void Disconnect()
    {
        var client = _client;
        _client = null;
        if (client == null) return;
        try { client.ClearPresence(); } catch { }
        try { client.Dispose(); } catch { }
    }
}

internal sealed class GameActivityPipe(INamedPipeClient inner, string message = "", string image = "") : INamedPipeClient
{
    public ILogger Logger { get => inner.Logger; set => inner.Logger = value; }
    public bool IsConnected => inner.IsConnected;
    public int ConnectedPipe => inner.ConnectedPipe;
    public bool Connect(int pipe) => inner.Connect(pipe);
    public bool ReadFrame(out PipeFrame frame) => inner.ReadFrame(out frame);
    public void Close() => inner.Close();
    public void Dispose() => inner.Dispose();

    public bool WriteFrame(PipeFrame frame)
    {
        if (frame.Opcode == Opcode.Frame && JsonNode.Parse(frame.Data) is JsonObject packet
            && (string?)packet["cmd"] == "SET_ACTIVITY" && packet["args"] is JsonObject args
            && args["activity"] is JsonObject activity)
        {
            args["activity"] = new JsonObject
            {
                ["name"] = "GTA VI",
                ["type"] = 0,
                ["timestamps"] = activity["timestamps"]?.DeepClone()
            };
            if (message.Length > 0) args["activity"]!["details"] = message;
            if (image.Length > 0) args["activity"]!["assets"] = new JsonObject { ["large_image"] = image, ["large_text"] = "GTA VI" };
            frame.Message = packet.ToJsonString();
        }
        return inner.WriteFrame(frame);
    }
}
