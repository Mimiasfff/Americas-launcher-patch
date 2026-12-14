using AmericasLauncher.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Mimi;

sealed partial class Patcher
{
    GlassButton picture = null!;

    void AddPictureButton()
    {
        picture = ActionButton("Picture…", 508, 356, 102, 31, true);
        AutomationProperties.SetHelpText(picture, "Choose a custom PNG for your Discord status.");
        picture.Click += async (_, _) => await ChoosePicture();
        ShowPicture();
    }

    async Task ChoosePicture()
    {
        if (busy) return;
        var dialog = new PictureWindow(DiscordImage.Load(), Width / Retro.W);
        if (!await dialog.ShowDialog<bool>(this)) return;
        string link = DiscordImage.Load();
        Status(link.Length == 0 ? "Default Discord picture set for the next game."
            : launcherExe != null ? "Discord picture saved for the next game. No need to patch again."
            : "Discord picture saved. Click Create patched copy so the launcher can show it.");
        Log(link.Length == 0 ? "Discord picture: default" : "Discord picture: " + link);
        ShowPicture();
        UpdatePlay();
    }

    void ShowPicture()
    {
        string link = DiscordImage.Load();
        Retro.Tip(picture, link.Length == 0 ? "Default Discord picture. Click to use your own PNG." : "Custom Discord picture: " + link);
    }

    sealed class PictureWindow : Window
    {
        const int DH = 470;
        const string DefaultNote = "Using the default picture. Paste a link to your PNG and click Check.";
        static readonly string[] Rules = [
            "PNG picture (.png). JPEG, GIF and WebP are not accepted here.",
            $"Square, from {DiscordPicture.Smallest} × {DiscordPicture.Smallest} to {DiscordPicture.Largest} × {DiscordPicture.Largest} pixels. Discord recommends 1024 × 1024.",
            "8 MB or smaller.",
            $"A direct https:// link to the PNG itself, up to {DiscordImage.MaxLength} characters.",
            "Anyone can open it without signing in. Discord loads it from the link, not your PC.",
            "On a host that keeps the file. Discord message attachment links expire.",
            "Everyone who can see your Discord status will see this picture."];
        readonly Canvas stage = new() { Width = Retro.W, Height = DH };
        readonly TextBox link;
        readonly RetroLabel note;
        readonly GlassButton check, save, reset, cancel;
        readonly Preview preview = new();
        string checkedLink = "";
        CancellationTokenSource? working;
        bool closed;

        public PictureWindow(string current, double factor)
        {
            Title = "Discord picture";
            Icon = Retro.Icon();
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = Retro.Ui;
            FontSize = 13;
            Width = Retro.W * factor;
            Height = DH * factor;
            stage.Children.Add(new Backdrop(Paint) { Width = Retro.W, Height = DH });
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = stage };
            for (int i = 0; i < Rules.Length; i++) Retro.Line(stage, Rules[i], 52, 54 + i * 22, 556, 22);
            AutomationProperties.SetName(preview, "Picture preview");
            Retro.Place(stage, preview, 34, 274, 112, 112);
            Retro.Line(stage, "Link", 162, 274, 46, 31, 13, true).Foreground = Retro.Berry;
            link = Retro.Field(stage, current, "Discord picture link", 210, 274, 292);
            link.MaxLength = DiscordImage.MaxLength;
            link.Watermark = "https://…/picture.png";
            check = Retro.ActionButton(stage, "Check", 510, 274, 98, 31, true);
            note = Retro.Line(stage, current.Length == 0 ? DefaultNote : "Checking your saved picture…", 162, 314, 446, 44);
            note.AtTop = true;
            Retro.Line(stage, "Leave the link blank to keep the default picture.", 162, 362, 446, 22, 12).Foreground = Retro.B("4B6F8A");
            save = Retro.ActionButton(stage, "Save picture", 18, 414, 196, 34);
            reset = Retro.ActionButton(stage, "Use default", 222, 414, 196, 34, true);
            cancel = Retro.ActionButton(stage, "Cancel", 426, 414, 196, 34, true);
            save.IsDefault = true;
            cancel.IsCancel = true;
            link.TextChanged += (_, _) => {
                string text = (link.Text ?? "").Trim();
                if (text == checkedLink && text.Length > 0) return;
                checkedLink = "";
                preview.Show(null);
                Say(text.Length == 0 ? DefaultNote : "Click Check to load the picture.", false);
            };
            check.Click += async (_, _) => await Check();
            save.Click += async (_, _) => await SaveLink();
            reset.Click += (_, _) => Finish("");
            cancel.Click += (_, _) => Close(false);
            Opened += async (_, _) => { if (current.Length > 0) await Check(); };
            Closing += (_, _) => working?.Cancel();
            Closed += (_, _) => { closed = true; preview.Show(null); };
        }

