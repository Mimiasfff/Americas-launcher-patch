using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Mimi;

static class Retro
{
    public const int W = 640, H = 702;
    public const string UiName = "Tahoma, avares://mimi-patcher/fonts#Selawik";
    public static readonly FontFamily Ui = new(UiName);
    public static readonly FontFamily Mono = new("Lucida Console, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");
    static readonly FontFamily Heavy = new("Arial Black, avares://mimi-patcher/fonts#Selawik");
    public static Color C(string hex) => Color.Parse("#" + hex);
    public static IBrush B(string hex) => new SolidColorBrush(C(hex));
    public static readonly IBrush Ink = B("12476C"), Berry = B("942957");
    public static readonly Bitmap Flag = Picture("trans-flag.png"), Kitty = Picture("kitty.png"), Angel = Picture("angel.png");
    public static readonly IBrush Sky = Hatch((x, y) => ((x - y) & 3) == 0, C("D5F2FF"), C("E7F8FF"));
    static readonly IBrush Stripes = Hatch((x, y) => (x + y) % 8 < 3, Color.FromArgb(28, 255, 255, 255), Colors.Transparent);

    static Bitmap Picture(string name) => new(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);

    public static WindowIcon Icon() => new(Assembly.GetExecutingAssembly().GetManifestResourceStream("mimi.ico")!);

