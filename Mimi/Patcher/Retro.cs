using System.Drawing.Drawing2D;
using System.Reflection;

namespace Mimi;

sealed partial class Patcher
{
    const int W = 640, H = 702;
    static Color C(string hex) => ColorTranslator.FromHtml("#" + hex);
    static readonly Color ink = C("12476C"), berry = C("942957");
    readonly Image flag = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("trans-flag.png")!);
    readonly Image kitty = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("kitty.png")!);
    readonly Image angel = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("angel.png")!);
    readonly ToolTip tip = new();
    static Font Face(int pixels, bool bold = false) => new("Tahoma", pixels, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    static void Fade(Graphics g, Rectangle r, string top, string bottom)
    {
        using var fill = new LinearGradientBrush(r, C(top), C(bottom), 90f);
        g.FillRectangle(fill, r);
    }

    static void Glass(Graphics g, Rectangle r, bool pink)
    {
        Fade(g, r, pink ? "FFE4EF" : "D8F9FF", pink ? "F9ABCD" : "71D1F8");
        int half = r.Height / 2;
        Fade(g, new Rectangle(r.X, r.Y+half, r.Width, r.Height-half), pink ? "F78DB9" : "4CC1F2", pink ? "FFD2E4" : "AEECFF");
        g.DrawLine(Pens.White, r.Left, r.Top+1, r.Right, r.Top+1);
    }

    static void Border(Graphics g, int x, int y, int width, int height, string hex)
    {
        using var edge = new Pen(C(hex));
        g.DrawRectangle(edge, x, y, width-1, height-1);
    }

    static void Heart(Graphics g, int x, int y, int scale)
    {
        string[] bits = [".##..##.", "#++##++#", "#%+++++#", "#++++++#", ".#++++#.", "..#++#..", "...##..."];
        using var edge = new SolidBrush(C("AB3465"));
        using var fill = new SolidBrush(C("FF6599"));
        for (int row=0; row<bits.Length; row++) for (int col=0; col<8; col++)
        {
            var s = bits[row][col];
            if (s != '.') g.FillRectangle(s=='#' ? edge : s=='%' ? Brushes.White : fill, x+col*scale, y+row*scale, scale, scale);
        }
    }

    static void Shine(Graphics g, int x, int y, int r)
    {
        g.FillPolygon(Brushes.White, new Point[] { new(x-r,y), new(x-2,y-2), new(x,y-r-2), new(x+2,y-2),
            new(x+r,y), new(x+2,y+2), new(x,y+r+2), new(x-2,y+2) });
    }

    static void Logo(Graphics g, string text, int x, int y, int width, int height, bool pink)
    {
        using var font = new FontFamily("Arial Black");
        using var shape = new GraphicsPath();
        shape.AddString(text, font, (int)FontStyle.Regular, 42, Point.Empty, StringFormat.GenericTypographic);
        var b = shape.GetBounds();
        using var transform = new Matrix(width/b.Width, 0, -.17f, height/b.Height, x - b.X*width/b.Width + .17f*b.Bottom, y - b.Y*height/b.Height);
        shape.Transform(transform);
        using var outline = new Pen(Color.White, 6) { LineJoin = LineJoin.Round };
        using var dark = new Pen(C("399BC8"), 8) { LineJoin = LineJoin.Round };
        using var edge = new Pen(C(pink ? "C8337B" : "126593"), 1.5f) { LineJoin = LineJoin.Round };
        using var fill = new LinearGradientBrush(new Rectangle(x,y-1,width,height+3), C(pink ? "FF9FCA" : "52CEFE"), C(pink ? "F43B85" : "036AA7"), 90f);
        g.TranslateTransform(0, 2);
        g.DrawPath(dark,shape);
        g.TranslateTransform(0,-2);
        g.DrawPath(outline,shape);
        g.FillPath(fill,shape);
        g.DrawPath(edge,shape);
    }

    static void Group(Graphics g, int y, int h, bool pink, string title)
    {
        var line = pink ? "E995B7" : "69B2D9";
        using var shade = new SolidBrush(Color.FromArgb(35, 44, 111, 151));
        g.FillRectangle(shade, 19, y+3, 604, h);
        g.FillRectangle(Brushes.White, 18,y,604,h);
        Glass(g, new Rectangle(19,y+1,602,28),pink);
        Border(g,18,y,604,h,line);
        using var pen = new Pen(C(line));
        g.DrawLine(pen,19,y+29,620,y+29);
        Heart(g,30,y+8,2);
        using var face = Face(14,true);
        using var color = new SolidBrush(pink ? berry : ink);
        g.DrawString(title,face,Brushes.White,52,y+7);
        g.DrawString(title,face,color,52,y+6);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        var state = g.Save();
        g.ScaleTransform(ClientSize.Width/(float)W, ClientSize.Height/(float)H);
        using var sky = new HatchBrush(HatchStyle.LightDownwardDiagonal, C("D5F2FF"), C("E7F8FF"));
        g.FillRectangle(sky,0,0,W,H);
        Fade(g, new Rectangle(0,0,W,98), "55C9F6","E6FBFF");
        using var lines = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(28,Color.White),Color.Transparent);
        g.FillRectangle(lines,0,0,W,98);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var haze = new SolidBrush(Color.FromArgb(170,Color.White));
        for (int i=-1; i<19; i++)
        {
            int r = 18 + (i+3)*31%24;
            g.FillEllipse(haze,i*38-r,107-r,2*r,2*r);
        }
        Shine(g,15,24,8); Shine(g,139,12,6); Shine(g,510,30,9); Shine(g,490,75,5); Shine(g,622,14,6);
        Logo(g,"Mimi's",32,21,134,46,true);
        Logo(g,"Americas Launcher",181,30,309,33,false);
        Heart(g,512,55,3);
        g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(Brushes.White,548,21,75,48);
        Border(g,547,20,75,48,"4F9CC3");
        g.FillRectangle(Brushes.White,548,21,73,46);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(flag,new Rectangle(551,24,67,40));
        g.PixelOffsetMode = PixelOffsetMode.Default;
        Glass(g,new Rectangle(0,94,W,28),true);
        Border(g,-1,94,W+2,28,"D776A3");
        using var nav = Face(13,true);
        using var dark = new SolidBrush(berry);
        g.DrawString("Mimi's Patcher   »   GTA VI   »   Discord & saves",nav,dark,16,99);
        g.DrawString("F1  source   |   v3.2.1",nav,dark,491,99);
        Group(g,136,130,false,"Launcher files");
        Group(g,278,116,true,"Customise Discord status");
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(kitty,new Rectangle(21,168,96,96));
        g.DrawImage(angel,new Rectangle(31,312,79,79));
        g.PixelOffsetMode = PixelOffsetMode.Default;
        Group(g,406,122,false,"GTA VI saves");
        g.FillRectangle(Brushes.White,18,540,604,43);
        Border(g,18,540,604,43,"85BCDA");
        Heart(g,30,555,2);
        Glass(g, new Rectangle(0,692,W,10),true);
        g.Restore(state);
    }

    Label Line(string text, int x, int y, int w, int h, int size = 13, bool bold = false)
    {
        var label = new Label { Bounds = new Rectangle(x,y,w,h), Text = text, UseMnemonic = false, BackColor = Color.White,
            ForeColor = ink, Font = Face(size,bold), TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(label);
        return label;
    }

    TextBox Field(string text, string name, int y)
    {
        var panel = new Panel { Bounds = new Rectangle(195,y,304,31), BackColor = Color.White };
        panel.Paint += (_,e) => Border(e.Graphics,0,0,panel.Width,panel.Height,"8DAFC8");
        var field = new TextBox { Bounds = new Rectangle(6,7,292,22), BorderStyle = BorderStyle.None,
            Font = Face(13), BackColor = Color.White, ForeColor = ink, Text = text, AccessibleName = name };
        panel.Controls.Add(field);
        Controls.Add(panel);
        return field;
    }

    Button ActionButton(string caption, int x, int y, int w, int h, bool pink = false)
    {
        var button = new GlassButton(pink) { Text = caption, Bounds = new Rectangle(x,y,w,h),
            Font = Face(h>40 ? 16 : 13,true), Cursor = Cursors.Hand };
        Controls.Add(button);
        return button;
    }

    sealed class GlassButton : Button
    {
        readonly bool pink;
        bool over, pressing;
        public GlassButton(bool pink)
        {
            this.pink = pink;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            DoubleBuffered = true;
            MouseEnter += (_,_) => { over=true; Invalidate(); };
            MouseLeave += (_,_) => { over=pressing=false; Invalidate(); };
            MouseDown += (_,_) => { pressing=true; Invalidate(); };
            MouseUp += (_,_) => { pressing=false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            var r = ClientRectangle;
            if (Enabled) Glass(g,r,pink);
            else Fade(g,r,"FFFFFF","DCE5ED");
            if (over && Enabled)
            {
                using var tint = new SolidBrush(Color.FromArgb(56,pressing ? Color.DodgerBlue : Color.White));
                g.FillRectangle(tint,r);
            }
            Border(g,0,0,Width,Height,Enabled ? (pink ? "B85083" : "2479AF") : "99AFC3");
            Border(g,1,1,Width-2,Height-2,Enabled ? "FFFFFF" : "F1F7FF");
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            if (pressing) r.Offset(1,1);
            r.Offset(0,1);
            TextRenderer.DrawText(g,Text,Font,r,Color.White,flags);
            r.Offset(0,-1);
            TextRenderer.DrawText(g,Text,Font,r,Enabled ? (pink ? berry : ink) : C("64798B"),flags);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }
}
