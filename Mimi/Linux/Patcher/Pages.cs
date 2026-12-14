using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text;

namespace Mimi;

sealed partial class Patcher
{
    const int LogLimit = 5000;
    readonly Control[][] pages = new Control[3][];
    readonly TabButton[] tabs = new TabButton[3];
    readonly List<string> logLines = new();
    int page;
    TextBox logBox = null!;
    GlassButton copyLog = null!, saveLog = null!, clearLog = null!;

    void PaintBackground(DrawingContext g)
    {
        g.FillRectangle(Retro.Sky, new Rect(0, 0, Retro.W, Retro.H));
        Retro.Header(g);
        g.DrawText(Retro.Text("F1  source   |   Linux 0.1.7", 13, true, Retro.Berry), new Point(458, 100));
        if (page == 0)
        {
            Retro.Group(g, 136, 130, false, "Launcher files");
            Retro.Group(g, 278, 116, true, "Customise Discord status");
            Retro.Picture(g, Retro.Kitty, 21, 168, 96);
            Retro.Picture(g, Retro.Angel, 31, 312, 79);
            Retro.Group(g, 406, 122, false, "GTA VI saves");
        }
        else if (page == 1)
        {
            Retro.Group(g, 136, 212, false, "Play GTA VI");
            Retro.Group(g, 360, 168, true, "Before you play");
            Retro.Picture(g, Retro.Kitty, 21, 168, 96);
            Retro.Picture(g, Retro.Angel, 31, 398, 79);
        }
        else Retro.Group(g, 136, 392, false, "Activity log");
        g.FillRectangle(Brushes.White, new Rect(18, 540, 604, 43));
        Retro.Border(g, 18, 540, 604, 43, "85BCDA");
        Retro.Heart(g, 30, 555, 2);
        Retro.Glass(g, new Rect(0, 692, Retro.W, 10), true);
    }

    void AddTabs()
    {
        string[] names = ["Patcher", "Play GTA VI", "Log"];
        int[] x = [12, 112, 232], w = [94, 114, 62];
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            tabs[i] = Retro.Place(stage, new TabButton { Content = names[i] }, x[i], 95, w[i], 26);
            AutomationProperties.SetName(tabs[i], names[i] + " tab");
            tabs[i].Click += (_, _) => ShowPage(index);
        }
    }

    void ShowPage(int index)
    {
        page = index;
        for (int i = 0; i < pages.Length; i++)
        {
            tabs[i].Active = i == index;
            foreach (var control in pages[i]) control.IsVisible = i == index;
        }
        run.IsDefault = index == 0;
        play.IsDefault = index == 1;
        copyLog.IsDefault = index == 2;
        stage.Children[0].InvalidateVisual();
        if (index == 1) _ = RefreshPlay();
        if (index == 2) ScrollLog();
    }

    void AddLogPage()
    {
        logBox = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            Background = Brushes.White, Foreground = Retro.Ink, FontFamily = Retro.Mono, FontSize = 11, Padding = new Thickness(5, 4),
            VerticalContentAlignment = VerticalAlignment.Top, CaretBrush = Brushes.Transparent
        };
        ScrollViewer.SetVerticalScrollBarVisibility(logBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Visible);
        AutomationProperties.SetName(logBox, "Activity log");
        Retro.Place(stage, new Border { Background = Brushes.White, BorderBrush = Retro.B("8DAFC8"), BorderThickness = new Thickness(1), Child = logBox }, 30, 170, 580, 346);
        copyLog = ActionButton("Copy log", 18, 595, 604, 43);
        saveLog = ActionButton("Save log…", 18, 647, 296, 34, true);
        clearLog = ActionButton("Clear log", 326, 647, 296, 34, true);
        Retro.Tip(copyLog, "Copy the whole log to the clipboard.");
        Retro.Tip(saveLog, "Save the log as a text file.");
        copyLog.Click += async (_, _) => {
            if (logLines.Count == 0) { Status("Nothing has been logged yet."); return; }
            try
            {
                if (Clipboard is not { } clipboard) throw new InvalidOperationException("The clipboard is not available.");
                await clipboard.SetTextAsync(string.Join(Environment.NewLine, logLines));
                result.Text = $"Copied {logLines.Count} log {(logLines.Count == 1 ? "line" : "lines")} to the clipboard.";
            }
            catch (Exception e) { Fail(e); }
        };
        saveLog.Click += async (_, _) => {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the log", SuggestedFileName = $"Mimi-Patcher-log {DateTime.Now:yyyy-MM-dd HHmmss}.txt", DefaultExtension = "txt",
                ShowOverwritePrompt = true, FileTypeChoices = [new FilePickerFileType("Text file") { Patterns = ["*.txt"] }]
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            try
            {
                File.WriteAllLines(path, logLines, new UTF8Encoding(false));
                Status("Saved the log to " + Path.GetFileName(path));
            }
            catch (Exception e) { Fail(e); }
        };
        clearLog.Click += (_, _) => {
            logLines.Clear();
            logBox.Text = "";
            Log("Log cleared.");
        };
    }

    void ScrollLog()
    {
        logBox.CaretIndex = logBox.Text?.Length ?? 0;
        Dispatcher.UIThread.Post(() => logBox.CaretIndex = logBox.Text?.Length ?? 0, DispatcherPriority.Background);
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
        if (closed || texts.Count == 0) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Log(texts, kind));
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
        }
        else logBox.Text += string.Join(Environment.NewLine, added) + Environment.NewLine;
        if (page == 2) ScrollLog();
    }
}
