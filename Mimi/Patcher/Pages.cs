using System.Text;

namespace Mimi;

sealed partial class Patcher
{
    const int LogLimit = 5000;
    const int ModsPage = 2, MimiPage = 3, LogPage = 4;
    readonly Control[][] pages = new Control[5][];
    readonly TabButton[] tabs = new TabButton[5];
    readonly List<string> logLines = new();
    int page;
    TextBox logBox = null!;
    Button copyLog = null!, saveLog = null!, clearLog = null!;

    void AddTabs()
    {
        string[] names = ["Patcher", "Play GTA VI", "Mods", "Mimi's Mods", "Log"];
        int[] x = [6, 80, 177, 232, 337], w = [72, 95, 53, 103, 42];
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            tabs[i] = new TabButton { Text = names[i], Bounds = new Rectangle(x[i],95,w[i],26), Font = Face(13,true),
                AccessibleName = names[i] + " tab", TabIndex = i };
            tabs[i].Click += (_,_) => ShowPage(index);
            Controls.Add(tabs[i]);
        }
    }

    void ShowPage(int index)
    {
        page = index;
        SuspendLayout();
        for (int i = 0; i < pages.Length; i++)
        {
            tabs[i].Active = i == index;
            foreach (var control in pages[i]) control.Visible = i == index;
        }
        ResumeLayout();
        AcceptButton = index switch { 0 => run, 1 => play, LogPage => copyLog, _ => null };
        Invalidate();
        if (index == 1) _ = RefreshPlay();
        if (index == LogPage) { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); }
        if (index == ModsPage && !catalogLoaded) _ = LoadMods();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & ~Keys.Shift) == (Keys.Control | Keys.Tab))
        {
            ShowPage((page + ((keyData & Keys.Shift) != 0 ? pages.Length - 1 : 1)) % pages.Length);
            tabs[page].Focus();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void AddLogPage()
    {
        var frame = new Panel { Bounds = new Rectangle(30,170,580,346), BackColor = Color.White };
        frame.Paint += (_,e) => Border(e.Graphics,0,0,frame.Width,frame.Height,"8DAFC8");
        logBox = new TextBox { Bounds = new Rectangle(6,5,570,337), Multiline = true, ReadOnly = true, WordWrap = true,
            ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = ink,
            Font = new Font("Lucida Console", 11, FontStyle.Regular, GraphicsUnit.Pixel), MaxLength = 0, AccessibleName = "Activity log" };
        frame.Controls.Add(logBox);
        Controls.Add(frame);
        copyLog = ActionButton("Copy log",18,595,604,43);
        saveLog = ActionButton("Save log…", 18, 647, 178, 34, true);
        switchPlay = ActionButton("Undo Play update", 206, 647, 228, 34);
        switchPlay.Click += async (_, _) => await TogglePlay();
        clearLog = ActionButton("Clear log", 444, 647, 178, 34, true);
        tip.SetToolTip(copyLog,"Copy the whole log to the clipboard.");
        tip.SetToolTip(saveLog,"Save the log as a text file.");
        copyLog.Click += (_,_) => {
            if (logLines.Count == 0) { Status("Nothing has been logged yet."); return; }
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, logLines));
                result.Text = $"Copied {logLines.Count} log {(logLines.Count == 1 ? "line" : "lines")} to the clipboard.";
            }
            catch (Exception e) { Fail(e); }
        };
        saveLog.Click += (_,_) => {
            using var dialog = new SaveFileDialog { FileName = $"Mimi-Patcher-log {DateTime.Now:yyyy-MM-dd HHmmss}.txt",
                Filter = "Text file|*.txt", DefaultExt = "txt", AddExtension = true, OverwritePrompt = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllLines(dialog.FileName, logLines, new UTF8Encoding(false));
                Status("Saved the log to " + Path.GetFileName(dialog.FileName));
            }
            catch (Exception e) { Fail(e); }
        };
        clearLog.Click += (_,_) => {
            logLines.Clear();
            logBox.Clear();
            Log("Log cleared.");
        };
    }

    void Status(string text)
    {
        result.Text = text;
        Log(text);
    }

    void Fail(Exception e)
    {
        string detail = e.Message;
        for (var inner = e.InnerException; inner != null; inner = inner.InnerException) detail += " · " + inner.Message;
        Log(detail, "Error");
        result.Text = e.Message;
    }

    void Log(string text, string? kind = null) => Log([text], kind);

    void Log(IReadOnlyList<string> texts, string? kind)
    {
        if (IsDisposed || texts.Count == 0) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => Log(texts, kind)); }
            catch (InvalidOperationException) { }
            return;
        }
        string stamp = $"[{DateTime.Now:HH:mm:ss}] " + (kind == null ? "" : kind + " · ");
        var added = new List<string>();
        foreach (var text in texts)
        {
            var parts = text.ReplaceLineEndings("\n").Split('\n');
            added.Add(stamp + parts[0]);
            added.AddRange(parts.Skip(1).Where(p => p.Length > 0).Select(p => "           " + p));
        }
        logLines.AddRange(added);
        if (logLines.Count > LogLimit)
        {
            logLines.RemoveRange(0, logLines.Count - LogLimit + 500);
            logBox.Text = string.Join(Environment.NewLine, logLines) + Environment.NewLine;
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
            return;
        }
        logBox.AppendText(string.Join(Environment.NewLine, added) + Environment.NewLine);
    }
}
