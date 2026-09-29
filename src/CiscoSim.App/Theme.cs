using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CiscoSim.App;

/// <summary>画面の色とフォント。</summary>
static class Theme
{
    public static readonly Color TermBack = Color.FromArgb(16, 20, 26);
    public static readonly Color TermText = Color.FromArgb(214, 220, 228);
    public static readonly Color TermPrompt = Color.FromArgb(110, 200, 255);
    public static readonly Color TermEcho = Color.FromArgb(255, 214, 102);
    public static readonly Color TermError = Color.FromArgb(255, 120, 110);
    public static readonly Color TermLog = Color.FromArgb(130, 200, 150);
    public static readonly Color TermNote = Color.FromArgb(140, 150, 165);
    public static readonly Color TermMore = Color.FromArgb(255, 255, 255);
    public static readonly Color Accent = Color.FromArgb(4, 159, 217);      // Cisco のブルー
    public static readonly Color AccentDark = Color.FromArgb(13, 39, 77);
    public static readonly Color PanelBack = Color.FromArgb(246, 248, 250);
    public static readonly Color Good = Color.FromArgb(40, 150, 70);
    public static readonly Color Warn = Color.FromArgb(214, 137, 16);
    public static readonly Color Bad = Color.FromArgb(205, 45, 45);
    public static readonly Color Muted = Color.FromArgb(110, 116, 125);

    static readonly HashSet<string> Installed = new InstalledFontCollection().Families.Select(f => f.Name).ToHashSet();
    static string Pick(params string[] names) => names.FirstOrDefault(Installed.Contains) ?? names[^1];

    public static readonly string MonoName = Pick("BIZ UDゴシック", "ＭＳ ゴシック", "Consolas");
    public static readonly string UiName = Pick("Yu Gothic UI", "Meiryo UI", "Segoe UI");

    public static Font Mono(float size = 10.5f, FontStyle st = FontStyle.Regular) => new(MonoName, size, st);
    public static Font Ui(float size = 9.5f, FontStyle st = FontStyle.Regular) => new(UiName, size, st);

    /// <summary>アプリのアイコン(ルーターの記号)をその場で描く。</summary>
    public static Icon AppIcon()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            Icons.Router(g, new RectangleF(4, 8, 56, 48), Accent);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

/// <summary>トポロジー図の機器の記号(Cisco のネットワーク図の慣習に寄せた形)。</summary>
static class Icons
{
    static void Arrow(Graphics g, Pen p, PointF a, PointF b)
    {
        g.DrawLine(p, a, b);
        var ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
        float s = Math.Max(3f, p.Width * 2.2f);
        var l = new PointF(b.X - s * (float)Math.Cos(ang - 0.5), b.Y - s * (float)Math.Sin(ang - 0.5));
        var r = new PointF(b.X - s * (float)Math.Cos(ang + 0.5), b.Y - s * (float)Math.Sin(ang + 0.5));
        g.FillPolygon(p.Brush, new[] { b, l, r });
    }

    /// <summary>ルーター: 円柱を上から見た楕円に、外向き・内向きの 4 本の矢印。</summary>
    public static void Router(Graphics g, RectangleF r, Color c)
    {
        using var body = new SolidBrush(c);
        using var top = new SolidBrush(ControlPaint.Light(c, 0.35f));
        float h = r.Height * 0.35f;
        g.FillRectangle(body, r.X, r.Y + h / 2, r.Width, r.Height - h);
        g.FillEllipse(body, r.X, r.Bottom - h, r.Width, h);
        g.FillEllipse(top, r.X, r.Y, r.Width, h);
        using var pen = new Pen(Color.White, Math.Max(1.2f, r.Width / 28f));
        float cx = r.X + r.Width / 2, cy = r.Y + h / 2, dx = r.Width * 0.28f, dy = h * 0.32f;
        Arrow(g, pen, new PointF(cx - dx * 0.25f, cy - dy * 0.25f), new PointF(cx - dx, cy - dy));
        Arrow(g, pen, new PointF(cx + dx * 0.25f, cy + dy * 0.25f), new PointF(cx + dx, cy + dy));
        Arrow(g, pen, new PointF(cx + dx, cy - dy), new PointF(cx + dx * 0.25f, cy - dy * 0.25f));
        Arrow(g, pen, new PointF(cx - dx, cy + dy), new PointF(cx - dx * 0.25f, cy + dy * 0.25f));
    }

