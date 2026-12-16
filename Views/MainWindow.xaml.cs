using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class MainWindow
{
    private readonly SteelSeriesDeviceService _deviceService = new();
    private readonly ObservableCollection<ButtonMapping> _mappings = new();
    private readonly DispatcherTimer _statusTimer;
    private readonly TrayService _tray = new();
    private ToastWindow? _toast;
    private bool _refreshing;
    private bool _profileReady;
    private bool _allowClose;
    private bool _lowBatteryNotified;
    private bool _wasCharging;
    private bool _notificationsArmed;
    private int _chargingStreak;
    private int _idleStreak;
    private DateTime _lastChargingToastAt = DateTime.MinValue;
    private DateTime _lastFullToastAt = DateTime.MinValue;
    private DateTime _lastLowToastAt = DateTime.MinValue;
    private MouseSettings _settings = MouseSettings.Default;
    private DateTime _statusHoldUntil = DateTime.MinValue;
    private string? _lastPresenceMessage;

    public MainWindow()
    {
        _settings = ProfileStore.Load();
        Localization.SetLanguage(_settings.Language);
        InitializeComponent();

        var assembly = Assembly.GetExecutingAssembly();
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        var version = assembly.GetName().Version;
        var versionStr = !string.IsNullOrWhiteSpace(informationalVersion)
            ? $"v{informationalVersion}"
            : version != null ? $"v{version}" : "v1.0.0-beta";
        VersionText.Text = versionStr;
        VersionStatusText.Text = versionStr;
        Title = $"WoW Wireless Studio {versionStr}";

        var savedSettings = _settings;
        foreach (ComboBoxItem item in ProfileBox.Items)
        {
            if (item.Tag is string tag && tag == savedSettings.Profile)
            {
                ProfileBox.SelectedItem = item;
                break;
            }
        }

        Cpi1Box.Text = savedSettings.Cpi1.ToString(CultureInfo.InvariantCulture);
        Cpi2Box.Text = savedSettings.Cpi2.ToString(CultureInfo.InvariantCulture);
        MouseDiagram.IsInGameMode = savedSettings.InGameMode;
        _profileReady = true;

        MouseDiagram.ButtonSelected += OnDiagramButtonSelected;
        AddDefaultMappings();
        ApplySavedMappings();
        MappingsGrid.ItemsSource = _mappings;
        MappingsGrid.SelectionChanged += MappingsGrid_SelectionChanged;

        _tray.ShowRequested += (_, _) => RestoreWindow();
        _tray.SettingsRequested += (_, _) => OpenTraySettings();
        _tray.ExitRequested += (_, _) =>
        {
            _allowClose = true;
            Close();
        };

        ApplyLanguage();

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _statusTimer.Tick += (_, _) => Refresh(isPolling: true);
        _statusTimer.Start();
        Closing += MainWindow_Closing;
        Loaded += (_, _) => FitToWorkArea();
        Closed += (_, _) =>
        {
            _statusTimer.Stop();
            _tray.Dispose();
        };
    }

    // The designed layout needs ~940 DIP of height. On 1080p displays with
    // 125-150% scaling the work area is shorter than that, so clamp the window
    // to the usable area instead of letting the footer slide under the taskbar.
    private void FitToWorkArea()
    {
        var available = SystemParameters.WorkArea.Height - 32;
        if (available <= 0)
        {
            return;
        }

        if (Height > available)
        {
            Height = available;
        }

        Top = Math.Max(0, SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - Height) / 2.0);
    }

    private void OnDiagramButtonSelected(object? sender, int buttonIndex)
    {
        foreach (var item in _mappings)
        {
            if (item.Index == buttonIndex)
            {
                MappingsGrid.SelectedItem = item;
                MappingsGrid.ScrollIntoView(item);
                MouseDiagram.HighlightButton(buttonIndex);
                StatusText.Text = Localization.Format("Status.Selected", item.DisplayName, buttonIndex);
                _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
                break;
            }
        }
    }

    private void MappingsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        ButtonMapping? mapping = row?.DataContext as ButtonMapping
            ?? (e.OriginalSource as FrameworkElement)?.DataContext as ButtonMapping
            ?? MappingsGrid.SelectedItem as ButtonMapping;
        if (mapping == null)
        {
            return;
        }

        MappingsGrid.SelectedItem = mapping;
        EditMapping(mapping);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void MappingsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MappingsGrid.SelectedItem is ButtonMapping mapping)
        {
            MouseDiagram.HighlightButton(mapping.Index);
        }
    }

    private void AddDefaultMappings()
    {
        _mappings.Add(new ButtonMapping(1, "Left click", 1, 1, true));
        _mappings.Add(new ButtonMapping(2, "Right click", 1, 2, true));
        _mappings.Add(new ButtonMapping(3, "Middle click", 1, 3, true));
        _mappings.Add(new ButtonMapping(4, "Back", 1, 4, true));
        _mappings.Add(new ButtonMapping(5, "Forward", 1, 5, true));
        _mappings.Add(new ButtonMapping(6, "MMO 6", 7, 0x17, true));
        _mappings.Add(new ButtonMapping(7, "MMO 7", 7, 0x18, true));
        _mappings.Add(new ButtonMapping(8, "MMO 8", 7, 0x19, true));
        _mappings.Add(new ButtonMapping(9, "MMO 9", 7, 0x1A, true));
        _mappings.Add(new ButtonMapping(10, "MMO 10", 7, 0x1B, true));
        _mappings.Add(new ButtonMapping(11, "MMO 11", 7, 0x1C, true));
        _mappings.Add(new ButtonMapping(12, "MMO 12", 7, 0x1D, true));
        _mappings.Add(new ButtonMapping(13, "MMO 13", 7, 0x1E, true));
        _mappings.Add(new ButtonMapping(14, "MMO 14", 7, 0x1F, true));
    }

    private void ApplySavedMappings()
    {
        if (_settings.Mappings == null)
        {
            return;
        }

        foreach (var saved in _settings.Mappings)
        {
            for (int i = 0; i < _mappings.Count; i++)
            {
                var current = _mappings[i];
                if (current.Index != saved.Index)
                {
                    continue;
                }

                var isDisabled = saved.TargetUsagePage == 0 && saved.TargetUsageId == 0;
                _mappings[i] = new ButtonMapping(
                    current.Index,
                    current.Name,
                    saved.TargetUsagePage,
                    saved.TargetUsageId,
                    TargetIsPress: !isDisabled,
                    KeySequence: isDisabled ? null : saved.KeySequence);
                break;
            }
        }
    }

    private void SaveMappings()
    {
        var mappings = new List<SavedMapping>();
        foreach (var mapping in _mappings)
        {
            mappings.Add(new SavedMapping(
                mapping.Index,
                mapping.TargetUsagePage,
                mapping.TargetUsageId,
                mapping.KeySequence));
        }

        _settings = _settings with { Mappings = mappings.ToArray() };
        ProfileStore.Save(_settings);
    }

    private ButtonMapping DefaultMappingFor(ButtonMapping mapping)
    {
        var defaults = new[]
        {
            new ButtonMapping(1, "Left click", 1, 1, true),
            new ButtonMapping(2, "Right click", 1, 2, true),
            new ButtonMapping(3, "Middle click", 1, 3, true),
            new ButtonMapping(4, "Back", 1, 4, true),
            new ButtonMapping(5, "Forward", 1, 5, true),
            new ButtonMapping(6, "MMO 6", 7, 0x17, true),
            new ButtonMapping(7, "MMO 7", 7, 0x18, true),
            new ButtonMapping(8, "MMO 8", 7, 0x19, true),
            new ButtonMapping(9, "MMO 9", 7, 0x1A, true),
            new ButtonMapping(10, "MMO 10", 7, 0x1B, true),
            new ButtonMapping(11, "MMO 11", 7, 0x1C, true),
            new ButtonMapping(12, "MMO 12", 7, 0x1D, true),
            new ButtonMapping(13, "MMO 13", 7, 0x1E, true),
            new ButtonMapping(14, "MMO 14", 7, 0x1F, true)
        };
        return defaults.FirstOrDefault(item => item.Index == mapping.Index) ?? mapping;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button refreshButton)
        {
            refreshButton.IsEnabled = false;
            refreshButton.Content = Localization.T("Main.Refreshing");
            try
            {
                Refresh();
                StatusText.Text = Localization.Format("Status.RefreshedAt", DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture));
                _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
                await System.Threading.Tasks.Task.Delay(350);
            }
            finally
            {
                refreshButton.Content = Localization.T("Main.Refresh");
                refreshButton.IsEnabled = true;
            }
        }
    }

    private void Refresh(bool isPolling = false)
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var snapshot = _deviceService.GetSnapshot();
            BatteryText.Text = snapshot.BatteryLevel;
            ChargingText.Text = snapshot.BatterySubtitle;
            ConnectionText.Text = snapshot.IsDevicePresent
                ? Localization.DescribeConnection(snapshot.RawChargeMode, snapshot.RawRfMode, snapshot.UsbMode)
                : Localization.T("Connection.Disconnected");
            RfText.Text = snapshot.IsDevicePresent
                ? Localization.DescribeRf(snapshot.RawRfMode, snapshot.RawRfStatus)
                : Localization.T("Common.NoData");
            RawText.Text = snapshot.RawDetail;
            UpdatedText.Text = DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
            BatteryText.Foreground = (Brush)FindResource(snapshot.BatteryColor + "Brush");
            UpdateBatteryVisuals(snapshot);
            UsbModeText.Text = snapshot.UsbMode switch
            {
                "wired" => Localization.T("Usb.Wired"),
                "wireless" => Localization.T("Usb.Wireless"),
                _ => Localization.T("Usb.None")
            };

            UpdateTray(snapshot);
            EvaluateNotifications(snapshot);

            var presenceMessage = snapshot.IsDevicePresent
                ? Localization.Format("Status.DeviceDetected", snapshot.DeviceId)
                : Localization.T("Status.DeviceNotDetected");

            if (snapshot.Diagnostic != null)
            {
                presenceMessage += "\n" + snapshot.Diagnostic;
            }

            if (!isPolling)
            {
                StatusText.Text = presenceMessage;
                _lastPresenceMessage = presenceMessage;
            }
            else if (presenceMessage != _lastPresenceMessage && DateTime.UtcNow >= _statusHoldUntil)
            {
                StatusText.Text = presenceMessage;
                _lastPresenceMessage = presenceMessage;
            }
        }
        catch (Exception ex)
        {
            if (!isPolling || DateTime.UtcNow >= _statusHoldUntil)
            {
                StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = _settings with
            {
                Cpi1 = ParseUInt(Cpi1Box.Text),
                Cpi2 = ParseUInt(Cpi2Box.Text),
                PollingRate = ParseUInt(((ComboBoxItem)PollingBox.SelectedItem).Content.ToString()!),
                LiftOffDistance = (uint)LiftBox.SelectedIndex,
                InGameMode = MouseDiagram.IsInGameMode,
                Profile = GetSelectedProfile()
            };

            _deviceService.ApplyDpi(settings.Cpi1);
            ProfileStore.Save(settings);
            _settings = settings;
            StatusText.Text = Localization.Format("Status.DpiApplied", settings.Cpi1);
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
        }
    }

    private void EditMapping_Click(object sender, RoutedEventArgs e)
    {
        if (MappingsGrid.SelectedItem is not ButtonMapping mapping)
        {
            StatusText.Text = Localization.T("Status.SelectButtonFirst");
            return;
        }

        EditMapping(mapping);
    }

    private void EditMapping(ButtonMapping mapping)
    {
        try
        {
            var dialog = new KeyMappingDialog(mapping) { Owner = IsVisible ? this : null };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var updated = new ButtonMapping(
                mapping.Index,
                mapping.Name,
                dialog.TargetUsagePage,
                dialog.TargetUsageId,
                TargetIsPress: !dialog.IsDisabled,
                KeySequence: dialog.KeySequence);

            _deviceService.ApplyMapping(updated);

            var index = _mappings.IndexOf(mapping);
            if (index >= 0)
            {
                _mappings[index] = updated;
            }

            SaveMappings();
            MappingsGrid.Items.Refresh();
            MappingsGrid.SelectedItem = updated;
            MappingsGrid.ScrollIntoView(updated);
            MouseDiagram.HighlightButton(updated.Index);
            StatusText.Text = Localization.Format("Status.MappingApplied", updated.DisplayName, updated.Target);
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
        }
    }

    private void ResetMapping_Click(object sender, RoutedEventArgs e)
    {
        if (MappingsGrid.SelectedItem is not ButtonMapping mapping)
        {
            StatusText.Text = Localization.T("Status.SelectButtonFirst");
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
            return;
        }

        var confirm = MessageBox.Show(
            Localization.Format("Dialog.ResetButton.Message", mapping.DisplayName, mapping.Index),
            Localization.T("Dialog.ResetButton.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _deviceService.ResetMapping(mapping.Index);
            var restored = DefaultMappingFor(mapping);
            var index = _mappings.IndexOf(mapping);
            if (index >= 0)
            {
                _mappings[index] = restored;
            }

            SaveMappings();
            MappingsGrid.Items.Refresh();
            MappingsGrid.SelectedItem = restored;
            StatusText.Text = Localization.Format("Status.ButtonReset", restored.DisplayName);
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
        }
    }

    private void ResetAllMappings_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            Localization.T("Dialog.ResetAll.Message"),
            Localization.T("Dialog.ResetAll.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var (cleared, failed) = _deviceService.ResetAllMappings();
            _settings = _settings with { Mappings = null };
            ProfileStore.Save(_settings);
            for (int i = 0; i < _mappings.Count; i++)
            {
                _mappings[i] = DefaultMappingFor(_mappings[i]);
            }

            MappingsGrid.Items.Refresh();
            StatusText.Text = failed == 0
                ? Localization.Format("Status.AllReset", cleared)
                : Localization.Format("Status.AllResetPartial", cleared, failed);
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
        }
    }

    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_profileReady)
        {
            return;
        }

        StatusText.Text = Localization.Format("Status.ProfileChanged", GetSelectedProfile());
        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private string GetSelectedProfile() =>
        (ProfileBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Default";

    private void UpdateBatteryVisuals(DeviceSnapshot snapshot)
    {
        var accent = (Brush)FindResource(snapshot.BatteryColor + "Brush");
        var reported = snapshot.BatteryReported;
        var percent = reported ? snapshot.BatteryPercent!.Value : 0;
        percent = Math.Clamp(percent, 0, 100);

        var muted = (Brush)FindResource("MutedBrush");
        var text = (Brush)FindResource("TextBrush");
        var warning = (Brush)FindResource("WarnBrush");
        var danger = (Brush)FindResource("DangerBrush");
        var accentCyan = (Brush)FindResource("AccentBrush");

        BatteryFill.Fill = reported ? accent : muted;
        BatteryFill.Width = reported ? 82.0 * percent / 100.0 : 0;
        BatteryFill.Height = 32;
        BatteryFill.Opacity = reported ? 1.0 : 0.2;
        BatteryBody.BorderBrush = reported ? accent : muted;
        BatteryBody.Opacity = reported ? 1.0 : 0.55;
        BatteryShell.BorderBrush = reported ? accent : muted;
        BatteryCap.Background = reported ? accent : muted;
        BatteryChargingBolt.Visibility = snapshot.IsCharging ? Visibility.Visible : Visibility.Collapsed;
        BatteryUnknownGlyph.Visibility = reported ? Visibility.Collapsed : Visibility.Visible;
        BatteryUnknownGlyph.Stroke = snapshot.IsDevicePresent ? muted : danger;

        BatteryText.Foreground = reported ? accent : (snapshot.IsDevicePresent ? text : muted);
        BatteryStateText.Text = !snapshot.IsDevicePresent
            ? Localization.T("Battery.State.Offline")
            : !snapshot.StatusAvailable
                ? Localization.T("Battery.State.Waiting")
                : snapshot.RawChargeMode == 8
                    ? Localization.T("Battery.State.Error")
                    : snapshot.IsCharging
                        ? Localization.T("Battery.State.Charging")
                        : Localization.T("Battery.State.OnBattery");
        BatteryStateText.Foreground = !snapshot.IsDevicePresent
            ? muted
            : snapshot.RawChargeMode == 8
                ? danger
                : snapshot.IsCharging
                    ? warning
                    : reported
                        ? accentCyan
                        : muted;
        BatteryStateBadge.Background = !snapshot.IsDevicePresent
            ? (Brush)FindResource("SurfaceAltBrush")
            : snapshot.RawChargeMode == 8
                ? (Brush)FindResource("SurfaceAltBrush")
                : (Brush)FindResource("SurfaceBrush");

        if (snapshot.IsDevicePresent && (!snapshot.StatusAvailable || !snapshot.BatteryReported || snapshot.RawChargeMode == 8))
        {
            BatteryHintText.Text = snapshot.RawChargeMode == 8
                ? Localization.T("Battery.Hint.ChargerError")
                : !snapshot.StatusAvailable
                    ? Localization.T("Battery.Hint.Waiting")
                    : Localization.T("Battery.Hint.UnsupportedCode");
            BatteryErrorHint.Visibility = Visibility.Visible;
        }
        else
        {
            BatteryErrorHint.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateTray(DeviceSnapshot snapshot)
    {
        var batteryLabel = snapshot.BatteryReported
            ? snapshot.BatteryLevel
            : snapshot.IsDevicePresent
                ? Localization.T("Tray.BatteryPending")
                : Localization.T("Tray.NoMouse");
        var chargingLabel = snapshot.StatusAvailable
            ? snapshot.IsCharging
                ? Localization.T("Tray.Charging")
                : Localization.T("Tray.NotCharging")
            : Localization.T("Tray.Waiting");
        var text = batteryLabel;
        var showBattery = true;

        switch (_settings.TrayDisplay)
        {
            case "Icon only":
                text = "WoW Wireless Studio · " + chargingLabel;
                break;
            case "Battery only":
                text = $"WoW Wireless · {batteryLabel}";
                break;
            default:
                text = $"WoW Wireless · {batteryLabel} · {chargingLabel}";
                break;
        }

        _tray.Update(text, snapshot.BatteryReported ? snapshot.BatteryPercent : null, snapshot.IsCharging, showBattery);
    }

    private void EvaluateNotifications(DeviceSnapshot snapshot)
    {
        // A polling sample that lost the backend reports no status at all. Treat
        // it as "unknown" instead of "not charging", otherwise the state flips
        // every other poll and re-fires "charging started" like a metronome.
        if (!snapshot.IsDevicePresent || !snapshot.StatusAvailable)
        {
            _chargingStreak = 0;
            _idleStreak = 0;
            return;
        }

        var percent = snapshot.BatteryPercent;
        var charging = snapshot.IsCharging;
        var threshold = ParseThreshold(_settings.BatteryAlert);

        // First sample after launch only primes the state so we never fire a
        // spurious "charging started" or low-battery toast on startup.
        if (!_notificationsArmed)
        {
            _wasCharging = charging;
            _lowBatteryNotified = threshold.HasValue && percent.HasValue && percent.Value <= threshold.Value;
            _notificationsArmed = true;
            return;
        }

        // Require two consecutive samples before accepting a transition. The
        // SteelSeries backend occasionally returns a single stale frame, and a
        // real charging change is persistent.
        if (charging)
        {
            _chargingStreak++;
            _idleStreak = 0;
        }
        else
        {
            _idleStreak++;
            _chargingStreak = 0;
        }

        var cooldown = TimeSpan.FromMinutes(2);
        var now = DateTime.UtcNow;

        if (charging && _chargingStreak >= 2 && !_wasCharging)
        {
            _wasCharging = true;
            if (_settings.ChargingToast && now - _lastChargingToastAt > cooldown)
            {
                _lastChargingToastAt = now;
                ShowToast(
                    Localization.T("Toast.ChargingStarted"),
                    Localization.Format("Toast.ChargingBody", snapshot.BatteryLevel),
                    percent,
                    true);
            }
        }
        else if (!charging && _idleStreak >= 2 && _wasCharging)
        {
            _wasCharging = false;
            if (_settings.FullToast && percent >= 100 && now - _lastFullToastAt > cooldown)
            {
                _lastFullToastAt = now;
                ShowToast(
                    Localization.T("Toast.BatteryFullTitle"),
                    Localization.Format("Toast.BatteryFullBody", snapshot.BatteryLevel),
                    percent,
                    false);
            }
        }

        if (!charging && _idleStreak >= 2 && threshold.HasValue && percent.HasValue)
        {
            if (percent.Value <= threshold.Value && !_lowBatteryNotified &&
                now - _lastLowToastAt > cooldown)
            {
                _lowBatteryNotified = true;
                _lastLowToastAt = now;
                ShowToast(
                    Localization.T("Toast.LowBatteryTitle"),
                    Localization.Format("Toast.LowBatteryBody", snapshot.BatteryLevel),
                    percent,
                    false);
            }
            else if (percent.Value > threshold.Value + 5)
            {
                _lowBatteryNotified = false;
            }
        }
    }

    private static int? ParseThreshold(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "Off")
        {
            return null;
        }

        return int.TryParse(value.TrimEnd('%'), out var result) ? result : null;
    }

    private void ShowToast(string title, string body, int? percent, bool charging)
    {
        if (_toast != null)
        {
            try
            {
                _toast.Close();
            }
            catch
            {
            }
        }

        _toast = new ToastWindow();
        _toast.Closed += (_, _) => _toast = null;
        _toast.ShowToast(title, body, percent, charging);
    }

    private void TraySettings_Click(object sender, RoutedEventArgs e)
    {
        OpenTraySettings();
    }

    private void OpenTraySettings()
    {
        var window = new TraySettingsWindow(_settings) { Owner = IsVisible ? this : null };
        window.PreviewRequested += (_, _) => ShowToast(
            Localization.T("Toast.LowBatteryTitle"),
            Localization.T("Toast.PreviewLowBody"),
            20,
            false);

        if (window.ShowDialog() != true)
        {
            return;
        }

        var updated = _settings with
        {
            TrayDisplay = window.TrayDisplay,
            BatteryAlert = window.BatteryAlert,
            ChargingToast = window.ChargingToast,
            FullToast = window.FullToast,
            Language = window.LanguageCode
        };

        Localization.SetLanguage(updated.Language);
        ProfileStore.Save(updated);
        _settings = updated;
        ApplyLanguage();
        StatusText.Text = Localization.Format("Status.SettingsSaved", updated.BatteryAlert);
        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        Hide();
        _tray.Notify("WoW Wireless Studio", Localization.T("Tray.StillRunning"));
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    private static uint ParseUInt(string value) => uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint result)
        ? result
        : throw new InvalidOperationException(Localization.T("Error.InvalidNumber"));

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string code)
        {
            return;
        }

        var normalized = Localization.Normalize(code);
        if (normalized == Localization.CurrentLanguage)
        {
            return;
        }

        Localization.SetLanguage(normalized);
        _settings = _settings with { Language = normalized };
        ProfileStore.Save(_settings);
        ApplyLanguage();
        StatusText.Text = Localization.T("Status.Ready");
        _statusHoldUntil = DateTime.UtcNow.AddSeconds(2);
    }

    private void ApplyLanguage()
    {
        SubtitleText.Text = Localization.T("Main.Subtitle");
        SettingsButton.Content = Localization.T("Main.Settings");
        RefreshButton.Content = Localization.T("Main.Refresh");
        ApplyButton.Content = Localization.T("Main.ApplySettings");

        BatteryHeaderText.Text = Localization.T("Battery.Header");
        ChargingText.Text = Localization.T("Battery.WaitingTelemetry");
        LinkHeaderText.Text = Localization.T("Link.Header");
        ConnectionLabel.Content = Localization.T("Link.Connection");
        RfLabel.Content = Localization.T("Link.RfStatus");
        UpdatedLabel.Content = Localization.T("Link.Updated");
        RawExpander.Header = Localization.T("Link.RawTelemetry");

        MappingsTitle.Text = Localization.T("Mappings.Title");
        EditSelectedButton.Content = Localization.T("Mappings.EditSelected");
        ResetButton.Content = Localization.T("Mappings.ResetButton");
        ResetAllButton.Content = Localization.T("Mappings.ResetAll");

        Cpi1Label.Content = Localization.T("Settings.Cpi1");
        Cpi2Label.Content = Localization.T("Settings.Cpi2");
        PollingLabel.Content = Localization.T("Settings.PollingRate");
        LiftLabel.Content = Localization.T("Settings.LiftOff");
        LiftLowItem.Content = Localization.T("Lift.Low");
        LiftMediumItem.Content = Localization.T("Lift.Medium");
        LiftHighItem.Content = Localization.T("Lift.High");
        ProfileLabel.Content = Localization.T("Settings.Profile");
        ProfileDefaultItem.Content = Localization.T("Profile.Default");
        ProfileOriginalItem.Content = Localization.T("Profile.OriginalReplica");
        SettingsHintText.Text = Localization.T("Settings.Hint");

        UpdateLanguageButtons();
        MouseDiagram.ApplyLanguage();
        _tray.ApplyLanguage();
        MappingsGrid.Items.Refresh();
        _lastPresenceMessage = null;
        Refresh(false);
    }

    private void UpdateLanguageButtons()
    {
        var selectedBackground = (Brush)FindResource("AccentSoftBrush");
        var selectedForeground = (Brush)FindResource("AccentBrush");
        var normalBackground = (Brush)FindResource("SurfaceBrush");
        var normalForeground = (Brush)FindResource("MutedBrush");

        void Style(Button button, bool selected)
        {
            button.Background = selected ? selectedBackground : normalBackground;
            button.Foreground = selected ? selectedForeground : normalForeground;
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }

        Style(EnglishButton, !Localization.IsChinese);
        Style(ChineseButton, Localization.IsChinese);
    }
}
