using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _closeTimer;
    private bool _closing;

    public ToastWindow()
    {
        InitializeComponent();

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _closeTimer.Tick += (_, _) => Dismiss();
        Closed += (_, _) => _closeTimer.Stop();
    }

    public void ShowToast(string title, string body, int? percent, bool charging)
    {
        BatteryIcon.Visibility = Visibility.Visible;
        CpiIcon.Visibility = Visibility.Collapsed;
        TitleText.Text = title;
        BodyText.Text = body;

        var accent = Palette.ForBattery(percent);
        var value = Math.Clamp(percent ?? 0, 0, 100);
        BatteryFill.Fill = accent;
        BatteryFill.Width = 23.0 * value / 100.0;
        BatteryBody.BorderBrush = accent;
        BatteryCap.Background = accent;

        if (charging)
        {
            TitleText.Text = Localization.Format("Toast.ChargingPrefix", title);
        }

        Present();
    }

    public void ShowCpiToast(string title, string body)
    {
        BatteryIcon.Visibility = Visibility.Collapsed;
        CpiIcon.Visibility = Visibility.Visible;
        TitleText.Text = title;
        BodyText.Text = body;
        Present();
    }

    private void Present()
    {
        Left = -10000;
        Top = -10000;
        Show();
        PositionAboveTaskbar();
        AnimateIn();
        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void PositionAboveTaskbar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            var work = SystemParameters.WorkArea;
            Left = work.Left + (work.Width - ActualWidth) / 2.0;
            Top = work.Bottom - ActualHeight - 16;
            return;
        }

        // GetMonitorInfo returns physical pixels; convert to WPF DIPs using this
        // window's DPI so the toast stays centered above the taskbar regardless
        // of display scaling.
        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        var workLeft = info.Work.Left * scaleX;
        var workWidth = (info.Work.Right - info.Work.Left) * scaleX;
        var workBottom = info.Work.Bottom * scaleY;

        Left = workLeft + (workWidth - ActualWidth) / 2.0;
        Top = workBottom - ActualHeight - 16;
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private void AnimateIn()
    {
        // A Window cannot host a RenderTransform (WPF throws InvalidOperationException),
        // so the slide-in is applied to the inner Card element instead.
        var transform = new TranslateTransform(0, 14);
        Card.RenderTransform = transform;
        Opacity = 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    public void Dismiss()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        _closeTimer.Stop();

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) =>
        {
            try
            {
                Close();
            }
            catch
            {
            }
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void Card_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        Dismiss();
    }
}
