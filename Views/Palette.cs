using System.Windows.Media;

namespace WoWWirelessStudio.Views;

internal static class Palette
{
    public static readonly Color Background = Color.FromRgb(0x08, 0x09, 0x0D);
    public static readonly Color Panel = Color.FromRgb(0x11, 0x14, 0x21);
    public static readonly Color Border = Color.FromRgb(0x28, 0x2E, 0x45);
    public static readonly Color Surface = Color.FromRgb(0x0C, 0x10, 0x1C);
    public static readonly Color SurfaceAlt = Color.FromRgb(0x17, 0x1D, 0x31);
    public static readonly Color Text = Color.FromRgb(0xF5, 0xF7, 0xFF);
    public static readonly Color Muted = Color.FromRgb(0x98, 0xA0, 0xB8);
    public static readonly Color Accent = Color.FromRgb(0x20, 0xD5, 0xFF);
    public static readonly Color Success = Color.FromRgb(0x57, 0xE5, 0x8E);
    public static readonly Color Warn = Color.FromRgb(0xFF, 0xB2, 0x24);
    public static readonly Color Danger = Color.FromRgb(0xFF, 0x4D, 0x6D);

    public static readonly Brush BackgroundBrush = Frozen(Background);
    public static readonly Brush PanelBrush = Frozen(Panel);
    public static readonly Brush BorderBrush = Frozen(Border);
    public static readonly Brush SurfaceBrush = Frozen(Surface);
    public static readonly Brush SurfaceAltBrush = Frozen(SurfaceAlt);
    public static readonly Brush TextBrush = Frozen(Text);
    public static readonly Brush MutedBrush = Frozen(Muted);
    public static readonly Brush AccentBrush = Frozen(Accent);
    public static readonly Brush SuccessBrush = Frozen(Success);
    public static readonly Brush WarnBrush = Frozen(Warn);
    public static readonly Brush DangerBrush = Frozen(Danger);

    public static Brush ForBattery(int? percent) => percent switch
    {
        null => MutedBrush,
        <= 10 => DangerBrush,
        <= 25 => WarnBrush,
        _ => SuccessBrush
    };

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
