using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace WoWWirelessStudio.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _emptyIcon;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _exitItem;

    public event EventHandler? ShowRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayService()
    {
        _emptyIcon = CreateIcon(null, false);

        var menu = new ContextMenuStrip();
        _openItem = new ToolStripMenuItem(Localization.T("Tray.Open"), null, (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty));
        _settingsItem = new ToolStripMenuItem(Localization.T("Tray.Settings"), null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        _exitItem = new ToolStripMenuItem(Localization.T("Tray.Exit"), null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(_openItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _icon = new NotifyIcon
        {
            Icon = _emptyIcon,
            Text = "WoW Wireless Studio",
            Visible = true,
            ContextMenuStrip = menu
        };

        _icon.MouseDoubleClick += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
        _icon.BalloonTipClicked += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Update(string text, int? percent, bool charging, bool showBattery)
    {
        _icon.Text = Truncate(text, 63);

        if (!showBattery)
        {
            _icon.Icon = _emptyIcon;
            return;
        }

        var old = _icon.Icon;
        var icon = CreateIcon(percent, charging);
        _icon.Icon = icon;

        if (old != null && !ReferenceEquals(old, _emptyIcon))
        {
            old.Dispose();
        }
    }

    public void Notify(string title, string message)
    {
        try
        {
            _icon.ShowBalloonTip(4000, title, message, ToolTipIcon.None);
        }
        catch
        {
        }
    }

    public void ApplyLanguage()
    {
        _openItem.Text = Localization.T("Tray.Open");
        _settingsItem.Text = Localization.T("Tray.Settings");
        _exitItem.Text = Localization.T("Tray.Exit");
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";

    private static Icon CreateIcon(int? percent, bool charging)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.Transparent);

            var color = percent switch
            {
                null => Color.FromArgb(152, 160, 184),
                <= 10 => Color.FromArgb(255, 77, 109),
                <= 25 => Color.FromArgb(255, 178, 36),
                _ => Color.FromArgb(87, 229, 142)
            };

            using var outline = new Pen(color, 2f);
            g.DrawRoundedRectangle(outline, new RectangleF(4, 8, 20, 15), 3f);
            using var capBrush = new SolidBrush(color);
            g.FillRectangle(capBrush, 25f, 13f, 3f, 5f);

            var value = Math.Clamp(percent ?? 0, 0, 100) / 100f;
            using var fillBrush = new SolidBrush(color);
            if (value > 0)
            {
                g.FillRectangle(fillBrush, 6.5f, 10.5f, 15f * value, 10f);
            }

            if (charging)
            {
                using var bolt = new SolidBrush(Color.FromArgb(255, 178, 36));
                g.FillPolygon(bolt, new[]
                {
                    new PointF(14f, 1f), new PointF(9f, 8f),
                    new PointF(12.5f, 8f), new PointF(11f, 14f),
                    new PointF(17f, 6f), new PointF(13f, 6f)
                });
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _emptyIcon.Dispose();
    }
}

internal static class GraphicsDrawingExtensions
{
    public static void DrawRoundedRectangle(this Graphics graphics, Pen pen, RectangleF rect, float radius)
    {
        using var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        graphics.DrawPath(pen, path);
    }
}