    static IBrush Hatch(Func<int, int, bool> on, Color fore, Color back)
    {
        var bitmap = new WriteableBitmap(new PixelSize(8, 8), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var frame = bitmap.Lock())
            for (int y = 0; y < 8; y++)
            {
                var row = new int[8];
                for (int x = 0; x < 8; x++)
                {
                    var c = on(x, y) ? fore : back;
                    int Pre(byte v) => v * c.A / 255;
                    row[x] = c.A << 24 | Pre(c.R) << 16 | Pre(c.G) << 8 | Pre(c.B);
                }
                Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, 8);
            }
        return new ImageBrush(bitmap) { TileMode = TileMode.Tile, Stretch = Stretch.None, DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute) };
    }

    public static Typeface Face(bool bold = false) => new(Ui, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);

    public static FormattedText Text(string text, double size, bool bold, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(bold), size, brush);

    public static double Measure(string text, double size, bool bold = false) => Text(text, size, bold, Brushes.Black).Width;

    public static void Fade(DrawingContext g, Rect r, string top, string bottom) =>
        g.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(C(top), 0), new GradientStop(C(bottom), 1) }
        }, r);

    public static void Glass(DrawingContext g, Rect r, bool pink)
    {
        Fade(g, r, pink ? "FFE4EF" : "D8F9FF", pink ? "F9ABCD" : "71D1F8");
        double half = Math.Floor(r.Height / 2);
        Fade(g, new Rect(r.X, r.Y + half, r.Width, r.Height - half), pink ? "F78DB9" : "4CC1F2", pink ? "FFD2E4" : "AEECFF");
        g.DrawLine(new Pen(Brushes.White), new Point(r.Left, r.Top + 1.5), new Point(r.Right, r.Top + 1.5));
    }

    public static void Border(DrawingContext g, double x, double y, double width, double height, string hex) =>
        g.DrawRectangle(new Pen(B(hex)), new Rect(x + .5, y + .5, width - 1, height - 1));

    public static void Heart(DrawingContext g, double x, double y, double scale)
    {
        string[] bits = [".##..##.", "#++##++#", "#%+++++#", "#++++++#", ".#++++#.", "..#++#..", "...##..."];
        IBrush edge = B("AB3465"), fill = B("FF6599");
        for (int row = 0; row < bits.Length; row++) for (int col = 0; col < 8; col++)
        {
            var s = bits[row][col];
            if (s != '.') g.FillRectangle(s == '#' ? edge : s == '%' ? Brushes.White : fill, new Rect(x + col * scale, y + row * scale, scale, scale));
        }
    }

    public static void Shine(DrawingContext g, double x, double y, double r)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(x - r, y), true);
            foreach (var p in new Point[] { new(x - 2, y - 2), new(x, y - r - 2), new(x + 2, y - 2), new(x + r, y), new(x + 2, y + 2), new(x, y + r + 2), new(x - 2, y + 2) })
                path.LineTo(p);
            path.EndFigure(true);
        }
        g.DrawGeometry(Brushes.White, null, shape);
    }

    public static void Logo(DrawingContext g, string text, double x, double y, double width, double height, bool pink)
    {
        var shape = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Heavy, FontStyle.Normal, FontWeight.Black), 42, Brushes.Black).BuildGeometry(new Point())!;
        var b = shape.Bounds;
        shape.Transform = new MatrixTransform(new Matrix(width / b.Width, 0, -.17, height / b.Height,
            x - b.X * width / b.Width + .17 * b.Bottom, y - b.Y * height / b.Height));
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(C(pink ? "FF9FCA" : "52CEFE"), 0), new GradientStop(C(pink ? "F43B85" : "036AA7"), 1) }
        };
        using (g.PushTransform(Matrix.CreateTranslation(0, 2)))
            g.DrawGeometry(null, new Pen(B("399BC8"), 8, lineJoin: PenLineJoin.Round), shape);
        g.DrawGeometry(null, new Pen(Brushes.White, 6, lineJoin: PenLineJoin.Round), shape);
        g.DrawGeometry(fill, new Pen(B(pink ? "C8337B" : "126593"), 1.5, lineJoin: PenLineJoin.Round), shape);
    }

    public static void Group(DrawingContext g, double y, double h, bool pink, string title)
    {
        var line = pink ? "E995B7" : "69B2D9";
        g.FillRectangle(new SolidColorBrush(Color.FromArgb(35, 44, 111, 151)), new Rect(19, y + 3, 604, h));
        g.FillRectangle(Brushes.White, new Rect(18, y, 604, h));
        Glass(g, new Rect(19, y + 1, 602, 28), pink);
        Border(g, 18, y, 604, h, line);
        g.DrawLine(new Pen(B(line)), new Point(19, y + 29.5), new Point(621, y + 29.5));
        Heart(g, 30, y + 8, 2);
        g.DrawText(Text(title, 14, true, Brushes.White), new Point(53, y + 7));
        g.DrawText(Text(title, 14, true, pink ? Berry : Ink), new Point(53, y + 6));
    }

    public static void Header(DrawingContext g)
    {
        Fade(g, new Rect(0, 0, W, 98), "55C9F6", "E6FBFF");
        g.FillRectangle(Stripes, new Rect(0, 0, W, 98));
        var haze = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255));
        for (int i = -1; i < 19; i++)
        {
            int r = 18 + (i + 3) * 31 % 24;
            g.DrawEllipse(haze, null, new Rect(i * 38 - r, 107 - r, 2 * r, 2 * r));
        }
        Shine(g, 15, 24, 8); Shine(g, 139, 12, 6); Shine(g, 510, 30, 9); Shine(g, 490, 75, 5); Shine(g, 622, 14, 6);
        Logo(g, "Mimi's", 32, 21, 134, 46, true);
        Logo(g, "Americas Launcher", 181, 30, 309, 33, false);
        Heart(g, 512, 55, 3);
        g.FillRectangle(Brushes.White, new Rect(548, 21, 75, 48));
        Border(g, 547, 20, 75, 48, "4F9CC3");
        using (g.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            g.DrawImage(Flag, new Rect(551, 24, 67, 40));
        Glass(g, new Rect(0, 94, W, 28), true);
        Border(g, -1, 94, W + 2, 28, "D776A3");
    }

    public static void Picture(DrawingContext g, IImage image, double x, double y, double size)
    {
        using (g.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            g.DrawImage(image, new Rect(x, y, size, size));
    }

    public static T Place<T>(Panel to, T control, double x, double y, double width, double height) where T : Control
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        control.Width = width;
        control.Height = height;
        to.Children.Add(control);
        return control;
    }

    public static RetroLabel Line(Panel to, string text, double x, double y, double width, double height, double size = 13, bool bold = false) =>
        Place(to, new RetroLabel(text, size, bold), x, y, width, height);

    public static TextBox Field(Panel to, string text, string name, double x, double y, double width)
    {
        var field = new TextBox
        {
            Text = text, BorderThickness = new Thickness(0), Background = Brushes.White, Foreground = Ink, FontSize = 13, MinHeight = 0,
            Padding = new Thickness(5, 0), VerticalContentAlignment = VerticalAlignment.Center, CaretBrush = Ink
        };
        AutomationProperties.SetName(field, name);
        Place(to, new Border { Background = Brushes.White, BorderBrush = B("8DAFC8"), BorderThickness = new Thickness(1), Child = field }, x, y, width, 31);
        return field;
    }

    public static GlassButton ActionButton(Panel to, string caption, double x, double y, double width, double height, bool pink = false) =>
        Place(to, new GlassButton(pink) { Text = caption, FontSize = height > 40 ? 16 : 13 }, x, y, width, height);

    public static void Tip(Control control, string? text) => ToolTip.SetTip(control, string.IsNullOrEmpty(text) ? null : text);
}

