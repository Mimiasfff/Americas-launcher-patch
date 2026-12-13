using AmericasLauncher.Services;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Mimi;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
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
    string target = Path.Combine(AppContext.BaseDirectory, "Play");
    readonly TextBox source;
    readonly Button run, browse, change, replace, restore, saveMessage;
    readonly TextBox message;
    readonly Label result, output;
    bool ready, busy;

    public Patcher(float? previewScale = null)
    {
        Text = Title;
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
        output = Line("",193,220,306,31);
        void ShowTarget()
        {
            string shown = target.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~",StringComparison.OrdinalIgnoreCase);
            output.AutoEllipsis = true;
            output.Text = shown.Length <= 39 ? shown : "…" + shown[^38..];
            tip.SetToolTip(output,target);
        }
        ShowTarget();
        change = ActionButton("Change…",508,220,102,31);
        change.Click += async (_,_) => {
            using var pick = new FolderBrowserDialog { Description = "Choose where to create the Play folder", UseDescriptionForTitle = true };
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            target = Path.Combine(pick.SelectedPath,"Play");
            ShowTarget();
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
        Line("Shows under GTA VI next game. Save a blank message to clear it.",118,356,492,27);
        AddSavePanel();
        result = Line("Checking the patched copy…",54,543,559,37);
        run = ActionButton("Create patched copy",18,595,604,43);
        run.Click += async (_,_) => await ApplyOrRun();
        replace = ActionButton("Replace original…",18,647,296,34,true);
        restore = ActionButton("Restore original…",326,647,296,34,true);
        float zoom = Math.Min(DeviceDpi / 96f, (Screen.FromPoint(Cursor.Position).WorkingArea.Height - 80f) / H);
        ScaleUi(previewScale ?? zoom);
        FormClosed += (_,_) => { tip.Dispose(); flag.Dispose(); kitty.Dispose(); angel.Dispose(); };
        replace.Click += async (_, _) => await ChangeInstalled(false);
        restore.Click += async (_, _) => await ChangeInstalled(true);
        source.TextChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        AcceptButton = run;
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
                    result.Text = "Saved the source and notices.";
                } catch (Exception ex) { result.Text = ex.Message; }
            }
        };
        Shown += async (_, _) => { await Check(); await ScanSaves(); };
        FormClosing += (_, e) => e.Cancel = busy;
    }

    void ScaleUi(float factor)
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
        SuspendLayout();
        ClientSize = Size.Round(new SizeF(W*factor,H*factor));
        ResizeChildren(this);
        ResumeLayout();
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
            result.Text = message.Text.Length == 0 ? "Message cleared. Only GTA VI and play time will appear."
                : "Message saved for the next game. No need to patch again.";
        }
        catch (Exception e) { result.Text = e.Message; }
    }

    string OriginalPath => source.Text.Trim().Trim('"');

    void UpdateButtons()
    {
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
            result.Text = undo ? "Verifying the backup and restoring the launcher…" : "Checking files and backing up the original…";
            await Task.Run(() => {
                Patch.RequireClosed();
                Patch.Swap(file, target, undo);
            });
            result.Text = undo ? "Original restored. Use your usual shortcut to open it."
                               : "Installed and verified. Your usual shortcut now opens the patched launcher.";
        }
        catch (Exception e)
        {
            result.Text = e.Message;
            if (e.Message.Length > 130) MessageBox.Show(this, e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { Busy(false); }
    }

    void Busy(bool active)
    {
        busy = active;
        run.Enabled = browse.Enabled = change.Enabled = source.Enabled = saveMessage.Enabled = message.Enabled = !active;
        EnableSaves();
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
            result.Text = ready ? "Copy verified. Replacing the installed EXE will save a backup first."
                                : "Create a verified copy first. You can then replace the installed EXE.";
        }
        catch (Exception e) { result.Text = e.Message; }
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
                if (message.Text.Trim() != DiscordMessage.Load()) { result.Text = "Save or clear your unsaved Discord message before launching."; return; }
                if (Process.GetProcessesByName("AmericasLauncher").Length > 0)
                {
                    result.Text = "Finish playing and close Americas Launcher first. Your session is still open.";
                    return;
                }
                if (!await Task.Run(() => Patch.Ready(target))) { ready = false; throw new IOException("The copy changed. Choose a fresh destination."); }
                Process.Start(new ProcessStartInfo(Path.Combine(target, "AmericasLauncher.exe")) { WorkingDirectory = target, UseShellExecute = true });
                busy = false;
                Close();
                return;
            }
            var file = source.Text.Trim().Trim('"');
            if (!File.Exists(file)) { result.Text = "Browse to the original AmericasLauncher.exe first."; return; }
            result.Text = "Verifying the original and creating your patched copy…";
            await Task.Run(() => Patch.Create(file, target));
            ready = true;
            result.Text = "Copy verified. Replacing the installed EXE will save a backup first.";
        }
        catch (Exception e) { result.Text = e.Message; }
        finally { if (!IsDisposed) Busy(false); }
    }
}
