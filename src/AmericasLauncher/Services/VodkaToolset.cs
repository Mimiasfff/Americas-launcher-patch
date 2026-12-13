// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

internal sealed record VodkaToolset(Version Version, string DirectoryPath, string? Vcvars)
{
    public string Bin => Path.Combine(DirectoryPath, "bin", "Hostx64", "x64");

    public static VodkaToolset? Find(IEnumerable<string> installations)
    {
        VodkaToolset? best = null;
        foreach (var root in installations.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var tools = Path.Combine(root, "VC", "Tools", "MSVC");
                if (!Directory.Exists(tools)) continue;
                var auxiliary = Path.Combine(root, "VC", "Auxiliary", "Build");
                var bat = Path.Combine(auxiliary, "vcvars64.bat");
                var defaults = Path.Combine(auxiliary, "Microsoft.VCToolsVersion.default.txt");
                var selected = File.Exists(defaults) ? File.ReadAllText(defaults).Trim() : "";
                foreach (var dir in Directory.EnumerateDirectories(tools))
                {
                    var name = Path.GetFileName(dir);
                    if (!Version.TryParse(name, out var version) || version < new Version(14, 28)
                        || (best != null && best.Version >= version)) continue;
                    var candidate = new VodkaToolset(version, dir, name == selected && File.Exists(bat) ? bat : null);
                    if (File.Exists(Path.Combine(candidate.Bin, "cl.exe")) && File.Exists(Path.Combine(candidate.Bin, "link.exe"))
                        && File.Exists(Path.Combine(dir, "lib", "x64", "msvcrt.lib")))
                        best = candidate;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {   }
        }
        return best;
    }
}
