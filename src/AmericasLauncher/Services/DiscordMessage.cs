// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text;

namespace AmericasLauncher.Services;

internal static class DiscordMessage
{
    public static string Location => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AmericasLauncher", "Mimi-Discord.txt");

    public static string Validate(string text)
    {
        text = text.Trim();
        if (text.Length == 1 || text.Any(char.IsControl) || Encoding.UTF8.GetByteCount(text) > 128)
            throw new ArgumentException("Use one line of 2 to 128 UTF-8 bytes, or leave it blank. Emoji may need more space.");
        return text;
    }

    public static string Load(string? file = null)
    {
        try
        {
            file ??= Location;
            if (!File.Exists(file) || new FileInfo(file).Length > 512) return "";
            return Validate(File.ReadAllText(file));
        }
        catch { return ""; }
    }

    public static void Save(string text, string? file = null)
    {
        text = Validate(text);
        file ??= Location;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string stage = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(stage, text);
            File.Move(stage, file, true);
        }
        finally { File.Delete(stage); }
    }
}
