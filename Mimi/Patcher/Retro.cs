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
        g.DrawString($"F1  ·  v{Patch.Release}",nav,dark,534,99);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (page == 0)
        {
            Group(g,136,130,false,"Launcher files");
            Group(g,278,116,true,"Customise Discord status");
            Picture(g,kitty,21,168,96);
            Picture(g,angel,31,312,79);
            Group(g,406,122,false,"GTA VI saves");
        }
        else if (page == 1)
        {
            Group(g,136,212,false,"Play GTA VI");
            Group(g,360,168,true,"Before you play");
            Picture(g,kitty,21,168,96);
            Picture(g,angel,31,398,79);
        }
        else if (page == LogPage) Group(g,136,392,false,"Activity log");
        else
        {
            Group(g,136,212,false,page == MimiPage ? "Mimi's Mods" : "Portwatch VI  ·  Mods");
            Group(g,360,168,true,"Mod details");
        }
        g.FillRectangle(Brushes.White,18,540,604,43);
        Border(g,18,540,604,43,"85BCDA");
        Heart(g,30,555,2);
        Glass(g, new Rectangle(0,692,W,10),true);
        g.Restore(state);
    }

    static void Picture(Graphics g, Image image, int x, int y, int size)
    {
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image,new Rectangle(x,y,size,size));
        g.PixelOffsetMode = PixelOffsetMode.Default;
    }

    Label Line(string text, int x, int y, int w, int h, int size = 13, bool bold = false) => Line(Controls,text,x,y,w,h,size,bold);

    static Label Line(Control.ControlCollection to, string text, int x, int y, int w, int h, int size = 13, bool bold = false)
    {
        var label = new Label { Bounds = new Rectangle(x,y,w,h), Text = text, UseMnemonic = false, BackColor = Color.White,
            ForeColor = ink, Font = Face(size,bold), TextAlign = ContentAlignment.MiddleLeft };
        to.Add(label);
        return label;
    }

    TextBox Field(string text, string name, int y) => Field(Controls,text,name,195,y,304);

    static TextBox Field(Control.ControlCollection to, string text, string name, int x, int y, int w)
    {
        var panel = new Panel { Bounds = new Rectangle(x,y,w,31), BackColor = Color.White };
        panel.Paint += (_,e) => Border(e.Graphics,0,0,panel.Width,panel.Height,"8DAFC8");
        var field = new TextBox { Bounds = new Rectangle(6,7,w-12,22), BorderStyle = BorderStyle.None,
            Font = Face(13), BackColor = Color.White, ForeColor = ink, Text = text, AccessibleName = name };
        panel.Controls.Add(field);
        to.Add(panel);
        return field;
    }

    Button ActionButton(string caption, int x, int y, int w, int h, bool pink = false) => ActionButton(Controls,caption,x,y,w,h,pink);

    static Button ActionButton(Control.ControlCollection to, string caption, int x, int y, int w, int h, bool pink = false)
    {
        var button = new GlassButton(pink) { Text = caption, Bounds = new Rectangle(x,y,w,h),
            Font = Face(h>40 ? 16 : 13,true), Cursor = Cursors.Hand };
        to.Add(button);
        return button;
    }

    sealed class TabButton : Button
    {
        public int Orange { get; set; }
        bool active, over;
        public bool Active
        {
            get => active;
            set { active = value; AccessibleDescription = value ? "Current page" : null; Invalidate(); }
        }

        public TabButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            MouseEnter += (_,_) => { over=true; Invalidate(); };
            MouseLeave += (_,_) => { over=false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            float f = Height / 26f;
            Glass(g, Rectangle.Round(new RectangleF(0,-f,Width,28*f)), true);
            var r = ClientRectangle;
            if (Orange != 0)
            {
                var pill = Rectangle.Round(new RectangleF(0,2*f,Width,Height-4*f));
                Fade(g,pill,Orange == 2 ? "FFCC67" : "FFF2DA",Orange == 2 ? "FF8B1F" : "FFCD86");
                Border(g,pill.X,pill.Y,pill.Width,pill.Height,"C65A09");
            }
            else if (active)
            {
                var pill = Rectangle.Round(new RectangleF(0,3*f,Width,Height-6*f));
                Fade(g,pill,"FFFFFF","FFE4EF");
                Border(g,pill.X,pill.Y,pill.Width,pill.Height,"D776A3");
            }
            else if (over)
            {
                using var tint = new SolidBrush(Color.FromArgb(70,Color.White));
                g.FillRectangle(tint,r);
            }
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            r.Offset(0,1);
            TextRenderer.DrawText(g,Text,Font,r,Color.White,flags);
            r.Offset(0,-1);
            TextRenderer.DrawText(g,Text,Font,r,Orange != 0 ? C("602100") : active ? berry : C("B03A6E"),flags);
            if (over && !active)
            {
                var size = TextRenderer.MeasureText(Text,Font);
                using var line = new Pen(C("B03A6E"));
                int y = (Height + size.Height) / 2 - 1;
                g.DrawLine(line,(Width-size.Width)/2+3,y,(Width+size.Width)/2-4,y);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-4));
        }
    }

    sealed class GlassButton : Button
    {
        bool pink;
        bool over, pressing;
        public bool Pink
        {
            get => pink;
            set { pink = value; Invalidate(); }
        }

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
