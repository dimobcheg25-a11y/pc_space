using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Controls;

/// <summary>Interactive ring chart of a folder tree (like the classic "sunburst" disk maps).</summary>
public sealed class Sunburst : FrameworkElement
{
    public static readonly Color[] Palette =
    {
        Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x2D, 0xD4, 0xBF), Color.FromRgb(0xF5, 0x9E, 0x0B),
        Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0xF4, 0x3F, 0x5E), Color.FromRgb(0x22, 0xC5, 0x5E),
        Color.FromRgb(0xEC, 0x48, 0x99), Color.FromRgb(0x06, 0xB6, 0xD4), Color.FromRgb(0xEA, 0xB3, 0x08),
        Color.FromRgb(0xA8, 0x55, 0xF7),
    };

    public static Color ColorFor(int index) => Palette[index % Palette.Length];

    private const int Rings = 5;
    private const double MinSweep = 0.9; // degrees: smaller items are merged into one grey segment

    private sealed class Seg
    {
        public FsNode? Node;
        public FsNode Parent = null!;
        public double A0, A1;
        public int Depth;
        public Geometry Geo = null!;
        public Brush Fill = null!;
        public Brush HoverFill = null!;
        public long RestSize;
        public int RestCount;
    }

    private readonly List<Seg> _segs = new();
    private FsNode? _node;
    private Seg? _hover;
    private bool _hoverCenter;
    private FsNode? _highlight;
    private double _r0, _ringW, _cx, _cy;
    // Colors that follow the app theme (segment colors stay the same in every theme)
    private static Brush RestBrush => ThemeManager.Brush("InputBorder");
    private static Brush RestHover => ThemeManager.Brush("Control");
    private static Brush CenterBrush => ThemeManager.Brush("Surface2");
    private static Brush CenterHover => ThemeManager.Brush("Surface3");
    private static Brush TextBrush => ThemeManager.Brush("Text");
    private static Brush DimBrush => ThemeManager.Brush("TextDim");
    private static Pen? _sepPen, _hoverPen;
    private static Pen SepPen => _sepPen ??= Freeze(new Pen(ThemeManager.Brush("Bg"), 1.2));
    private static Pen HoverPen => _hoverPen ??= Freeze(new Pen(ThemeManager.IsDark ? Brushes.White : ThemeManager.Brush("Text"), 1.5));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface FaceBold = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public event Action<FsNode>? SegmentClicked;
    public event Action? CenterClicked;
    public event Action<FsNode, Point>? SegmentRightClicked;
    public event Action<FsNode?>? HoverChanged;

    public Sunburst()
    {
        ClipToBounds = false;
        Cursor = Cursors.Arrow;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new ScaleTransform(1, 1);
        Loaded += (_, _) => ThemeManager.Changed += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        _sepPen = _hoverPen = null;
        Rebuild();
    }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public FsNode? Node => _node;

    public void SetNode(FsNode? node, bool animate)
    {
        _node = node;
        _hover = null;
        _highlight = null;
        Rebuild();
        if (animate && node != null) Animate();
    }

    public FsNode? Highlight
    {
        get => _highlight;
        set { _highlight = value; InvalidateVisual(); }
    }

    private void Animate()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(320);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, d) { EasingFunction = ease });
        var st = (ScaleTransform)RenderTransform;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Rebuild();
    }

    public void Rebuild()
    {
        _segs.Clear();
        _hover = null;
        double w = ActualWidth, h = ActualHeight;
        if (w < 50 || h < 50) { InvalidateVisual(); return; }
        _cx = w / 2; _cy = h / 2;
        double R = Math.Min(w, h) / 2 - 6;
        _r0 = R * 0.30;
        _ringW = (R - _r0) / Rings;
        if (_node is { Size: > 0 }) Layout(_node, -90, 360, 0, null);
        InvalidateVisual();
    }

    private void Layout(FsNode parent, double start, double sweep, int depth, Color? baseColor)
    {
        var children = parent.Children;
        if (children == null || children.Length == 0 || parent.Size <= 0) return;
        double a = start;
        for (int i = 0; i < children.Length; i++)
        {
            var c = children[i];
            if (c.Size <= 0) break;
            double s = sweep * c.Size / parent.Size;
            if (s < MinSweep)
            {
                long rest = 0; int count = 0;
                for (int j = i; j < children.Length; j++) { rest += children[j].Size; count++; }
                double rs = sweep * rest / parent.Size;
                if (rs > 0.05) AddSeg(null, parent, a, a + rs, depth, RestBrush, RestHover, rest, count);
                break;
            }
            Color col = depth == 0 ? ColorFor(i) : Shade(baseColor!.Value, depth, c.IsDir, i);
            AddSeg(c, parent, a, a + s, depth, Brush(col), Brush(Lighten(col, 0.25)), 0, 0);
            if (c.IsDir && depth + 1 < Rings) Layout(c, a, s, depth + 1, col);
            a += s;
        }
    }

    private void AddSeg(FsNode? node, FsNode parent, double a0, double a1, int depth, Brush fill, Brush hover, long rest, int count)
    {
        double r0 = _r0 + depth * _ringW + 1.5;
        double r1 = r0 + _ringW - 1.5;
        _segs.Add(new Seg
        {
            Node = node, Parent = parent, A0 = a0, A1 = a1, Depth = depth,
            Geo = Sector(a0, a1, r0, r1), Fill = fill, HoverFill = hover, RestSize = rest, RestCount = count,
        });
    }

    private static Brush Brush(Color c) => Freeze(new SolidColorBrush(c));

    private static Color Shade(Color baseColor, int depth, bool isDir, int index)
    {
        // Outer rings are lighter; files are slightly desaturated; siblings alternate a little
        var c = Lighten(baseColor, 0.10 + 0.04 * (index % 2));
        if (!isDir) c = Mix(c, Color.FromRgb(0x8A, 0x92, 0xA3), 0.45);
        return c;
    }

    private static Color Lighten(Color c, double f) => Mix(c, Colors.White, f);

    private static Color Mix(Color a, Color b, double f) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));

    private Point P(double deg, double r)
    {
        double rad = deg * Math.PI / 180;
        return new Point(_cx + r * Math.Cos(rad), _cy + r * Math.Sin(rad));
    }

    private Geometry Sector(double a0, double a1, double r0, double r1)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var ctx = g.Open())
        {
            if (a1 - a0 >= 359.99)
            {
                double mid = a0 + 180;
                ctx.BeginFigure(P(a0, r1), true, true);
                ctx.ArcTo(P(mid, r1), new Size(r1, r1), 0, false, SweepDirection.Clockwise, true, false);
                ctx.ArcTo(P(a0, r1), new Size(r1, r1), 0, false, SweepDirection.Clockwise, true, false);
                ctx.BeginFigure(P(a0, r0), true, true);
                ctx.ArcTo(P(mid, r0), new Size(r0, r0), 0, false, SweepDirection.Clockwise, true, false);
                ctx.ArcTo(P(a0, r0), new Size(r0, r0), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                bool large = a1 - a0 > 180;
                ctx.BeginFigure(P(a0, r1), true, true);
                ctx.ArcTo(P(a1, r1), new Size(r1, r1), 0, large, SweepDirection.Clockwise, true, false);
                ctx.LineTo(P(a1, r0), true, false);
                ctx.ArcTo(P(a0, r0), new Size(r0, r0), 0, large, SweepDirection.Counterclockwise, true, false);
            }
        }
        g.Freeze();
        return g;
    }

    // ---------- Interaction ----------
    private Seg? HitTest(Point p, out bool center)
    {
        center = false;
        double dx = p.X - _cx, dy = p.Y - _cy;
        double r = Math.Sqrt(dx * dx + dy * dy);
        if (r < _r0) { center = _node != null; return null; }
        int depth = (int)((r - _r0) / _ringW);
        if (depth >= Rings) return null;
        double ang = Math.Atan2(dy, dx) * 180 / Math.PI;
        if (ang < -90) ang += 360;
        foreach (var s in _segs)
            if (s.Depth == depth && ang >= s.A0 && ang < s.A1) return s;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var s = HitTest(e.GetPosition(this), out bool center);
        if (s != _hover || center != _hoverCenter)
        {
            _hover = s;
            _hoverCenter = center;
            Cursor = (s?.Node != null || (center && _node?.Parent != null)) ? Cursors.Hand : Cursors.Arrow;
            HoverChanged?.Invoke(s?.Node);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != null || _hoverCenter)
        {
            _hover = null;
            _hoverCenter = false;
            HoverChanged?.Invoke(null);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var s = HitTest(e.GetPosition(this), out bool center);
        if (center) CenterClicked?.Invoke();
        else if (s?.Node != null) SegmentClicked?.Invoke(s.Node);
        else if (s != null) SegmentClicked?.Invoke(s.Parent);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var s = HitTest(e.GetPosition(this), out bool center);
        var node = center ? _node : s?.Node;
        if (node != null) { SegmentRightClicked?.Invoke(node, e.GetPosition(this)); e.Handled = true; }
    }

    // ---------- Rendering ----------
    private static bool Related(FsNode? segNode, FsNode focus)
    {
        if (segNode == null) return false;
        if (segNode == focus) return true;
        for (var n = segNode.Parent; n != null; n = n.Parent) if (n == focus) return true; // descendant
        for (var n = focus.Parent; n != null; n = n.Parent) if (n == segNode) return true;  // ancestor
        return false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (ActualWidth < 50 || ActualHeight < 50) return;

        FsNode? focus = _hover?.Node ?? _highlight;
        foreach (var s in _segs)
        {
            bool isHover = s == _hover || (s.Node != null && s.Node == _highlight);
            bool dim = focus != null && !isHover && !Related(s.Node, focus);
            if (dim) dc.PushOpacity(0.35);
            dc.DrawGeometry(isHover ? s.HoverFill : s.Fill, SepPen, s.Geo);
            if (dim) dc.Pop();
        }
        if (_hover != null) dc.DrawGeometry(null, HoverPen, _hover.Geo);

        if (_node == null) return;

        // Empty folder
        if (_segs.Count == 0)
        {
            var ring = Sector(-90, 270, _r0 + 1.5, _r0 + _ringW);
            dc.DrawGeometry(RestBrush, null, ring);
        }

        // Center disc
        var center = new Point(_cx, _cy);
        bool canUp = _node.Parent != null;
        dc.DrawEllipse(_hoverCenter && canUp ? CenterHover : CenterBrush, null, center, _r0 - 4, _r0 - 4);

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double maxW = (_r0 - 10) * 1.7;
        string title, big, sub;
        if (_hover != null)
        {
            if (_hover.Node != null)
            {
                title = _hover.Node.Name;
                big = Fmt.Size(_hover.Node.Size);
                sub = Fmt.Percent(_node.Size > 0 ? (double)_hover.Node.Size / _node.Size : 0) +
                      (_hover.Node.IsDir ? " · " + Loc.F("FilesCount", Fmt.Count(_hover.Node.Files)) : "");
            }
            else
            {
                title = Loc.F("SmallItems", Fmt.Count(_hover.RestCount));
                big = Fmt.Size(_hover.RestSize);
                sub = Fmt.Percent(_node.Size > 0 ? (double)_hover.RestSize / _node.Size : 0);
            }
        }
        else
        {
            title = _node.Parent == null ? _node.Name.TrimEnd('\\') : _node.Name;
            big = Fmt.Size(_node.Size);
            sub = _hoverCenter && canUp ? Loc.T("ChartUp") : Loc.F("FilesCount", Fmt.Count(_node.Files));
        }

        double bigSize = Math.Clamp(_r0 * 0.24, 14, 34);
        var ftBig = Text(big, FaceBold, bigSize, TextBrush, maxW, dpi);
        var ftTitle = Text(title, Face, Math.Clamp(_r0 * 0.11, 11, 15), DimBrush, maxW, dpi);
        var ftSub = Text(sub, Face, Math.Clamp(_r0 * 0.095, 10, 13), DimBrush, maxW, dpi);
        double total = ftTitle.Height + ftBig.Height + ftSub.Height + 4;
        double y = _cy - total / 2;
        dc.DrawText(ftTitle, new Point(_cx - ftTitle.Width / 2, y)); y += ftTitle.Height + 2;
        dc.DrawText(ftBig, new Point(_cx - ftBig.Width / 2, y)); y += ftBig.Height + 2;
        dc.DrawText(ftSub, new Point(_cx - ftSub.Width / 2, y));
    }

    private static FormattedText Text(string s, Typeface face, double size, Brush brush, double maxW, double dpi)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dpi)
        {
            MaxTextWidth = Math.Max(10, maxW),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Left,
        };
        return ft;
    }
}
