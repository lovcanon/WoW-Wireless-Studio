using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using WoWWirelessStudio.Services;
using WoWWirelessStudio.Views;

namespace WoWWirelessStudio;

public partial class App
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Define all brushes
        var bg = NewBrush("#08090D");
        var panel = NewBrush("#111421");
        var border = NewBrush("#282E45");
        var text = NewBrush("#F5F7FF");
        var muted = NewBrush("#98A0B8");
        var accent = NewBrush("#20D5FF");
        var success = NewBrush("#57E58E");
        var warn = NewBrush("#FFB224");
        var danger = NewBrush("#FF4D6D");
        var canvasBg = NewBrush("#0D1020");
        var pathFill = NewBrush("#1A1F36");
        var surface = NewBrush("#0C101C");
        var surfaceAlt = NewBrush("#171D31");
        var accentSoft = NewBrush("#163A4C");

        Resources["BackgroundBrush"] = bg;
        Resources["PanelBrush"] = panel;
        Resources["BorderBrush"] = border;
        Resources["SurfaceBrush"] = surface;
        Resources["SurfaceAltBrush"] = surfaceAlt;
        Resources["TextBrush"] = text;
        Resources["MutedBrush"] = muted;
        Resources["AccentBrush"] = accent;
        Resources["SuccessBrush"] = success;
        Resources["WarnBrush"] = warn;
        Resources["DangerBrush"] = danger;
        Resources["CanvasBackgroundBrush"] = canvasBg;
        Resources["PathFillBrush"] = pathFill;
        Resources["AccentSoftBrush"] = accentSoft;
        Resources["AccentColorBrush"] = NewBrush("#00B2FF");

        // Styles
        var tb = new Style(typeof(TextBlock));
        tb.Setters.Add(new Setter(TextBlock.ForegroundProperty, text));
        Resources[typeof(TextBlock)] = tb;

        var lbl = new Style(typeof(Label));
        lbl.Setters.Add(new Setter(Label.ForegroundProperty, muted));
        lbl.Setters.Add(new Setter(Label.FontSizeProperty, 12.0));
        Resources[typeof(Label)] = lbl;

        var cb = new Style(typeof(CheckBox));
        cb.Setters.Add(new Setter(CheckBox.ForegroundProperty, text));
        Resources[typeof(CheckBox)] = cb;

        var slider = new Style(typeof(Slider));
        slider.Setters.Add(new Setter(Slider.ForegroundProperty, accent));
        Resources[typeof(Slider)] = slider;

        Resources["PrimaryButton"] = MkBtn(NewBrush("#20D5FF"), NewBrush("#06121A"), FontWeights.SemiBold, new Thickness(18, 10, 18, 10), 0, NewBrush("#6BE4FF"), null);
        Resources["GhostButton"] = MkBtn(NewBrush("#171B2C"), text, FontWeights.Normal, new Thickness(16, 9, 16, 9), 1, NewBrush("#1F253A"), border);

        var card = new Style(typeof(Border));
        card.Setters.Add(new Setter(Border.BackgroundProperty, panel));
        card.Setters.Add(new Setter(Border.BorderBrushProperty, border));
        card.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1)));
        card.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(16)));
        card.Setters.Add(new Setter(Border.PaddingProperty, new Thickness(18)));
        Resources["Card"] = card;

        DispatcherUnhandledException += (_, ex) =>
        {
            LogException(ex.Exception);
            MessageBox.Show(ex.Exception.ToString(), "WoW Wireless Studio - Crash", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            LogException(ex.ExceptionObject as Exception ?? new InvalidOperationException(ex.ExceptionObject?.ToString() ?? "Unknown fatal exception"));
        };

        var startMinimized = e.Args.Any(arg =>
            string.Equals(arg, StartupService.StartMinimizedArgument, StringComparison.OrdinalIgnoreCase));
        StartupService.RefreshPathIfEnabled();

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (startMinimized)
        {
            window.Hide();
        }
    }

    private static SolidColorBrush NewBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private static void LogException(Exception exception)
    {
        try
        {
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WoWWirelessStudio");
            Directory.CreateDirectory(logDirectory);
            var logPath = Path.Combine(logDirectory, "crash.log");
            File.AppendAllText(
                logPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private static Style MkBtn(Brush background, Brush foreground, FontWeight fontWeight, Thickness padding, double borderWidth, Brush hoverBackground, Brush? borderColor)
    {
        var s = new Style(typeof(Button));
        s.Setters.Add(new Setter(Button.BackgroundProperty, background));
        s.Setters.Add(new Setter(Button.ForegroundProperty, foreground));
        s.Setters.Add(new Setter(Button.FontWeightProperty, fontWeight));
        s.Setters.Add(new Setter(Button.PaddingProperty, padding));
        s.Setters.Add(new Setter(Button.BorderThicknessProperty, new Thickness(borderWidth)));
        s.Setters.Add(new Setter(Button.CursorProperty, Cursors.Hand));

        var tpl = new ControlTemplate(typeof(Button));
        var b = new FrameworkElementFactory(typeof(Border), "Border");
        b.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        b.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        b.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        b.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        b.AppendChild(cp);
        tpl.VisualTree = b;

        var tr = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
        tr.Setters.Add(new Setter { TargetName = "Border", Property = Border.BackgroundProperty, Value = hoverBackground });
        tpl.Triggers.Add(tr);

        s.Setters.Add(new Setter(Button.TemplateProperty, tpl));
        return s;
    }

}
