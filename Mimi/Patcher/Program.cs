using AmericasLauncher.Services;
using System.Diagnostics;
using System.Drawing.Drawing2D;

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
        ApplicationConfiguration.Initialize();
        using var window = new Patcher();
        Application.Run(window);
        return 0;
    }
}

sealed partial class Patcher : Form
{
    const string Title = "Mimi's Americas Launcher Patcher";
    internal static readonly string Version = Application.ProductVersion.Split('+')[0];
    string target = Path.Combine(AppContext.BaseDirectory, "Play");
    readonly TextBox source;
    readonly Button browse, change, reveal, saveMessage;
    Button run = null!, replace = null!, restore = null!;
    readonly TextBox message;
    readonly Label result, output;
    bool ready, busy;

    public Patcher(float? previewScale = null)
    {
        Text = $"{Title} {Version}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(W,H);
        BackColor = C("E7F8FF");
        Line("Original",118,178,76,31,13,true);
        source = Field(FindOriginal(), "Installed launcher", 178);
        void RefreshPath()
        {
            tip.SetToolTip(source,source.Text);
            source.Select(source.Text.Length,0);
            source.ScrollToCaret();
        }
        RefreshPath();
        browse = ActionButton("Browse…",508,178,102,31);
        browse.Click += (_,_) => {
            using var picker = new OpenFileDialog { Filter = "Americas Launcher|AmericasLauncher.exe|Applications|*.exe" };
            if (picker.ShowDialog(this) == DialogResult.OK) { source.Text = picker.FileName; RefreshPath(); }
        };
        Line("Patched",118,220,76,31,13,true);
        output = Line("",193,220,176,31);
        output.AutoEllipsis = true;
        reveal = ActionButton("Show in folder",375,220,124,31);
        reveal.AccessibleDescription = "Select the patched AmericasLauncher.exe in File Explorer.";
        reveal.Click += (_,_) => RevealPatchedCopy();
        change = ActionButton("Change…",508,220,102,31);
        change.Click += async (_,_) => {
            using var pick = new FolderBrowserDialog { Description = "Choose where to create the Play folder", UseDescriptionForTitle = true };
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            target = Path.Combine(pick.SelectedPath,"Play");
            await Check();
        };

        Line("Message",118,319,76,31,13,true).ForeColor = berry;
        message = Field(DiscordMessage.Load(), "Optional Discord message", 319);
        message.MaxLength = 128;
        message.PlaceholderText = "Optional, e.g. Driving around Vice City";
        saveMessage = ActionButton("Save",508,319,102,31,true);
        saveMessage.Click += (_,_) => SaveMessage();
        message.KeyDown += (_, e) => {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveMessage(); }
        };
        Line("Shows under GTA VI next game. Save it blank to clear it.",118,356,382,27);
        AddPictureButton();
        AddSavePanel();
        var home = Controls.Cast<Control>().ToList();
        result = Line("Checking the patched copy…",54,543,559,37);
        home.AddRange(Page(() => {
            run = ActionButton("Create patched copy",18,595,604,43);
            replace = ActionButton("Replace original…",18,647,296,34,true);
            restore = ActionButton("Restore original…",326,647,296,34,true);
        }));
        pages[0] = home.ToArray();
        pages[1] = Page(AddPlayPage);
        pages[2] = Page(AddLogPage);
        AddTabs();
        AddUpdater();
        run.Click += async (_,_) => await ApplyOrRun();
        float zoom = Math.Min(DeviceDpi / 96f, (Screen.FromPoint(Cursor.Position).WorkingArea.Height - 80f) / H);
        ScaleUi(previewScale ?? zoom);
        FormClosed += (_,_) => { watching?.Cancel(); tip.Dispose(); flag.Dispose(); kitty.Dispose(); angel.Dispose(); };
        replace.Click += async (_, _) => await ChangeInstalled(false);
        restore.Click += async (_, _) => await ChangeInstalled(true);
        source.TextChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        ShowPage(0);
        KeyPreview = true;
        KeyDown += (_, e) => {
            if (e.KeyCode == Keys.F1) {
                e.Handled = true;
                using var dialog = new SaveFileDialog { FileName = "Mimi-Patcher-source.zip", Filter = "Source archive|*.zip", OverwritePrompt = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try {
                    using var contents = typeof(Patcher).Assembly.GetManifestResourceStream("source.zip")!;
                    using var to = dialog.OpenFile();
                    contents.CopyTo(to);
                    Status("Saved the source and notices.");
                    Log("Source archive saved to " + dialog.FileName);
                } catch (Exception ex) { Fail(ex); }
            }
        };
        Log($"{Title} {Version} started from {Application.ExecutablePath}");
        Shown += async (_, _) => { await Check(); await ScanSaves(); await RefreshPlay(); };
        FormClosing += (_, e) => e.Cancel = busy;
    }

    Control[] Page(Action build)
    {
        int mark = Controls.Count;
        build();
        return Controls.Cast<Control>().Skip(mark).ToArray();
    }

    void ScaleUi(float factor) => Zoom(this,new SizeF(W,H),factor);

