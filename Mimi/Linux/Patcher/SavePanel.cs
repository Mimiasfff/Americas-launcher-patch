using AmericasLauncher.Services;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using System.Text.RegularExpressions;

namespace Mimi;

sealed partial class Patcher
{
    sealed record SaveHome(string Label, string Folder)
    {
        public override string ToString() => Label;
    }

    readonly ComboBox runners = new() { FontSize = 13, Foreground = Retro.Ink, Background = Avalonia.Media.Brushes.White };
    GlassButton exportSave = null!, importSave = null!, undoSave = null!, selectSave = null!;
    RetroLabel saveInfo = null!;
    int scanId;
    SaveHome? SelectedSave => runners.SelectedItem as SaveHome;

    void AddSavePanel()
    {
        AutomationProperties.SetName(runners, "Save folder");
        Retro.Place(stage, runners, 30, 447, 177, 27);
        saveInfo = Line("", 213, 441, 286, 34);
        saveInfo.Ellipsis = true;
        selectSave = ActionButton("Folder…", 508, 443, 102, 30);
        exportSave = ActionButton("Export folder…", 30, 484, 186, 33);
        importSave = ActionButton("Import folder…", 227, 484, 186, 33, true);
        undoSave = ActionButton("Backups…", 424, 484, 186, 33);
        Retro.Tip(selectSave, "Select the runner’s active folder named saves.");
        Retro.Tip(exportSave, "Export story slots to a new or empty saves folder.");
        Retro.Tip(importSave, "Select the folder named saves to preview its story slots.");
        Retro.Tip(undoSave, "Restore a dated backup or use a ZIP file.");
        void Add(string label, string path)
        {
            if (!Directory.Exists(path) || runners.Items.Cast<SaveHome>().Any(x => x.Folder == path)) return;
            runners.Items.Add(new SaveHome(label, path));
        }

        if (Environment.GetEnvironmentVariable("LARP_DATA_DIR") is { Length: > 0 } env && Path.IsPathFullyQualified(env))
            Add("Vodka · custom", Path.Combine(env, "7952987A", "saves"));
        string local = LauncherSetup.GameLocal(LauncherSetup.DataRoot(null));
        foreach (var (name, label) in new[] {
            ("larp", "Vodka / Larp"), ("vodka", "Vodka"), ("victory", "VIctory"), ("revictory", "ReVIctory"),
            ("victory-fork", "VIctory fork"), ("darner", "Darner"), ("CNF-Larp", "CNF"),
            ("CNF-Larp-AMD", "Larp AMD"), ("CNF-Larp-Community", "Larp Community") })
            Add(label, Path.Combine(local, name, "data", "7952987A", "saves"));
        if (runners.Items.Count > 0) runners.SelectedIndex = 0;
        runners.SelectionChanged += async (_, _) => await ScanSaves();
        selectSave.Click += async (_, _) => {
            if (await PickFolder("Select the active folder named saves for your runner") is not { } picked) return;
            string folder;
            try { folder = GameSaves.SavesFolder(picked); }
            catch (Exception e) { Fail(e); return; }
            Add("Custom " + (runners.Items.Count + 1), folder);
            Log("Added saves folder " + folder);
            runners.SelectedItem = runners.Items.Cast<SaveHome>().FirstOrDefault(x => x.Folder == folder);
        };
        exportSave.Click += async (_, _) => await Transfer(false);
        importSave.Click += async (_, _) => await Transfer(true);
        undoSave.Click += (_, _) => ShowHistory();
    }

