using AmericasLauncher.Services;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Mimi;

sealed partial class Patcher
{
    Button picture = null!;

    void AddPictureButton()
    {
        picture = ActionButton("Picture…",508,356,102,31,true);
        picture.AccessibleDescription = "Choose a custom PNG for your Discord status.";
        picture.Click += (_,_) => ChoosePicture();
        ShowPicture();
    }

    void ChoosePicture()
    {
        if (busy) return;
        using var window = new PictureWindow(DiscordImage.Load(), ClientSize.Width / (float)W) { Icon = Icon };
        if (window.ShowDialog(this) != DialogResult.OK) return;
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
        tip.SetToolTip(picture, link.Length == 0 ? "Default Discord picture. Click to use your own PNG." : "Custom Discord picture: " + link);
    }

    sealed class PictureWindow : Form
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
        readonly TextBox link;
        readonly Label note;
        readonly Button check, save, reset, cancel;
        readonly Panel preview;
        Image? shown;
        string checkedLink = "";
        CancellationTokenSource? working;

        public PictureWindow(string current, float factor)
        {
            Text = "Discord picture";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(W,DH);
            BackColor = C("E7F8FF");
            for (int i = 0; i < Rules.Length; i++) Line(Controls,Rules[i],52,54+i*22,556,22);
            preview = new Panel { Bounds = new Rectangle(34,274,112,112), BackColor = Color.White, Font = Face(13,true),
                AccessibleName = "Picture preview", AccessibleRole = AccessibleRole.Graphic };
            preview.Paint += (_,e) => DrawPreview(e.Graphics);
            Controls.Add(preview);
            Line(Controls,"Link",162,274,46,31,13,true).ForeColor = berry;
            link = Field(Controls,current,"Discord picture link",210,274,292);
            link.MaxLength = DiscordImage.MaxLength;
            link.PlaceholderText = "https://…/picture.png";
            check = ActionButton(Controls,"Check",510,274,98,31,true);
            note = Line(Controls,current.Length == 0 ? DefaultNote : "Checking your saved picture…",162,314,446,44);
            note.TextAlign = ContentAlignment.TopLeft;
            Line(Controls,"Leave the link blank to keep the default picture.",162,362,446,22,12).ForeColor = C("4B6F8A");
            save = ActionButton(Controls,"Save picture",18,414,196,34);
            reset = ActionButton(Controls,"Use default",222,414,196,34,true);
            cancel = ActionButton(Controls,"Cancel",426,414,196,34,true);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = save;
            CancelButton = cancel;
            link.TextChanged += (_,_) => {
                string text = link.Text.Trim();
                if (text == checkedLink && text.Length > 0) return;
                checkedLink = "";
                SetPreview(null);
                Say(text.Length == 0 ? DefaultNote : "Click Check to load the picture.", false);
            };
            check.Click += async (_,_) => await Check();
            save.Click += async (_,_) => await SaveLink();
            reset.Click += (_,_) => Finish("");
            Shown += async (_,_) => { if (current.Length > 0) await Check(); };
            FormClosing += (_,_) => working?.Cancel();
            FormClosed += (_,_) => SetPreview(null);
            Zoom(this,new SizeF(W,DH),factor);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            var state = g.Save();
            g.ScaleTransform(ClientSize.Width/(float)W, ClientSize.Height/(float)DH);
            using var sky = new HatchBrush(HatchStyle.LightDownwardDiagonal, C("D5F2FF"), C("E7F8FF"));
            g.FillRectangle(sky,0,0,W,DH);
            Group(g,14,206,false,"PNG requirements");
            Group(g,232,168,true,"Your picture");
            for (int i = 0; i < Rules.Length; i++) Heart(g,34,61+i*22,1);
            Glass(g,new Rectangle(0,DH-10,W,10),true);
            g.Restore(state);
        }

        void DrawPreview(Graphics g)
        {
            var r = preview.ClientRectangle;
            Border(g,0,0,r.Width,r.Height,"E995B7");
            var inner = Rectangle.Inflate(r,-3,-3);
            if (shown != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(shown,inner);
                return;
            }
            Fade(g,inner,"FFFFFF","FFE4EF");
            TextRenderer.DrawText(g,"Default\npicture",preview.Font,inner,berry,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        void SetPreview(Image? image)
        {
            shown?.Dispose();
            shown = image;
            preview.Invalidate();
        }

        void Say(string text, bool problem)
        {
            note.Text = text;
            note.ForeColor = problem ? berry : ink;
            note.AccessibleDescription = text;
        }

        void Busy(bool on)
        {
            link.ReadOnly = on;
            check.Enabled = save.Enabled = reset.Enabled = !on;
        }

        async Task<bool> Check()
        {
            working?.Cancel();
            var cts = working = new CancellationTokenSource();
            Busy(true);
            Say("Checking the link…", false);
            try
            {
                var info = await DiscordPicture.Fetch(link.Text, cts.Token);
                if (IsDisposed) return false;
                SetPreview(Thumbnail(info.Data));
                checkedLink = link.Text.Trim();
                Say($"PNG  ·  {info.Width} × {info.Height}  ·  {Bytes(info.Data.Length)}. Ready to save.", false);
                return true;
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e)
            {
                if (IsDisposed) return false;
                checkedLink = "";
                SetPreview(null);
                Say(e.Message, true);
                return false;
            }
            finally
            {
                if (working == cts) working = null;
                cts.Dispose();
                if (!IsDisposed) Busy(false);
            }
        }

        async Task SaveLink()
        {
            string value = link.Text.Trim();
            if (value.Length > 0 && value != checkedLink && !await Check()) return;
            Finish(value);
        }

        void Finish(string value)
        {
            try
            {
                DiscordImage.Save(value);
                DialogResult = DialogResult.OK;
            }
            catch (Exception e) { Say(e.Message, true); }
        }

        static string Bytes(int n) => n < 1 << 20 ? $"{Math.Max(1, n / 1024)} KB" : $"{n / 1048576.0:0.0} MB";

        static Image Thumbnail(byte[] data)
        {
            var small = new Bitmap(224,224);
            try
            {
                using var stream = new MemoryStream(data);
                using var raw = Image.FromStream(stream);
                using var g = Graphics.FromImage(small);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(raw,new Rectangle(0,0,224,224));
                return small;
            }
            catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException)
            {
                small.Dispose();
                throw new InvalidDataException("The PNG could not be opened. It may be damaged.", e);
            }
        }
    }
}
