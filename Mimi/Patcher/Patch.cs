using System.IO.Compression;
using System.Reflection;

namespace Mimi;

static partial class Patch
{
    static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
        ?? throw new InvalidDataException("Missing patch data. Rebuild the patcher.");

    static BinaryReader Delta() => new(new BrotliStream(Resource("launcher.delta"), CompressionMode.Decompress));

    public static bool Ready(string folder) => IsCurrent(Path.Combine(folder, Exe));

    static string Source(string input, byte[] before, byte[] after)
    {
        byte[] found = Hash(input);
        if (found.SequenceEqual(before)) return input;
        string backup = Backup(input);
        if ((found.SequenceEqual(after) || IsEarlier(found)) && File.Exists(backup) && Hash(backup).SequenceEqual(before))
            return backup;
        throw new InvalidDataException($"This file does not match the original Americas Launcher {Release} build. Choose the original {Kind}.");
    }

    public static void Create(string input, string folder)
    {
        using var delta = Delta();
        byte[] before = delta.ReadBytes(32), after = delta.ReadBytes(32);
        int size = delta.ReadInt32();
        string from = Source(input, before, after);
        if (Ready(folder)) return;
        string existing = Path.Combine(folder, Exe);
        bool upgrade = IsOutdated(existing) && (File.GetAttributes(existing) & FileAttributes.ReparsePoint) == 0;
        if (!upgrade && (Directory.Exists(folder) || File.Exists(folder)))
            throw new IOException("A different Play folder or file already exists. Choose another destination to keep it intact.");
        if (upgrade) RequireClosed();
        using var source = File.OpenRead(from);
        string stage = folder + ".tmp-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            using (var result = new FileStream(Path.Combine(stage, Exe), FileMode.CreateNew, FileAccess.ReadWrite))
            {
                byte[] buffer = new byte[1024 * 128];
                while (result.Position < size)
                {
                    int code = delta.ReadInt32();
                    int remaining = Math.Abs(code);
                    if (code == 0 || remaining > size - result.Position) throw new InvalidDataException("Invalid patch length.");
                    if (code > 0) source.Position = delta.ReadInt32();
                    Stream copyFrom = code > 0 ? source : delta.BaseStream;
                    while (remaining > 0)
                    {
                        int count = Math.Min(remaining, buffer.Length);
                        copyFrom.ReadExactly(buffer.AsSpan(0, count));
                        result.Write(buffer, 0, count);
                        remaining -= count;
                    }
                }
                result.Position = 0;
                if (!System.Security.Cryptography.SHA256.HashData(result).SequenceEqual(after))
                    throw new InvalidDataException("Could not verify the patched launcher.");
            }
#if LINUX
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
            File.SetUnixFileMode(Path.Combine(stage, Exe), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
#endif
            Directory.CreateDirectory(Path.Combine(stage, "Data"));
            using (var json = Resource("runners.json"))
            using (var dest = File.Create(Path.Combine(stage, "Data", "runners.json"))) json.CopyTo(dest);
            if (!upgrade)
            {
                Directory.Move(stage, folder);
                return;
            }
            RequireClosed();
            if (!IsOutdated(existing)) throw new IOException("The Play copy changed. Nothing was replaced.");
            string data = Path.Combine(folder, "Data", "runners.json");
            if (!File.Exists(data))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(data)!);
                File.Copy(Path.Combine(stage, "Data", "runners.json"), data);
            }
            File.Replace(Path.Combine(stage, Exe), existing, null);
            if (!IsCurrent(existing)) throw new InvalidDataException("Could not verify the updated Play copy.");
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                File.Delete(Path.Combine(stage, Exe));
                File.Delete(Path.Combine(stage, "Data", "runners.json"));
                if (Directory.Exists(Path.Combine(stage, "Data"))) Directory.Delete(Path.Combine(stage, "Data"));
                Directory.Delete(stage);
            }
        }
    }
}