    async Task<string?> PickFolder(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    static string Describe(GameSaves.Snapshot snap)
    {
        var info = snap.Info;
        if (!info.HasSaves) return "No story slots yet";
        var text = Regex.Replace(info.Title, @"[\p{C}]", "").Trim();
        if (text.Length > 52) text = text[..50] + "…";
        return $"{info.Slots.Count} {(info.Slots.Count == 1 ? "slot" : "slots")}  ·  {SaveScanner.FormatProgress(info.Progress)}  ·  {text}";
    }

    void EnableSaves()
    {
        selectSave.IsEnabled = runners.IsEnabled = !busy;
        exportSave.IsEnabled = importSave.IsEnabled = undoSave.IsEnabled = !busy && SelectedSave != null;
    }

    async Task ScanSaves()
    {
        int id = ++scanId;
        EnableSaves();
        if (SelectedSave is not { } home) { saveInfo.Text = "Choose your runner’s saves folder."; return; }
        Retro.Tip(runners, home.Folder);
        saveInfo.Text = "Reading slots…";
        string description;
        bool failed = false;
        try { description = Describe(await Task.Run(() => GameSaves.Inspect(home.Folder, false))); }
        catch (Exception e) { description = e.Message; failed = true; }
        if (id != scanId || closed) return;
        Log($"{home.Label} saves · {description}", failed ? "Error" : null);
        saveInfo.Text = description;
        Retro.Tip(saveInfo, description + "\n" + home.Folder);
    }

    void ShowHistory()
    {
        if (SelectedSave is not { } home || busy) return;
        try
        {
            var history = GameSaves.History(home.Folder);
            var items = Directory.Exists(history) ? Directory.GetDirectories(history).Where(d => Directory.Exists(Path.Combine(d, "saves")))
                .OrderByDescending(x => x, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            var menu = new ContextMenu { FontSize = 13, Placement = PlacementMode.BottomEdgeAlignedLeft };
            MenuItem Item(string header, Func<Task>? click)
            {
                var item = new MenuItem { Header = header, IsEnabled = click != null };
                if (click != null) item.Click += async (_, _) => await click();
                menu.Items.Add(item);
                return item;
            }
            if (items.Length == 0) Item("No backups yet", null);
            foreach (var item in items)
            {
                string path = Path.Combine(item, "saves");
                Item("Restore  ·  " + Path.GetFileName(item), () => Transfer(true, path));
            }
            menu.Items.Add(new Separator());
            if (items.Length > 0) Item("Open backup folder", () => {
                try { Desktop.Open(history); }
                catch (Exception e) { Fail(e); }
                return Task.CompletedTask;
            });
            Item("Import ZIP…", () => Transfer(true, useZip: true));
            Item("Export ZIP…", () => Transfer(false, useZip: true));
            menu.Open(undoSave);
        }
        catch (Exception e) { Fail(e); }
    }

    static string Listing(IReadOnlyList<string> items)
    {
        var shown = items.Take(4).Select(x => "  · " + x);
        return string.Join("\n", items.Count > 4 ? shown.Append($"  · and {items.Count - 4} more") : shown);
    }

    async Task Transfer(bool importing, string? backup = null, bool useZip = false)
    {
        if (busy || SelectedSave is not { } home) return;
        bool restoreBackup = backup != null;
        Busy(true);
        Cursor = Avalonia.Input.Cursor.Default;
        try
        {
            Patch.RequireClosed();
            var current = await Task.Run(() => GameSaves.Inspect(home.Folder, !importing));
            if (!importing)
            {
                if (!useZip)
                {
                    if (await PickFolder("Choose where to create “saves”, or select an empty folder named “saves”.") is not { } selection) return;
                    Patch.RequireClosed();
                    Status("Exporting and verifying the saves folder…");
                    string exported = await Task.Run(() => GameSaves.ExportFolder(current, selection));
                    Status("Exported to " + exported);
                    Retro.Tip(result, exported);
                    if (await Dialog.Ask(this, $"Exported {current.Info.Slots.Count} story slot(s) to\n{exported}\n\nOpen the saves folder?", "Export complete"))
                        Desktop.Open(exported);
                    return;
                }
                var output = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Export all story slots from " + home.Label,
                    SuggestedFileName = $"GTA VI - {home.Label.Replace(" / ", "-")} - {DateTime.Now:yyyy-MM-dd HHmmss}.zip",
                    DefaultExtension = "zip", ShowOverwritePrompt = false,
                    FileTypeChoices = [new FilePickerFileType("GTA VI save ZIP") { Patterns = ["*.zip"] }]
                });
                if (output?.TryGetLocalPath() is not { } dest) return;
                if (!dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) dest += ".zip";
                Patch.RequireClosed();
                Status("Exporting and verifying story slots…");
                await Task.Run(() => GameSaves.Export(current, dest));
                Status("Exported " + current.Info.Slots.Count + " story slot(s) to " + Path.GetFileName(dest));
                Log("ZIP saved to " + dest);
                return;
            }

            string path = backup ?? "";
            if (!restoreBackup && !useZip)
            {
                if (await PickFolder("Choose the folder named “saves” itself. Do not select its parent or a profile inside it.") is not { } picked) return;
                path = picked;
            }
            else if (useZip)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Preview a GTA VI save",
                    FileTypeFilter = [new FilePickerFileType("GTA VI save ZIP") { Patterns = ["*.zip"] }]
                });
                if (files.Count == 0 || files[0].TryGetLocalPath() is not { } zip) return;
                path = zip;
            }
            Status("Checking the save before import…");
            Log("Selected " + path);
            using var imported = restoreBackup ? null : await Task.Run(() => useZip ? GameSaves.OpenZip(path) : GameSaves.ImportFolder(path, current.Folder));
            var incoming = imported?.Save ?? await Task.Run(() => GameSaves.Inspect(path, false));
            var skipped = imported?.Skipped ?? [];
            foreach (var item in skipped) Log(item + " is not part of a GTA VI save and will not be imported.", "Skipped");
            string explanation;
            if (restoreBackup) explanation = "Restore this entire backup, including profile and settings?";
            else
            {
                var overlap = incoming.Info.Slots.Select(x => x.Container).Intersect(current.Info.Slots.Select(x => x.Container)).ToArray();
                string which = string.Join(", ", overlap.Select(x => x == "SARC0015" ? "Autosave" : x));
                explanation = overlap.Length == 0 ? "Add these story slots?" : "Replace matching slots?\n" + which;
                explanation += "\nOther slots, settings and profile files will stay unchanged.";
            }
            if (skipped.Count > 0)
                explanation += $"\n\nIgnoring {skipped.Count} unrelated {(skipped.Count == 1 ? "item" : "items")}. {(skipped.Count == 1 ? "It" : "They")} will not be imported:\n{Listing(skipped)}";
            string prompt = $"From\n{path}\n\nTo {home.Label}\n{home.Folder}\n\nCurrent   {Describe(current)}\nIncoming   {Describe(incoming)}\n\n{explanation}\n\nYour current saves will be backed up first.";
            if (!await Dialog.Ask(this, prompt, restoreBackup ? "Restore save backup" : "Import GTA VI save")) { Status("Cancelled. No saves changed."); return; }
            Status("Backing up saves and applying the change…");
            var saved = await Task.Run(() => GameSaves.Install(current, incoming, restoreBackup, Patch.RequireClosed));
            Status($"{(restoreBackup ? "Restored" : "Imported")} for {home.Label}. Your previous saves are under Backups.");
            Log("Previous saves backed up to " + saved);
            Retro.Tip(result, saved);
        }
        catch (Exception e)
        {
            Fail(e);
            if (e.Message.Length > 85) await Dialog.Tell(this, e.Message, "Game saves");
        }
        finally { Busy(false); await ScanSaves(); }
    }
}
