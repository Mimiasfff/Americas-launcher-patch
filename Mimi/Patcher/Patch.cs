using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace Mimi;

static partial class Patch
{
    static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
        ?? throw new InvalidDataException("Missing patch data. Rebuild the patcher.");

    static BinaryReader Delta() => new(new BrotliStream(Resource("launcher.delta"), CompressionMode.Decompress));

    public static bool Ready(string folder)
    {
        string exe = Path.Combine(folder, "AmericasLauncher.exe");
        if (!File.Exists(exe)) return false;
        using var delta = Delta();
        delta.ReadBytes(32);
        using var file = File.OpenRead(exe);
        return SHA256.HashData(file).SequenceEqual(delta.ReadBytes(32));
    }

    public static void Create(string input, string folder)
    {
        using var delta = Delta();
        byte[] before = delta.ReadBytes(32), after = delta.ReadBytes(32);
        int size = delta.ReadInt32();
        using var source = File.OpenRead(input);
        if (!SHA256.HashData(source).SequenceEqual(before))
            throw new InvalidDataException("This file does not match the original Americas Launcher 3.2.1 build. Choose the original EXE.");
        if (Ready(folder)) return;
        if (Directory.Exists(folder) || File.Exists(folder))
            throw new IOException("A different Play folder or file already exists. Choose another destination to keep it intact.");
        string stage = folder + ".tmp-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            using (var result = new FileStream(Path.Combine(stage, "AmericasLauncher.exe"), FileMode.CreateNew, FileAccess.ReadWrite))
            {
                byte[] buffer = new byte[1024 * 128];
                while (result.Position < size)
                {
                    int code = delta.ReadInt32();
                    int remaining = Math.Abs(code);
                    if (code == 0 || remaining > size - result.Position) throw new InvalidDataException("Invalid patch length.");
                    if (code > 0) source.Position = delta.ReadInt32();
                    Stream from = code > 0 ? source : delta.BaseStream;
                    while (remaining > 0)
                    {
                        int count = Math.Min(remaining, buffer.Length);
                        from.ReadExactly(buffer.AsSpan(0, count));
                        result.Write(buffer, 0, count);
                        remaining -= count;
                    }
                }
                result.Position = 0;
                if (!SHA256.HashData(result).SequenceEqual(after))
                    throw new InvalidDataException("Could not verify the patched launcher.");
            }
            Directory.CreateDirectory(Path.Combine(stage, "Data"));
            using (var json = Resource("runners.json"))
            using (var dest = File.Create(Path.Combine(stage, "Data", "runners.json"))) json.CopyTo(dest);
            Directory.Move(stage, folder);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                File.Delete(Path.Combine(stage, "AmericasLauncher.exe"));
                File.Delete(Path.Combine(stage, "Data", "runners.json"));
                if (Directory.Exists(Path.Combine(stage, "Data"))) Directory.Delete(Path.Combine(stage, "Data"));
                Directory.Delete(stage);
            }
        }
    }
}
