using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using AzSwitch.Native;

namespace AzSwitch;

public enum AuthState { Unknown, Checking, Ok, LoginRequired }

/// <summary>The tray icon: the tenant's badge, with a dot for the session's state. Drawn with GDI+ since NotifyIcon wants an HICON.</summary>
public static class Icons {
    public const string OkHex = "#3FB950";
    public const string ProblemHex = "#F85149";
    public const string CheckingHex = "#E3A008";
    public const string UnknownHex = "#8B949E";

    public static Icon TrayIcon(string text, string colorHex, AuthState state)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using (var path = RoundedRect(new RectangleF(0, 0, 31, 31), 7))
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(colorHex)))
                g.FillPath(brush, path);

            using (var font = new Font("Segoe UI", text.Length >= 3 ? 11.5f : 15f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, Brushes.White, new RectangleF(0, 1, 32, 32), sf);

            DrawStatusDot(g, state);
        }

        return ToIcon(bmp);
    }

    /// <summary>The application's own icon, as EdgeLink and Houston have one, with the session's dot in its corner.</summary>
    public static Icon AppTrayIcon(Icon appIcon, AuthState state)
    {
        using var sized = new Icon(appIcon, 32, 32);
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            using (var image = sized.ToBitmap()) g.DrawImage(image, 0, 0, 32, 32);
            DrawStatusDot(g, state);
        }

        return ToIcon(bmp);
    }

    /// <summary>Green while the session works, red when it needs a login; none until it is known.</summary>
    private static void DrawStatusDot(Graphics g, AuthState state)
    {
        if (state is not (AuthState.Ok or AuthState.LoginRequired)) return;

        var r = new RectangleF(19.5f, 19.5f, 12f, 12f);
        using var dot = new SolidBrush(ColorTranslator.FromHtml(state == AuthState.Ok ? OkHex : ProblemHex));
        using var ring = new Pen(Color.FromArgb(255, 32, 32, 32), 2f);
        g.FillEllipse(dot, r);
        g.DrawEllipse(ring, r);
    }

    private static Icon ToIcon(Bitmap bmp)
    {
        var handle = bmp.GetHicon();
        try {
            using var tmp = Icon.FromHandle(handle);
            return (Icon) tmp.Clone();
        }
        finally {
            NativeMethods.DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
