using System.IO.Compression;
using System.Security.Cryptography;

var original = File.ReadAllBytes(args[0]);
var patched = File.ReadAllBytes(args[1]);
using var output = new BinaryWriter(new BrotliStream(File.Create(args[2]), CompressionLevel.Optimal));
output.Write(SHA256.HashData(original));
output.Write(SHA256.HashData(patched));
output.Write(patched.Length);
const int block = 4096;
var index = new Dictionary<ulong, int>();
for (int i = 0; i <= original.Length - block; i += block)
    index.TryAdd(BitConverter.ToUInt64(original, i), i);
int cursor = 0;
void Literal(int end)
{
    if (end == cursor) return;
    output.Write(cursor - end);
    output.Write(patched, cursor, end - cursor);
    cursor = end;
}
for (int i = 0; i <= patched.Length - block;)
{
    if (!index.TryGetValue(BitConverter.ToUInt64(patched, i), out int from)
        || !patched.AsSpan(i, block).SequenceEqual(original.AsSpan(from, block))) { i++; continue; }
    Literal(i);
    int length = block;
    while (length < Math.Min(patched.Length - i, original.Length - from)
        && patched[i + length] == original[from + length]) length++;
    output.Write(length);
    output.Write(from);
    i += length;
    cursor = i;
}
Literal(patched.Length);
