using AmericasLauncher.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using System.Diagnostics;
using System.Reflection;

namespace Mimi;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--patcher-version"])
        {
            Console.WriteLine(Patcher.Version);
            return 0;
        }
        if (args is ["--create", var original, var target])
        {
            try { Patch.Create(Path.GetFullPath(original), Path.GetFullPath(target)); return 0; }
            catch (InvalidDataException) { return 2; }
            catch (IOException) { return 3; }
            catch { return 1; }
        }
        return AppBuilder.Configure<App>().UsePlatformDetect()
            .With(new X11PlatformOptions { OverlayPopups = true })
            .With(new FontManagerOptions { DefaultFamilyName = Retro.UiName })
            .StartWithClassicDesktopLifetime(args);
    }
}

sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new SimpleTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new Patcher();
        base.OnFrameworkInitializationCompleted();
    }
}

sealed partial class Patcher : Window
{
    const string AppTitle = "Mimi's Americas Launcher Patcher";
    internal static readonly string Version = (typeof(Patcher).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];
    static string DataHome => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
    string target = Path.Combine(DataHome, "mimi-patcher", "Play");
    readonly Canvas stage = new() { Width = Retro.W, Height = Retro.H };
    readonly TextBox source;
    readonly GlassButton browse, change, reveal, saveMessage;
    GlassButton run = null!, replace = null!, restore = null!;
    readonly TextBox message;
    readonly RetroLabel result, output;
    bool ready, busy, closed;

    public Patcher()
    {
        Title = $"{AppTitle} {Version}";
        Icon = Retro.Icon();
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Retro.Ui;
        FontSize = 13;
        Width = Retro.W;
        Height = Retro.H;
        stage.Children.Add(new Backdrop(PaintBackground) { Width = Retro.W, Height = Retro.H });
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = stage };