    /// <summary>スイッチ: 直方体に左右の矢印(L3 スイッチは中央に円)。</summary>
    public static void Switch(Graphics g, RectangleF r, Color c, bool l3, string tag = null)
    {
        using var body = new SolidBrush(c);
        using var top = new SolidBrush(ControlPaint.Light(c, 0.35f));
        float t = r.Height * 0.28f;
        var topPoly = new[] { new PointF(r.X + t, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right - t, r.Y + t), new PointF(r.X, r.Y + t) };
        g.FillPolygon(top, topPoly);
        g.FillRectangle(body, r.X, r.Y + t, r.Width - t, r.Height - t);
        using var side = new SolidBrush(ControlPaint.Dark(c, 0.1f));
        g.FillPolygon(side, new[] { new PointF(r.Right - t, r.Y + t), new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom - t), new PointF(r.Right - t, r.Bottom) });
        using var pen = new Pen(Color.White, Math.Max(1.2f, r.Width / 34f));
        float y1 = r.Y + t + (r.Height - t) * 0.35f, y2 = r.Y + t + (r.Height - t) * 0.7f;
        float x0 = r.X + (r.Width - t) * 0.12f, x1 = r.X + (r.Width - t) * 0.88f;
        Arrow(g, pen, new PointF(x0, y1), new PointF(x1, y1));
        Arrow(g, pen, new PointF(x1, y2), new PointF(x0, y2));
        if (l3)
        {
            float cx = r.X + (r.Width - t) / 2;
            using var ring = new Pen(Color.White, pen.Width);
            g.DrawEllipse(ring, cx - t * 0.45f, r.Y + t * 0.1f, t * 0.9f, t * 0.8f);
        }
        if (tag != null)
        {
            using var f = new Font(Theme.UiName, Math.Max(6f, r.Height * 0.2f), FontStyle.Bold);
            var sz = g.MeasureString(tag, f);
            g.DrawString(tag, f, Brushes.White, r.X + (r.Width - t - sz.Width) / 2, r.Bottom - sz.Height - 1);
        }
    }

    /// <summary>ファイアウォール: れんが積みの壁。</summary>
    public static void Firewall(Graphics g, RectangleF r, Color c)
    {
        using var body = new SolidBrush(c);
        g.FillRectangle(body, r);
        using var pen = new Pen(Color.FromArgb(255, 235, 220), Math.Max(1f, r.Width / 40f));
        int rows = 4;
        float rh = r.Height / rows;
        for (int i = 1; i < rows; i++) g.DrawLine(pen, r.X, r.Y + i * rh, r.Right, r.Y + i * rh);
        for (int i = 0; i < rows; i++)
        {
            float off = i % 2 == 0 ? 0 : r.Width / 6;
            for (float x = r.X + off + r.Width / 3; x < r.Right - 1; x += r.Width / 3) g.DrawLine(pen, x, r.Y + i * rh, x, r.Y + (i + 1) * rh);
        }
    }

    public static void Pc(Graphics g, RectangleF r, Color c)
    {
        using var body = new SolidBrush(c);
        var screen = new RectangleF(r.X, r.Y, r.Width, r.Height * 0.68f);
        g.FillRectangle(body, screen);
        g.FillRectangle(Brushes.White, screen.X + screen.Width * 0.08f, screen.Y + screen.Height * 0.1f, screen.Width * 0.84f, screen.Height * 0.72f);
        g.FillRectangle(body, r.X + r.Width * 0.42f, screen.Bottom, r.Width * 0.16f, r.Height * 0.14f);
        g.FillRectangle(body, r.X + r.Width * 0.22f, r.Bottom - r.Height * 0.1f, r.Width * 0.56f, r.Height * 0.1f);
    }

    public static void Server(Graphics g, RectangleF r, Color c)
    {
        using var body = new SolidBrush(c);
        var box = new RectangleF(r.X + r.Width * 0.22f, r.Y, r.Width * 0.56f, r.Height);
        g.FillRectangle(body, box);
        using var pen = new Pen(Color.White, Math.Max(1f, r.Width / 30f));
        for (int i = 1; i <= 3; i++) g.DrawLine(pen, box.X + box.Width * 0.15f, box.Y + box.Height * i / 5f, box.Right - box.Width * 0.15f, box.Y + box.Height * i / 5f);
        g.FillEllipse(Brushes.LightGreen, box.X + box.Width * 0.7f, box.Bottom - box.Height * 0.14f, box.Width * 0.12f, box.Width * 0.12f);
    }

    public static void Cloud(Graphics g, RectangleF r, Color c)
    {
        using var b = new SolidBrush(c);
        g.FillEllipse(b, r.X, r.Y + r.Height * 0.3f, r.Width * 0.45f, r.Height * 0.6f);
        g.FillEllipse(b, r.X + r.Width * 0.22f, r.Y, r.Width * 0.5f, r.Height * 0.75f);
        g.FillEllipse(b, r.X + r.Width * 0.5f, r.Y + r.Height * 0.2f, r.Width * 0.5f, r.Height * 0.7f);
        g.FillRectangle(b, r.X + r.Width * 0.2f, r.Y + r.Height * 0.5f, r.Width * 0.62f, r.Height * 0.4f);
    }
}
