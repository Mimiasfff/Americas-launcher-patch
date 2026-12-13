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

    public static string Load(string? file = null) => Read(file ?? Location, Validate);

    public static void Save(string text, string? file = null) => Write(file ?? Location, Validate(text));

    internal static string Read(string file, Func<string, string> validate)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 512) return "";
            return validate(File.ReadAllText(file));
        }
        catch { return ""; }
    }

    internal static void Write(string file, string text)
    {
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

internal static class DiscordImage
{
    public const int MaxLength = 128;

    public static string Location => Path.Combine(Path.GetDirectoryName(DiscordMessage.Location)!, "Mimi-Discord-Image.txt");

    public static string Validate(string link)
    {
        link = link.Trim();
        if (link.Length == 0) return link;
        if (link.Length > MaxLength || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            throw new ArgumentException($"Use a direct https:// link to the PNG, up to {MaxLength} characters.");
        return link;
    }

    public static string Load(string? file = null) => DiscordMessage.Read(file ?? Location, Validate);

    public static void Save(string link, string? file = null) => DiscordMessage.Write(file ?? Location, Validate(link));
}