sealed class Backdrop(Action<DrawingContext> paint) : Control
{
    public override void Render(DrawingContext context) => paint(context);
}

sealed class RetroLabel : Border
{
    readonly TextBlock text;

    public RetroLabel(string value, double size, bool bold)
    {
        Background = Brushes.White;
        Padding = new Thickness(1, 0, 0, 0);
        Child = text = new TextBlock
        {
            Text = value, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = Retro.Ink,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
    }

    public string Text { get => text.Text ?? ""; set => text.Text = value; }
    public IBrush? Foreground { get => text.Foreground; set => text.Foreground = value; }
    public double TextSize => text.FontSize;

    public bool Ellipsis
    {
        set
        {
            text.TextWrapping = value ? TextWrapping.NoWrap : TextWrapping.Wrap;
            text.TextTrimming = value ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        }
    }

    public bool AtTop { set => text.VerticalAlignment = value ? VerticalAlignment.Top : VerticalAlignment.Center; }
}

class GlassButton : Button
{
    public static readonly StyledProperty<bool> PinkProperty = AvaloniaProperty.Register<GlassButton, bool>(nameof(Pink));

    static GlassButton() => AffectsRender<GlassButton>(PinkProperty, IsPointerOverProperty, IsPressedProperty, IsEffectivelyEnabledProperty,
        ContentProperty, IsFocusedProperty, FontSizeProperty);

    public GlassButton(bool pink)
    {
        Pink = pink;
        Template = new Avalonia.Controls.Templates.FuncControlTemplate<Button>((_, _) => new Border { Background = Brushes.Transparent });
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
    }

    protected override Type StyleKeyOverride => typeof(GlassButton);

    public bool Pink { get => GetValue(PinkProperty); set => SetValue(PinkProperty, value); }
    public string Text { get => Content as string ?? ""; set => Content = value; }

    public override void Render(DrawingContext g)
    {
        var r = new Rect(Bounds.Size);
        bool on = IsEffectivelyEnabled;
        if (on) Retro.Glass(g, r, Pink);
        else Retro.Fade(g, r, "FFFFFF", "DCE5ED");
        if (IsPointerOver && on)
            g.FillRectangle(new SolidColorBrush(IsPressed ? Color.FromArgb(56, 30, 144, 255) : Color.FromArgb(56, 255, 255, 255)), r);
        Retro.Border(g, 0, 0, r.Width, r.Height, on ? (Pink ? "B85083" : "2479AF") : "99AFC3");
        Retro.Border(g, 1, 1, r.Width - 2, r.Height - 2, on ? "FFFFFF" : "F1F7FF");
        double shift = IsPressed ? 1 : 0;
        var face = Retro.Text(Text, FontSize, true, on ? (Pink ? Retro.Berry : Retro.Ink) : Retro.B("64798B"));
        double x = Math.Round((r.Width - face.Width) / 2) + shift, y = Math.Round((r.Height - face.Height) / 2) + shift;
        g.DrawText(Retro.Text(Text, FontSize, true, Brushes.White), new Point(x, y + 1));
        g.DrawText(face, new Point(x, y));
        if (IsFocused && IsKeyboardFocusWithin && PseudoClasses.Contains(":focus-visible"))
            g.DrawRectangle(new Pen(Retro.Ink, 1, DashStyle.Dot), new Rect(4.5, 4.5, r.Width - 9, r.Height - 9));
    }
}

sealed class TabButton : Button
{
    public int Orange { get; set; }
    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<TabButton, bool>(nameof(Active));