    static void Zoom(Control root, SizeF design, float factor)
    {
        if (Math.Abs(factor - 1) < .01f) return;
        void ResizeChildren(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                var b = child.Bounds;
                child.Font = new Font(child.Font.FontFamily, child.Font.Size*factor,child.Font.Style,GraphicsUnit.Pixel);
                child.Bounds = Rectangle.Round(new RectangleF(b.X*factor,b.Y*factor,b.Width*factor,b.Height*factor));
                ResizeChildren(child);
            }
        }
        root.SuspendLayout();
        root.ClientSize = Size.Round(new SizeF(design.Width*factor,design.Height*factor));
        ResizeChildren(root);
        root.ResumeLayout();
    }

    static string FindOriginal()
    {
        foreach (var p in Process.GetProcessesByName("AmericasLauncher"))
        {
            using (p) try { if (p.MainModule?.FileName is string file && !file.Contains(@"\Play\", StringComparison.OrdinalIgnoreCase)) return file; } catch { }
        }
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try { return Directory.EnumerateDirectories(downloads, "AmericasLauncher*")
            .Select(dir => Path.Combine(dir, "AmericasLauncher.exe")).FirstOrDefault(File.Exists) ?? ""; }
        catch { return ""; }
    }

    void SaveMessage()
    {
        try
        {
            DiscordMessage.Save(message.Text);
            message.Text = message.Text.Trim();
            Status(message.Text.Length == 0 ? "Message cleared. Only GTA VI and play time will appear."
                : "Message saved for the next game. No need to patch again.");
            UpdatePlay();
        }
        catch (Exception e) { Fail(e); }
    }

    string OriginalPath => source.Text.Trim().Trim('"');

    string PatchedPath => Path.Combine(target, Patch.Exe);

    void ShowTarget()
    {
        var parent = Directory.GetParent(target);
        output.Text = parent?.Parent == null ? target : Path.Combine("…",parent.Name,Path.GetFileName(target));
        if (TextRenderer.MeasureText(output.Text,output.Font).Width > output.Width)
            output.Text = Path.Combine("…",Path.GetFileName(target));
        tip.SetToolTip(output,PatchedPath);
        tip.SetToolTip(reveal,ready ? "Select " + PatchedPath : "Create a patched copy first.");
    }

    void RevealPatchedCopy()
    {
        if (busy || !ready) return;
        string file = PatchedPath;
        if (!File.Exists(file))
        {
            ready = false;
            UpdateButtons();
            Status("The patched EXE has moved. Choose its location or create a new copy.");
            return;
        }
        try
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var process = Process.Start(new ProcessStartInfo(explorer, $"/select,\"{file}\"") { UseShellExecute = false });
            Status("Selected AmericasLauncher.exe in File Explorer.");
        }
        catch (Exception ex)
        {
            Status("Could not open File Explorer. The full path is in the Patched tooltip.");
            MessageBox.Show(this, ex.Message + "\n\n" + file, "Show in folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void UpdateButtons()
    {
        ShowTarget();
        reveal.Enabled = !busy && ready;
        bool selected = File.Exists(OriginalPath);
        replace.Enabled = !busy && ready && selected;
        restore.Enabled = !busy && selected && File.Exists(Patch.Backup(OriginalPath));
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
            var answer = MessageBox.Show(this,
                $"{question}\n\n{file}\n\nBackup file\n{Patch.Backup(file)}\n\nYour shortcuts will keep working. Only the EXE changes.",
                action, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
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
            if (e.Message.Length > 130) MessageBox.Show(this, e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { Busy(false); }
    }

    void Busy(bool active)
    {
        busy = active;
        run.Enabled = browse.Enabled = change.Enabled = source.Enabled = saveMessage.Enabled = message.Enabled = picture.Enabled = !active;
        EnableSaves();
        UpdatePlay();
        UseWaitCursor = active;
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
            Status(ready ? "Copy verified. Replacing the installed EXE will save a backup first."
                 : older ? "This Play copy is an older Mimi build. Create patched copy updates it."
                 : "Create a verified copy first. You can then replace the installed EXE.");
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
                if (message.Text.Trim() != DiscordMessage.Load()) { Status("Save or clear your unsaved Discord message before launching."); return; }
                if (Process.GetProcessesByName("AmericasLauncher").Length > 0)
                {
                    Status("Finish playing and close Americas Launcher first. Your session is still open.");
                    return;
                }
                if (!await Task.Run(() => Patch.Ready(target))) { ready = false; throw new IOException("The copy changed. Choose a fresh destination."); }
                Log("Opening " + PatchedPath);
                Process.Start(new ProcessStartInfo(PatchedPath) { WorkingDirectory = target, UseShellExecute = true });
                busy = false;
                Close();
                return;
            }
            var file = source.Text.Trim().Trim('"');
            if (!File.Exists(file)) { Status("Browse to the original AmericasLauncher.exe first."); return; }
            Status("Verifying the original and creating your patched copy…");
            await Task.Run(() => Patch.Create(file, target));
            ready = true;
            Status("Copy verified. Replacing the installed EXE will save a backup first.");
            Log("Patched copy created at " + PatchedPath);
            await RefreshPlay();
        }
        catch (Exception e) { Fail(e); }
        finally { if (!IsDisposed) Busy(false); }
    }
}
