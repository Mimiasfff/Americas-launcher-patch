using AmericasLauncher.Services;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Mimi;

sealed partial class Patcher
{
    sealed record SaveHome(string Label, string Folder)
    {
        public override string ToString() => Label;
    }

    readonly ComboBox runners = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Save folder" };
    Button exportSave = null!, importSave = null!, undoSave = null!, selectSave = null!;
    Label saveInfo = null!;
    int scanId;
    SaveHome? SelectedSave => runners.SelectedItem as SaveHome;

    void AddSavePanel()
    {
        runners.Font = Face(13);
        runners.ForeColor = ink;
        runners.Bounds = new Rectangle(30,447,177,27);
        Controls.Add(runners);
        saveInfo = Line("",213,441,286,34);
        saveInfo.AutoEllipsis = true;
        selectSave = ActionButton("Folder…",508,443,102,30);
        exportSave = ActionButton("Export folder…",30,484,186,33);
        importSave = ActionButton("Import folder…",227,484,186,33,true);
        undoSave = ActionButton("Backups…",424,484,186,33);
        tip.SetToolTip(selectSave,"Select the runner’s active folder named saves.");
        tip.SetToolTip(exportSave,"Export story slots to a new or empty saves folder.");
        tip.SetToolTip(importSave,"Select the folder named saves to preview its story slots.");
        tip.SetToolTip(undoSave,"Restore a dated backup or use a ZIP file.");
        void Add(string label, string path)
        {
            if (!Directory.Exists(path) || runners.Items.Cast<SaveHome>().Any(x=>string.Equals(x.Folder,path,StringComparison.OrdinalIgnoreCase))) return;
            runners.Items.Add(new SaveHome(label,path));
        }

        if (Environment.GetEnvironmentVariable("LARP_DATA_DIR") is { Length: > 0 } env && Path.IsPathFullyQualified(env))
            Add("Vodka · custom",Path.Combine(env,"7952987A","saves"));
        foreach (var (name,label) in new[] {
            ("larp","Vodka / Larp"), ("vodka","Vodka"), ("victory","VIctory"), ("revictory","ReVIctory"),
            ("victory-fork","VIctory fork"), ("darner","Darner"), ("CNF-Larp","CNF"),
            ("CNF-Larp-AMD","Larp AMD"), ("CNF-Larp-Community","Larp Community") })
            Add(label,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),name,"data","7952987A","saves"));
        if (runners.Items.Count>0) runners.SelectedIndex=0;
        runners.SelectedIndexChanged += async (_,_) => await ScanSaves();
        selectSave.Click += (_,_) => {
            using var dialog = new FolderBrowserDialog { Description = "Select the active folder named saves for your runner", UseDescriptionForTitle=true, ShowNewFolderButton=false };
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            string folder;
            try { folder=GameSaves.SavesFolder(dialog.SelectedPath); }
            catch (Exception e) { Fail(e); return; }
            Add("Custom "+ (runners.Items.Count+1),folder);
            Log("Added saves folder "+folder);
            runners.SelectedItem = runners.Items.Cast<SaveHome>().FirstOrDefault(x=>string.Equals(x.Folder,folder,StringComparison.OrdinalIgnoreCase));
        };
        exportSave.Click += async (_,_)=>await Transfer(false);
        importSave.Click += async (_,_)=>await Transfer(true);
        undoSave.Click += (_,_)=>ShowHistory();
    }

    static string Describe(GameSaves.Snapshot snap)
    {
        var info=snap.Info;
        if (!info.HasSaves) return "No story slots yet";
        var text = Regex.Replace(info.Title,@"[\p{C}]","").Trim();
        if (text.Length>52) text=text[..50]+"…";
        return $"{info.Slots.Count} {(info.Slots.Count==1?"slot":"slots")}  ·  {SaveScanner.FormatProgress(info.Progress)}  ·  {text}";
    }

    void EnableSaves()
    {
        selectSave.Enabled = runners.Enabled = !busy;
        exportSave.Enabled = importSave.Enabled = undoSave.Enabled = !busy && SelectedSave!=null;
    }

    async Task ScanSaves()
    {
        int id=++scanId;
        EnableSaves();
        if (SelectedSave is not { } home) { saveInfo.Text = "Choose your runner’s saves folder."; return; }
        tip.SetToolTip(runners,home.Folder);
        saveInfo.Text = "Reading slots…";
        string description;
        bool failed = false;
        try { description = Describe(await Task.Run(()=>GameSaves.Inspect(home.Folder,false))); }
        catch (Exception e) { description=e.Message; failed=true; }
        if (id!=scanId || IsDisposed) return;
        Log($"{home.Label} saves · {description}", failed ? "Error" : null);
        saveInfo.Text=description;
        tip.SetToolTip(saveInfo,description+"\n"+home.Folder);
    }

    void ShowHistory()
    {
        if (SelectedSave is not { } home || busy) return;
        try
        {
            var history=GameSaves.History(home.Folder);
            var items=Directory.Exists(history) ? Directory.GetDirectories(history).Where(d=>Directory.Exists(Path.Combine(d,"saves")))
                .OrderByDescending(x=>x).ToArray() : Array.Empty<string>();
            var menu=new ContextMenuStrip();
            if(items.Length==0) menu.Items.Add("No backups yet").Enabled=false;
            foreach (var item in items)
            {
                string path=Path.Combine(item,"saves");
                menu.Items.Add("Restore  ·  "+Path.GetFileName(item),null,async (_,_)=>await Transfer(true,path));
            }
            menu.Items.Add(new ToolStripSeparator());
            if(items.Length>0) menu.Items.Add("Open backup folder",null,(_,_)=>{
                try { Process.Start(new ProcessStartInfo(history){UseShellExecute=true}); }
                catch(Exception e){Fail(e);}
            });
            menu.Items.Add("Import ZIP…",null,async (_,_)=>await Transfer(true,useZip:true));
            menu.Items.Add("Export ZIP…",null,async (_,_)=>await Transfer(false,useZip:true));
            menu.Closed += (_,_) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(undoSave,0,undoSave.Height);
        }
        catch(Exception e){Fail(e);}
    }

    static string Listing(IReadOnlyList<string> items)
    {
        var shown = items.Take(4).Select(x => "  · " + x);
        return string.Join("\n", items.Count > 4 ? shown.Append($"  · and {items.Count-4} more") : shown);
    }

    async Task Transfer(bool importing,string? backup=null,bool useZip=false)
    {
        if (busy || SelectedSave is not { } home) return;
        bool restoreBackup=backup!=null;
        Busy(true);
        UseWaitCursor=false;
        try
        {
            Patch.RequireClosed();
            var current = await Task.Run(()=>GameSaves.Inspect(home.Folder,!importing));
            if (!importing)
            {
                if (!useZip)
                {
                    using var folder = new FolderBrowserDialog {
                        Description="Choose where to create “saves”, or select an empty folder named “saves”.",
                        UseDescriptionForTitle=true, ShowNewFolderButton=true
                    };
                    if(folder.ShowDialog(this)!=DialogResult.OK)return;
                    string selection=folder.SelectedPath;
                    Patch.RequireClosed();
                    Status("Exporting and verifying the saves folder…");
                    string exported=await Task.Run(()=>GameSaves.ExportFolder(current,selection));
                    Status("Exported to "+exported);
                    tip.SetToolTip(result,exported);
                    if (MessageBox.Show(this,$"Exported {current.Info.Slots.Count} story slot(s) to\n{exported}\n\nOpen the saves folder?",
                        "Export complete",MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes)
                        Process.Start(new ProcessStartInfo(exported){UseShellExecute=true});
                    return;
                }
                using var output=new SaveFileDialog { Title="Export all story slots from "+home.Label,
                    FileName=$"GTA VI - {home.Label.Replace(" / ","-")} - {DateTime.Now:yyyy-MM-dd HHmmss}.zip",
                    Filter="GTA VI save ZIP|*.zip",DefaultExt="zip", AddExtension=true,OverwritePrompt=false };
                if(output.ShowDialog(this)!=DialogResult.OK)return;
                Patch.RequireClosed();
                Status("Exporting and verifying story slots…");
                string dest=output.FileName;
                await Task.Run(()=>GameSaves.Export(current,dest));
                Status("Exported "+current.Info.Slots.Count+" story slot(s) to "+Path.GetFileName(dest));
                Log("ZIP saved to "+dest);
                return;
            }

            string path = backup ?? "";
            if (!restoreBackup && !useZip)
            {
                using var picker = new FolderBrowserDialog {
                    Description="Choose the folder named “saves” itself. Do not select its parent or a profile inside it.",
                    UseDescriptionForTitle=true, ShowNewFolderButton=false
                };
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                path=picker.SelectedPath;
            }
            else if (useZip)
            {
                using var picker=new OpenFileDialog { Title="Preview a GTA VI save",Filter="GTA VI save ZIP|*.zip" };
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                path=picker.FileName;
            }
            Status("Checking the save before import…");
            Log("Selected "+path);
            using var imported=restoreBackup ? null : await Task.Run(()=>useZip ? GameSaves.OpenZip(path) : GameSaves.ImportFolder(path,current.Folder));
            var incoming=imported?.Save ?? await Task.Run(()=>GameSaves.Inspect(path,false));
            var skipped=imported?.Skipped ?? [];
            foreach (var item in skipped) Log(item+" is not part of a GTA VI save and will not be imported.","Skipped");
            string explanation;
            if (restoreBackup) explanation="Restore this entire backup, including profile and settings?";
            else
            {
                var overlap=incoming.Info.Slots.Select(x=>x.Container).Intersect(current.Info.Slots.Select(x=>x.Container)).ToArray();
                string which=string.Join(", ",overlap.Select(x=>x=="SARC0015"?"Autosave":x));
                explanation = overlap.Length==0 ? "Add these story slots?" : "Replace matching slots?\n"+which;
                explanation+="\nOther slots, settings and profile files will stay unchanged.";
            }
            if (skipped.Count>0)
                explanation+=$"\n\nIgnoring {skipped.Count} unrelated {(skipped.Count==1?"item":"items")}. {(skipped.Count==1?"It":"They")} will not be imported:\n{Listing(skipped)}";
            string prompt=$"From\n{path}\n\nTo {home.Label}\n{home.Folder}\n\nCurrent   {Describe(current)}\nIncoming   {Describe(incoming)}\n\n{explanation}\n\nYour current saves will be backed up first.";
            var answer=MessageBox.Show(this,prompt,restoreBackup?"Restore save backup":"Import GTA VI save",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
            if(answer!=DialogResult.Yes){Status("Cancelled. No saves changed.");return;}
            Status("Backing up saves and applying the change…");
            var saved=await Task.Run(()=>GameSaves.Install(current,incoming,restoreBackup,Patch.RequireClosed));
            Status($"{(restoreBackup?"Restored":"Imported")} for {home.Label}. Your previous saves are under Backups.");
            Log("Previous saves backed up to "+saved);
            tip.SetToolTip(result,saved);
        }
        catch(Exception e)
        {
            Fail(e);
            if(e.Message.Length>85)MessageBox.Show(this,e.Message,"Game saves",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        finally { Busy(false); await ScanSaves(); }
    }
}
