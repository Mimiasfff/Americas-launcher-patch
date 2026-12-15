using AmericasLauncher.Services;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimi;

sealed partial class Patcher
{
    static readonly string[] ConsoleCodes = ["", "s", "x"];
    static readonly string[] WindowCodes = ["", "borderless", "windowed"];
    static readonly string RunnersJson = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("runners.json")!).ReadToEnd();
    static string PrefsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmericasLauncher", "Mimi-Play.txt");

    readonly ComboBox playRunner = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Runner" };
    readonly GlassButton[] consoleButtons = new GlassButton[3];
    readonly GlassButton[] windowButtons = new GlassButton[3];
    readonly Dictionary<string, (long Size, DateTime Written, bool Current)> verified = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, string> choices = new();
    Button play = null!, openLauncher = null!, viewLog = null!, refreshRunners = null!;
    Label gamePath = null!, discordInfo = null!, launcherInfo = null!;
    CheckBox exitOnClose = null!;
    LauncherSetup? setup;
    string? launcherExe, runnerList;
    string launcherNote = "Checking…", console = "", window = "", preferredRunner = "";
    int playScan;
    bool filling;
    Process? session;
    CancellationTokenSource? watching;

    void AddPlayPage()
    {
        LoadPlayChoices();
        Line("Runner",118,178,76,31,13,true);
        playRunner.Font = Face(13);
        playRunner.ForeColor = ink;
        playRunner.Bounds = new Rectangle(195,180,304,27);
        Controls.Add(playRunner);
        refreshRunners = ActionButton("Refresh",508,178,102,31);
        tip.SetToolTip(refreshRunners,"Read the runners again from Americas Launcher.");
        Line("Console",118,220,76,31,13,true);
        string[] names = ["Default", "Series S", "Series X"];
        string[] hints = ["Use the runner’s own setting.", "Start as Xbox Series S.", "Start as Xbox Series X."];
        for (int i = 0; i < consoleButtons.Length; i++)
        {
            string code = ConsoleCodes[i];
            consoleButtons[i] = (GlassButton)ActionButton(names[i],195+i*141,220,133,31);
            consoleButtons[i].AccessibleDescription = hints[i];
            tip.SetToolTip(consoleButtons[i],hints[i]);
            consoleButtons[i].Click += (_,_) => { console = code; SavePlayChoices(); UpdatePlay(); };
        }
        Line("Window",118,262,76,31,13,true);
        string[] windowNames = ["Default", "Borderless", "Windowed"];
        string[] windowHints = ["Use the runner’s own window setting.", "Borderless windowed: fills the screen without a border.", "A normal window with a title bar."];
        for (int i = 0; i < windowButtons.Length; i++)
        {
            string code = WindowCodes[i];
            windowButtons[i] = (GlassButton)ActionButton(windowNames[i],195+i*141,262,133,31);
            windowButtons[i].AccessibleName = windowNames[i] + " window";
            windowButtons[i].AccessibleDescription = windowHints[i];
            tip.SetToolTip(windowButtons[i],windowHints[i]);
            windowButtons[i].Click += (_,_) => { window = code; SavePlayChoices(); UpdatePlay(); };
        }
        Line("Game",118,304,76,31,13,true);
        gamePath = Line("",195,304,415,31);
        Line("Discord",118,398,76,31,13,true).ForeColor = berry;
        discordInfo = Line("",195,398,415,31);
        discordInfo.AutoEllipsis = true;
        Line("Launcher",118,432,76,31,13,true).ForeColor = berry;
        launcherInfo = Line("",195,432,415,31);
        launcherInfo.AutoEllipsis = true;
        exitOnClose = new CheckBox { Text = "Close Americas Launcher when the game ends", Bounds = new Rectangle(195,466,415,27),
            Font = Face(13), ForeColor = ink, BackColor = Color.White, Checked = Choice("close") != "0" };
        Controls.Add(exitOnClose);
        Line("The launcher starts your runner with its saved settings. Nothing to click there.",118,495,492,27);
        play = ActionButton("Play GTA VI",18,595,604,43);
        openLauncher = ActionButton("Open launcher only…",18,647,296,34,true);
        viewLog = ActionButton("View log",326,647,296,34,true);
        tip.SetToolTip(openLauncher,"Open the patched launcher without starting a game.");
        playRunner.SelectedIndexChanged += (_,_) => { if (!filling) { SavePlayChoices(); UpdatePlay(); } };
        exitOnClose.CheckedChanged += (_,_) => SavePlayChoices();
        refreshRunners.Click += async (_,_) => { runnerList = null; await RefreshPlay(); };
        play.Click += async (_,_) => await StartLauncher(true);
        openLauncher.Click += async (_,_) => await StartLauncher(false);
        viewLog.Click += (_,_) => ShowPage(LogPage);
    }

    string Choice(string key) => choices.GetValueOrDefault(key, "");

    void LoadPlayChoices()
    {
        try
        {
            if (File.Exists(PrefsFile) && new FileInfo(PrefsFile).Length < 4096)
                choices = File.ReadAllLines(PrefsFile).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        console = ConsoleCodes.Contains(Choice("console")) ? Choice("console") : "";
        window = WindowCodes.Contains(Choice("window")) ? Choice("window") : "";
        preferredRunner = Choice("runner");
    }

    void SavePlayChoices()
    {
        if (playRunner.SelectedItem is PlayRunner runner) preferredRunner = runner.Id;
        choices["runner"] = preferredRunner;
        choices["console"] = console;
        choices["window"] = window;
        choices["close"] = exitOnClose.Checked ? "1" : "0";
        string stage = PrefsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile)!);
            File.WriteAllLines(stage, choices.Select(c => c.Key + "=" + c.Value));
            File.Move(stage, PrefsFile, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Could not save Play choices: " + e.Message, "Error"); }
        finally { File.Delete(stage); }
    }

    bool Current(string path)
    {
        if (!File.Exists(path)) return false;
        var info = new FileInfo(path);
        lock (verified)
            if (verified.TryGetValue(path, out var seen) && seen.Size == info.Length && seen.Written == info.LastWriteTimeUtc) return seen.Current;
        bool current = Patch.IsCurrent(path);
        lock (verified) verified[path] = (info.Length, info.LastWriteTimeUtc, current);
        return current;
    }

    async Task RefreshPlay()
    {
        int id = ++playScan;
        string installed = OriginalPath, copy = PatchedPath;
        bool copyReady = ready;
        var (exe, note, found) = await Task.Run(() => {
            string? exe = null;
            string note;
            try
            {
                if (copyReady && Patch.Held(copy)) (exe, note) = (copy, "Previous Play copy");
                else if (Current(installed)) (exe, note) = (installed, "Installed copy");
                else if (copyReady && Current(copy)) (exe, note) = (copy, "Play copy");
                else if (Patch.IsOutdated(installed) || Patch.IsOutdated(copy)) note = "Older Mimi build. Update it on the Patcher tab first.";
                else note = "Not patched yet. Create a patched copy on the Patcher tab.";
            }
            catch (Exception e) { note = e.Message; }
            return (exe, note, LauncherSetup.Read(LauncherSetup.DataRoot(exe ?? (File.Exists(installed) ? installed : null)), RunnersJson));
        });
        if (id != playScan || IsDisposed) return;
        launcherExe = exe;
        launcherNote = note;
        setup = found;
        string? keep = (playRunner.SelectedItem as PlayRunner)?.Id ?? preferredRunner;
        filling = true;
        playRunner.BeginUpdate();
        playRunner.Items.Clear();
        foreach (var runner in found.Runners) playRunner.Items.Add(runner);
        playRunner.SelectedItem = found.Runners.FirstOrDefault(r => r.Id == keep)
            ?? found.Runners.FirstOrDefault(r => r.Id == found.Preferred) ?? found.Runners.FirstOrDefault();
        playRunner.EndUpdate();
        filling = false;
        string list = string.Join(", ", found.Runners.Select(r => $"{r.Name} ({r.Id})"));
        if (list != runnerList)
        {
            runnerList = list;
            Log(found.Runners.Count == 0 ? "No installed runners found in " + found.Root
                : $"Runners from {found.Root}: {list}");
            Log("Launcher for Play: " + (exe ?? note));
        }
        UpdatePlay();
    }

    static string Shorten(Label label, string path)
    {
        if (TextRenderer.MeasureText(path,label.Font).Width <= label.Width) return path;
        string name = Path.GetFileName(path), parent = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        string shorter = Path.Combine("…", parent, name);
        return TextRenderer.MeasureText(shorter,label.Font).Width <= label.Width ? shorter : Path.Combine("…", name);
    }

    void UpdatePlay()
    {
        bool idle = !busy && session == null;
        var runner = playRunner.SelectedItem as PlayRunner;
        playRunner.Enabled = idle && playRunner.Items.Count > 0;
        refreshRunners.Enabled = exitOnClose.Enabled = idle;
        for (int i = 0; i < consoleButtons.Length; i++)
        {
            consoleButtons[i].Enabled = idle && runner?.Console == true;
            consoleButtons[i].Pink = ConsoleCodes[i] == console;
        }
        for (int i = 0; i < windowButtons.Length; i++)
        {
            windowButtons[i].Enabled = idle && runner?.Window == true;
            windowButtons[i].Pink = WindowCodes[i] == window;
        }
        tip.SetToolTip(playRunner, runner == null ? "Install a runner in Americas Launcher first." : $"{runner.Name} · --play {runner.Id}");
        play.Enabled = idle;
        openLauncher.Enabled = idle && launcherExe != null;
        play.Text = session == null ? "Play GTA VI" : "Americas Launcher is running…";
        if (setup is not { } s) return;
        gamePath.Text = s.GameExe.Length == 0 ? "Not set. Choose it in Americas Launcher." : File.Exists(s.GameExe) ? Shorten(gamePath, s.GameExe) : "Missing · " + Shorten(gamePath, s.GameExe);
        tip.SetToolTip(gamePath, s.GameExe);
        string text = DiscordMessage.Load(), extra = DiscordImage.Load().Length > 0 ? "  ·  custom picture" : "";
        discordInfo.Text = !s.Discord ? "Off. Turn on Discord RPC in Americas Launcher settings."
            : (text.Length == 0 ? "GTA VI and play time" : "GTA VI  ·  " + text) + extra;
        tip.SetToolTip(discordInfo, discordInfo.Text);
        launcherInfo.Text = launcherExe == null ? launcherNote : $"{launcherNote}  ·  {Shorten(launcherInfo, Path.GetDirectoryName(launcherExe)!)}";
        tip.SetToolTip(launcherInfo, launcherExe ?? launcherNote);
    }

    async Task StartLauncher(bool game, string? modId = null)
    {
        if (busy || session != null)
        {
            if (modId != null) Status("Wait for the current task or close Americas Launcher before opening a mod.");
            return;
        }
        if (message.Text.Trim() != DiscordMessage.Load()) { Status("Save or clear your unsaved Discord message before playing."); return; }
        var runner = playRunner.SelectedItem as PlayRunner;
        if (game && runner == null) { Status("No runner found. Install one in Americas Launcher, then click Refresh."); return; }
        Busy(true);
        try
        {
            if (Patch.Running() is { } open) { Status($"{open} is already running. Close it before starting again."); return; }
            await RefreshPlay();
            if (launcherExe is not { } exe || setup is not { } s) { Status(launcherNote); return; }
            if (!await Task.Run(() => modId == null ? Patch.Playable(exe) : Patch.IsCurrent(exe)))
            { verified.Clear(); Status("Check the Play copy on the Patcher tab. Mods require the latest patch."); return; }
            if (game && !File.Exists(s.GameExe)) { Status("Choose the game EXE in Americas Launcher first. Use Open launcher only."); return; }
            var args = new List<string>();
            if (modId != null) args.AddRange(["--mods", modId]);
            string mode = "";
            if (game)
            {
                args.AddRange(["--play", runner!.Id]);
                if (runner.Console && console.Length > 0)
                {
                    args.AddRange(["--console", console]);
                    mode = console == "s" ? " in Series S mode" : " in Series X mode";
                }
                if (runner.Window && window.Length > 0)
                {
                    args.AddRange(["--window", window]);
                    mode += window == "borderless" ? " (borderless window)" : " (windowed)";
                }
                if (exitOnClose.Checked) args.Add("--exit-on-close");
            }
            var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            string gameLog = Path.Combine(s.Root, "logs", "game.log");
            long before = File.Exists(gameLog) ? new FileInfo(gameLog).Length : 0;
            var started = DateTime.UtcNow;
            var process = Process.Start(info) ?? throw new IOException("Americas Launcher did not start.");
            Log($"Started {exe} (PID {process.Id})" + (args.Count > 0 ? " · " + string.Join(" ", args) : ""));
            Status(game ? $"Starting {runner!.Name}{mode}. Follow it on the Log tab." : "Americas Launcher is open. Its game output appears on the Log tab.");
            Follow(process, new GameLog(gameLog, started, before));
        }
        catch (Exception e) { Fail(e); }
        finally { Busy(false); }
    }

    void Follow(Process launcher, GameLog gameLog)
    {
        session = launcher;
        watching = new CancellationTokenSource();
        var stop = watching.Token;
        UpdatePlay();
        _ = Task.Run(async () =>
        {
            int? game = null;
            try
            {
                for (int tick = 0; ; tick++)
                {
                    bool exited = launcher.HasExited;
                    Log(gameLog.Read(exited), "Game");
                    if (exited || tick % 4 == 0)
                    {
                        var found = Process.GetProcessesByName("game_scarlett_master");
                        int? now = found.Length > 0 ? found[0].Id : null;
                        foreach (var p in found) p.Dispose();
                        if (now != game) Log(now != null ? $"GTA VI is running (PID {now})." : "GTA VI closed.");
                        game = now;
                    }
                    if (exited) break;
                    await Task.Delay(500, stop);
                }
                Log($"Americas Launcher closed (exit code {launcher.ExitCode}).");
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log("Stopped following the launcher: " + e.Message, "Error"); }
            finally
            {
                launcher.Dispose();
                try
                {
                    if (!stop.IsCancellationRequested) BeginInvoke(async () => {
                        session = null;
                        UpdatePlay();
                        await ScanSaves();
                    });
                }
                catch (InvalidOperationException) { }
            }
        });
    }

    sealed class GameLog(string path, DateTime started, long before)
    {
        static readonly Regex Ansi = new(@"\x1B\[[0-?]*[ -/]*[@-~]");
        readonly Decoder decoder = new UTF8Encoding(false).GetDecoder();
        readonly StringBuilder pending = new();
        long position = -1;

        public List<string> Read(bool final = false)
        {
            var lines = new List<string>();
            try
            {
                if (!File.Exists(path)) return lines;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long length = file.Length;
                if (position < 0)
                {
                    if (length >= before && File.GetLastWriteTimeUtc(path) < started) return lines;
                    position = 0;
                }
                if (length < position) { position = 0; pending.Clear(); decoder.Reset(); }
                var bytes = new byte[Math.Min(length - position, 1 << 20)];
                file.Position = position;
                int read = file.ReadAtLeast(bytes, bytes.Length, false);
                position += read;
                var chars = new char[decoder.GetCharCount(bytes, 0, read)];
                decoder.GetChars(bytes, 0, read, chars, 0);
                pending.Append(chars);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            string text = pending.ToString();
            int end = final ? text.Length : text.LastIndexOf('\n') + 1;
            pending.Remove(0, end);
            foreach (var line in text[..end].Split('\n'))
            {
                string clean = Ansi.Replace(line, "").TrimEnd('\r', ' ');
                if (clean.Length > 0) lines.Add(clean);
            }
            return lines;
        }
    }
}
