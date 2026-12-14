using Mimi;

static class RunnerChecks
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("mimi-runners-").FullName;
        try
        {
            using var stream = typeof(RunnerChecks).Assembly.GetManifestResourceStream("runners.json")!;
            string json = new StreamReader(stream).ReadToEnd();
            string root = Directory.CreateDirectory(Path.Combine(temp, "AmericasLauncher")).FullName;
            var empty = LauncherSetup.Read(root, json);
            if (empty.Runners.Any(r => r.Id != "cnf-gimzzy") || !empty.Discord || empty.Preferred != null && empty.Preferred != "cnf-gimzzy")
                throw new Exception("Unexpected runners without a config");
            string amd = Path.Combine(LauncherSetup.GameLocal(root), "CNF-Larp-AMD");
            Directory.CreateDirectory(Path.Combine(amd, "bin"));
            File.WriteAllText(Path.Combine(amd, "bin", "larp.exe"), "");
            File.WriteAllText(Path.Combine(amd, "series-s.cmd"), "");
            string darner = Directory.CreateDirectory(Path.Combine(temp, "game")).FullName;
            Directory.CreateDirectory(Path.Combine(root, "releases", "vodka"));
            File.WriteAllText(Path.Combine(root, "releases", "vodka", ".al-release.txt"), "tag=v1\nexe=vodka.exe\nactive=1");
            var vodkaExe = new byte[(1 << 20) + 64];
            "LARP_DISPLAY_MODE"u8.CopyTo(vodkaExe.AsSpan((1 << 20) - 6));
            File.WriteAllBytes(Path.Combine(root, "releases", "vodka", "vodka.exe"), vodkaExe);
            string game = Path.Combine(darner, "game_scarlett_master.exe");
            File.WriteAllText(Path.Combine(root, "config.json"), $$"""
                {
                  "NvidiaFolder": {{System.Text.Json.JsonSerializer.Serialize(darner)}},
                  "GameExe": {{System.Text.Json.JsonSerializer.Serialize(game)}},
                  "CustomRunnerNames": { "custom": "RDNA3", "custom2": "Vodka" },
                  "AddedCustomRunners": [ "custom", "custom2" ],
                  "FavoriteRunnerIds": [ "custom3" ],
                  "InstalledVersions": { "custom": "c99ea2d7", "custom2": "1891845", "custom3": "1" },
                  "SelectedRunnerId": "custom",
                  "DiscordRpcEnabled": false,
                  "PlayTime": {
                    "custom2": { "Name": "Vodka", "Seconds": 9, "LastPlayed": "2026-12-13T21:48:01+00:00" },
                    "cnf:amd": { "Name": "Larp-AMD", "Seconds": 4, "LastPlayed": "2026-12-13T21:58:25+00:00" }
                  }
                }
                """);
            var setup = LauncherSetup.Read(root, json);
            var found = setup.Runners.Where(r => r.Id != "cnf-gimzzy").ToArray();
            string ids = string.Join(",", found.Select(r => r.Id));
            if (ids != "custom,custom2,vodka,cnf-amd") throw new Exception("Unexpected runners " + ids);
            if (found[1].ToString() != "Vodka  ·  Custom 2" || found[0].Name != "RDNA3" || !found.All(r => r.Console))
                throw new Exception("Unexpected runner names or console support");
            if (setup.Preferred != "cnf-amd" || setup.Discord || setup.GameExe != game || setup.Root != root)
                throw new Exception("Unexpected launcher settings");
            if (found.Single(r => r.Id == "vodka").Window != true || found.Any(r => r.Id != "vodka" && r.Window))
                throw new Exception("Unexpected window mode support");
            File.WriteAllText(Path.Combine(darner, "darner.exe"), "");
            File.WriteAllBytes(Path.Combine(amd, "bin", "larp.exe"), "MZ LARP_DISPLAY_MODE"u8.ToArray());
            var darnerSetup = LauncherSetup.Read(root, json);
            if (darnerSetup.Runners.FirstOrDefault(r => r.Id == "nvidia") is not { Name: "Darner", Console: false, Window: false })
                throw new Exception("Darner was not detected");
            if (darnerSetup.Runners.Single(r => r.Id == "cnf-amd").Window != true)
                throw new Exception("Larp-AMD window mode support was not detected");
            string portable = Directory.CreateDirectory(Path.Combine(temp, "portable")).FullName;
            File.WriteAllText(Path.Combine(portable, "portable.txt"), "");
            if (LauncherSetup.DataRoot(Path.Combine(portable, "AmericasLauncher.exe")) != Path.Combine(portable, "LauncherData", "AmericasLauncher")
                || LauncherSetup.DataRoot(Path.Combine(darner, "AmericasLauncher.exe")) != Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmericasLauncher"))
                throw new Exception("Unexpected launcher data folder");
            Console.WriteLine("PASS: Play runner list, names, Series S / X and window support, preferred runner, Discord setting and portable data folder.");
        }
        finally { Directory.Delete(temp, true); }
    }
}