        void Paint(DrawingContext g)
        {
            g.FillRectangle(Retro.Sky, new Rect(0, 0, Retro.W, DH));
            Retro.Group(g, 14, 206, false, "PNG requirements");
            Retro.Group(g, 232, 168, true, "Your picture");
            for (int i = 0; i < Rules.Length; i++) Retro.Heart(g, 34, 61 + i * 22, 1);
            Retro.Glass(g, new Rect(0, DH - 10, Retro.W, 10), true);
        }

        void Say(string text, bool problem)
        {
            note.Text = text;
            note.Foreground = problem ? Retro.Berry : Retro.Ink;
            AutomationProperties.SetHelpText(note, text);
        }

        void Busy(bool on)
        {
            link.IsReadOnly = on;
            check.IsEnabled = save.IsEnabled = reset.IsEnabled = !on;
        }

        async Task<bool> Check()
        {
            working?.Cancel();
            var cts = working = new CancellationTokenSource();
            Busy(true);
            Say("Checking the link…", false);
            try
            {
                var info = await DiscordPicture.Fetch(link.Text ?? "", cts.Token);
                if (closed) return false;
                preview.Show(Thumbnail(info.Data));
                checkedLink = (link.Text ?? "").Trim();
                Say($"PNG  ·  {info.Width} × {info.Height}  ·  {Bytes(info.Data.Length)}. Ready to save.", false);
                return true;
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e)
            {
                if (closed) return false;
                checkedLink = "";
                preview.Show(null);
                Say(e.Message, true);
                return false;
            }
            finally
            {
                if (working == cts) working = null;
                cts.Dispose();
                if (!closed) Busy(false);
            }
        }

        async Task SaveLink()
        {
            string value = (link.Text ?? "").Trim();
            if (value.Length > 0 && value != checkedLink && !await Check()) return;
            Finish(value);
        }

        void Finish(string value)
        {
            try
            {
                DiscordImage.Save(value);
                Close(true);
            }
            catch (Exception e) { Say(e.Message, true); }
        }

        static string Bytes(int n) => n < 1 << 20 ? $"{Math.Max(1, n / 1024)} KB" : $"{n / 1048576.0:0.0} MB";

        static Bitmap Thumbnail(byte[] data)
        {
            try
            {
                using var stream = new MemoryStream(data);
                using var raw = new Bitmap(stream);
                return raw.CreateScaledBitmap(new PixelSize(224, 224), BitmapInterpolationMode.HighQuality);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                throw new InvalidDataException("The PNG could not be opened. It may be damaged.", e);
            }
        }
    }

    sealed class Preview : Control
    {
        Bitmap? shown;

        public void Show(Bitmap? image)
        {
            shown?.Dispose();
            shown = image;
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            var r = new Rect(Bounds.Size);
            g.FillRectangle(Brushes.White, r);
            Retro.Border(g, 0, 0, r.Width, r.Height, "E995B7");
            var inner = r.Deflate(3);
            if (shown != null)
            {
                Retro.Picture(g, shown, inner.X, inner.Y, inner.Width);
                return;
            }
            Retro.Fade(g, inner, "FFFFFF", "FFE4EF");
            var text = new FormattedText("Default\npicture", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Retro.Face(true), 13, Retro.Berry) { TextAlignment = TextAlignment.Center, MaxTextWidth = inner.Width };
            g.DrawText(text, new Point(inner.X, inner.Y + (inner.Height - text.Height) / 2));
        }
    }
}