        Line("Original", 118, 178, 76, 31, 13, true);
        source = Field(FindOriginal(), "Installed launcher", 178);
        void RefreshPath()
        {
            Retro.Tip(source, source.Text);
            source.CaretIndex = source.Text?.Length ?? 0;
        }
        RefreshPath();
        browse = ActionButton("Browse…", 508, 178, 102, 31);
        browse.Click += async (_, _) => {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose the installed Americas Launcher",
                FileTypeFilter = [new FilePickerFileType("Americas Launcher") { Patterns = [Patch.Exe] }, FilePickerFileTypes.All]
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } file) { source.Text = file; RefreshPath(); }
        };
        Line("Patched", 118, 220, 76, 31, 13, true);
        output = Line("", 193, 220, 176, 31);
        output.Ellipsis = true;
        reveal = ActionButton("Show in folder", 375, 220, 124, 31);
        Avalonia.Automation.AutomationProperties.SetHelpText(reveal, "Show the patched AmericasLauncher in the file manager.");
        reveal.Click += (_, _) => RevealPatchedCopy();
        change = ActionButton("Change…", 508, 220, 102, 31);
        change.Click += async (_, _) => {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where to create the Play folder" });
            if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder) return;
            target = Path.Combine(folder, "Play");
            await Check();
        };

        Line("Message", 118, 319, 76, 31, 13, true).Foreground = Retro.Berry;
        message = Field(DiscordMessage.Load(), "Optional Discord message", 319);
        message.MaxLength = 128;
        message.Watermark = "Optional, e.g. Driving around Vice City";
        saveMessage = ActionButton("Save", 508, 319, 102, 31, true);
        saveMessage.Click += (_, _) => SaveMessage();
        message.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { e.Handled = true; SaveMessage(); }
        };
        Line("Shows under GTA VI next game. Save it blank to clear it.", 118, 356, 382, 27);
        AddPictureButton();
        AddSavePanel();
        var home = stage.Children.Skip(1).ToList();
        result = Line("Checking the patched copy…", 54, 543, 559, 37);
        home.AddRange(Page(() => {
            run = ActionButton("Create patched copy", 18, 595, 604, 43);
            replace = ActionButton("Replace original…", 18, 647, 296, 34, true);
            restore = ActionButton("Restore original…", 326, 647, 296, 34, true);
        }));
        pages[0] = home.ToArray();
        pages[1] = Page(AddPlayPage);
        pages[2] = Page(AddLogPage);
        AddTabs();
        AddUpdater();
        run.Click += async (_, _) => await ApplyOrRun();
        replace.Click += async (_, _) => await ChangeInstalled(false);
        restore.Click += async (_, _) => await ChangeInstalled(true);
        source.TextChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        ShowPage(0);
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
        Log($"{AppTitle} {Version} started from {Environment.ProcessPath}");
        Opened += async (_, _) => {
            FitScreen();
            await Check();
            await ScanSaves();
            await RefreshPlay();
        };
        Closing += (_, e) => e.Cancel = busy;
        Closed += (_, _) => { closed = true; watching?.Cancel(); };
    }

    void FitScreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        double room = screen.WorkingArea.Height / screen.Scaling - 60;
        if (room >= Retro.H) return;
        double zoom = Math.Max(.5, room / Retro.H);
        Width = Retro.W * zoom;
        Height = Retro.H * zoom;
    }

    async void OnKeys(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            ShowPage((page + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? pages.Length - 1 : 1)) % pages.Length);
            tabs[page].Focus();
            return;
        }
        if (e.Key != Key.F1) return;
        e.Handled = true;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the source", SuggestedFileName = "Mimi-Patcher-source.zip", DefaultExtension = "zip", ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("Source archive") { Patterns = ["*.zip"] }]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            using (var contents = typeof(Patcher).Assembly.GetManifestResourceStream("source.zip")!)
            using (var to = File.Create(path)) contents.CopyTo(to);
            Status("Saved the source and notices.");
            Log("Source archive saved to " + path);
        }
        catch (Exception ex) { Fail(ex); }
    }

    Control[] Page(Action build)
    {
        int mark = stage.Children.Count;
        build();
        return stage.Children.Skip(mark).ToArray();
    }

    RetroLabel Line(string text, double x, double y, double width, double height, double size = 13, bool bold = false) =>
        Retro.Line(stage, text, x, y, width, height, size, bold);

    TextBox Field(string text, string name, double y) => Retro.Field(stage, text, name, 195, y, 304);

    GlassButton ActionButton(string caption, double x, double y, double width, double height, bool pink = false) =>
        Retro.ActionButton(stage, caption, x, y, width, height, pink);

    static string FindOriginal()
    {
        foreach (int id in Patch.Processes("AmericasLauncher"))
        {
            try
            {
                if (new FileInfo($"/proc/{id}/exe").LinkTarget is string file && !file.Contains("/Play/", StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(file) == Patch.Exe) return file;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        try
        {
            foreach (var folder in Desktop.LikelyFolders())
            {
                if (!Directory.Exists(folder)) continue;
                var found = Directory.EnumerateDirectories(folder, "AmericasLauncher*")
                    .Select(dir => Path.Combine(dir, Patch.Exe)).FirstOrDefault(File.Exists);
                if (found != null) return found;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return "";
    }

    void SaveMessage()
    {
        try
        {
            DiscordMessage.Save(message.Text ?? "");
            message.Text = (message.Text ?? "").Trim();
            Status(message.Text.Length == 0 ? "Message cleared. Only GTA VI and play time will appear."
                : "Message saved for the next game. No need to patch again.");
            UpdatePlay();
        }
        catch (Exception e) { Fail(e); }
    }

    string OriginalPath => (source.Text ?? "").Trim().Trim('"', '\'');

    string PatchedPath => Path.Combine(target, Patch.Exe);

    void ShowTarget()
    {
        var parent = Directory.GetParent(target);
        output.Text = parent?.Parent == null ? target : Path.Combine("…", parent.Name, Path.GetFileName(target));
        if (Retro.Measure(output.Text, output.TextSize) > output.Width - 4)
            output.Text = Path.Combine("…", Path.GetFileName(target));
        Retro.Tip(output, PatchedPath);
        Retro.Tip(reveal, ready ? "Show " + PatchedPath : "Create a patched copy first.");
    }

    void RevealPatchedCopy()
    {
        if (busy || !ready) return;
        string file = PatchedPath;
        if (!File.Exists(file))
        {
            ready = false;
            UpdateButtons();
            Status("The patched launcher has moved. Choose its location or create a new copy.");
            return;
        }
        try
        {
            Desktop.Reveal(file);
            Status("Showing AmericasLauncher in your file manager.");
        }
        catch (Exception ex)
        {
            Status("Could not open the file manager. The full path is in the Patched tooltip.");
            Log(ex.Message + " · " + file, "Error");
        }
    }

    void UpdateButtons()
    {
        ShowTarget();
        reveal.IsEnabled = !busy && ready;
        bool selected = File.Exists(OriginalPath);
        replace.IsEnabled = !busy && ready && selected;
        restore.IsEnabled = !busy && selected && File.Exists(Patch.Backup(OriginalPath));
        run.Text = ready ? "Launch patched copy" : "Create patched copy";
    }

    async Task ChangeInstalled(bool undo)
    {
        if (busy || (!undo && !ready)) return;
        Busy(true);
        try
        {
            var file = Path.GetFullPath(OriginalPath);
            Patch.RequireClosed();
            string action = undo ? "Restore original" : "Replace original";
            string question = undo ? "Restore the original launcher from its verified backup?"
                                   : "Replace this launcher with the verified GTA VI copy?";
            if (!await Dialog.Ask(this, $"{question}\n\n{file}\n\nBackup file\n{Patch.Backup(file)}\n\nYour shortcuts will keep working. Only the launcher file changes.", action))
                return;
            Status(undo ? "Verifying the backup and restoring the launcher…" : "Checking files and backing up the original…");
            await Task.Run(() => {
                Patch.RequireClosed();
                Patch.Swap(file, target, undo);
            });
            Status(undo ? "Original restored. Use your usual shortcut to open it."
                 : "Installed and verified. Your usual shortcut now opens the patched launcher.");
            await RefreshPlay();
        }
        catch (Exception e)
        {
            Fail(e);
            if (e.Message.Length > 130) await Dialog.Tell(this, e.Message, AppTitle);
        }
        finally { Busy(false); }
    }

    void Busy(bool active)
    {
        busy = active;
        run.IsEnabled = browse.IsEnabled = change.IsEnabled = source.IsEnabled = saveMessage.IsEnabled = message.IsEnabled = picture.IsEnabled = !active;
        EnableSaves();
        UpdatePlay();
        Cursor = active ? new Cursor(StandardCursorType.Wait) : Cursor.Default;
        UpdateButtons();
    }

    async Task Check()
    {
        Busy(true);
        ready = false;
        try
        {
            ready = await Task.Run(() => Patch.Ready(target));
            bool older = !ready && await Task.Run(() => Patch.IsOutdated(PatchedPath));
            Status(ready ? "Copy verified. Replacing the installed launcher will save a backup first."
                 : older ? "This Play copy is an older Mimi build. Create patched copy updates it."
                 : "Create a verified copy first. You can then replace the installed launcher.");
        }
        catch (Exception e) { Fail(e); }
        finally { Busy(false); }
    }

    async Task ApplyOrRun()
    {
        if (busy) return;
        Busy(true);
        try
        {
            if (ready)
            {
                if ((message.Text ?? "").Trim() != DiscordMessage.Load()) { Status("Save or clear your unsaved Discord message before launching."); return; }
                if (Patch.Processes("AmericasLauncher").Count > 0)
                {
                    Status("Finish playing and close Americas Launcher first. Your session is still open.");
                    return;
                }
                if (!await Task.Run(() => Patch.Ready(target))) { ready = false; throw new IOException("The copy changed. Choose a fresh destination."); }
                Log("Opening " + PatchedPath);
                Process.Start(new ProcessStartInfo(PatchedPath) { WorkingDirectory = target, UseShellExecute = false })?.Dispose();
                busy = false;
                Close();
                return;
            }
            var file = OriginalPath;
            if (!File.Exists(file)) { Status("Browse to the original AmericasLauncher first."); return; }
            Status("Verifying the original and creating your patched copy…");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await Task.Run(() => Patch.Create(file, target));
            ready = true;
            Status("Copy verified. Replacing the installed launcher will save a backup first.");
            Log("Patched copy created at " + PatchedPath);
            await RefreshPlay();
        }
        catch (Exception e) { Fail(e); }
        finally { if (!closed) Busy(false); }
    }
}