    static TabButton() => AffectsRender<TabButton>(ActiveProperty, IsPointerOverProperty, IsFocusedProperty, ContentProperty);

    public TabButton()
    {
        Template = new Avalonia.Controls.Templates.FuncControlTemplate<Button>((_, _) => new Border { Background = Brushes.Transparent });
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = true;
        FontSize = 13;
    }

    protected override Type StyleKeyOverride => typeof(TabButton);

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set { SetValue(ActiveProperty, value); AutomationProperties.SetHelpText(this, value ? "Current page" : null); }
    }

    public override void Render(DrawingContext g)
    {
        var r = new Rect(Bounds.Size);
        double f = r.Height / 26;
        Retro.Glass(g, new Rect(0, -f, r.Width, 28 * f), true);
        if (Orange != 0)
        {
            var pill = new Rect(0, Math.Round(2 * f), r.Width, Math.Round(r.Height - 4 * f));
            Retro.Fade(g, pill, Orange == 2 ? "FFCC67" : "FFF2DA", Orange == 2 ? "FF8B1F" : "FFCD86");
            Retro.Border(g, pill.X, pill.Y, pill.Width, pill.Height, "C65A09");
        }
        else if (Active)
        {
            var pill = new Rect(0, Math.Round(3 * f), r.Width, Math.Round(r.Height - 6 * f));
            Retro.Fade(g, pill, "FFFFFF", "FFE4EF");
            Retro.Border(g, pill.X, pill.Y, pill.Width, pill.Height, "D776A3");
        }
        else if (IsPointerOver) g.FillRectangle(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), r);
        string text = Content as string ?? "";
        var face = Retro.Text(text, FontSize, true, Orange != 0 ? Retro.B("602100") : Active ? Retro.Berry : Retro.B("B03A6E"));
        double x = Math.Round((r.Width - face.Width) / 2), y = Math.Round((r.Height - face.Height) / 2);
        g.DrawText(Retro.Text(text, FontSize, true, Brushes.White), new Point(x, y + 1));
        g.DrawText(face, new Point(x, y));
        if (IsPointerOver && !Active)
        {
            double line = Math.Round(y + face.Height) - .5;
            g.DrawLine(new Pen(Retro.B("B03A6E")), new Point(x + 3, line), new Point(x + face.Width - 3, line));
        }
        if (IsFocused && PseudoClasses.Contains(":focus-visible"))
            g.DrawRectangle(new Pen(Retro.Berry, 1, DashStyle.Dot), new Rect(3.5, 4.5, r.Width - 7, r.Height - 9));
    }
}

sealed class Dialog : Window
{
    Dialog(string text, string title, bool question)
    {
        Title = title;
        Icon = Retro.Icon();
        CanResize = false;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = Retro.Ui;
        FontSize = 13;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(16, 4, 16, 16) };
        GlassButton Add(string caption, bool pink, bool answer)
        {
            var button = new GlassButton(pink) { Text = caption, Width = 104, Height = 31, FontSize = 13 };
            button.Click += (_, _) => Close(answer);
            buttons.Children.Add(button);
            return button;
        }
        GlassButton focus;
        if (question)
        {
            Add("Yes", false, true);
            focus = Add("No", true, false);
        }
        else focus = Add("OK", false, true);
        focus.IsDefault = focus.IsCancel = true;
        Opened += (_, _) => focus.Focus();
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 470, Foreground = Retro.Ink, Margin = new Thickness(16, 14, 16, 10) };
        Content = new Border
        {
            Background = Retro.Sky,
            Padding = new Thickness(10),
            Child = new Border
            {
                Background = Brushes.White, BorderBrush = Retro.B("69B2D9"), BorderThickness = new Thickness(1),
                Child = new StackPanel { Children = { body, buttons } }
            }
        };
    }

    public static Task<bool> Ask(Window owner, string text, string title) => new Dialog(text, title, true).ShowDialog<bool>(owner);

    public static Task Tell(Window owner, string text, string title) => new Dialog(text, title, false).ShowDialog<bool>(owner);
}
