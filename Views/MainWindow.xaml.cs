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
    private readonly DispatcherTimer _cpiTimer;
    private readonly TrayService _tray = new();
    private ToastWindow? _toast;
    private bool _refreshing;
    private bool _shutdown;
    private uint _lastCpiStage = uint.MaxValue;
    private volatile bool _cpiRefreshRequested;
    private volatile bool _cpiRefreshRunning;
    private bool _devicePresent;
    private bool _profileReady;
    private bool _switchingProfile;
    private string _activeProfile = "Default";
    private Dictionary<string, MouseSettings> _profiles = new();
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
    private ButtonTestWindow? _buttonTestWindow;
    private bool _testWindowPrewarmed;
    private bool _independentMappingsRestored;

    public MainWindow()
    {
        _settings = ProfileStore.Load();
        if (string.IsNullOrWhiteSpace(_settings.Profile))
        {
            _settings = _settings with { Profile = "Default" };
        }
        else if (_settings.Profile == "Original replica")
        {
            _settings = WithCurrentGlobals(MouseSettings.OriginalReplica);
        }

        _profiles = ProfileStore.LoadProfiles(_settings);
        _activeProfile = _settings.Profile;
        Localization.SetLanguage(_settings.Language);
        InitializeComponent();
        ContentRendered += MainWindow_ContentRendered;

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
        RebuildProfileItems();
        PopulateSettingsUi(savedSettings);
        _profileReady = true;

        MouseDiagram.ButtonSelected += OnDiagramButtonSelected;
        AddDefaultMappings();
        ApplySavedMappings();
        TryRestoreIndependentMappings();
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

        _deviceService.NativeCpiButtonPressed += () =>
        {
            _cpiRefreshRequested = true;
            if (_cpiRefreshRunning)
            {
                return;
            }

            _cpiRefreshRunning = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                while (_cpiRefreshRequested && !_shutdown)
                {
                    _cpiRefreshRequested = false;
                    var result = _deviceService.ReadCpiLevel();
                    for (int attempt = 0; attempt < 1 && !result.Ok; attempt++)
                    {
                        System.Threading.Thread.Sleep(20);
                        result = _deviceService.ReadCpiLevel();
                    }

                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_shutdown || !result.Ok || result.Level is not (1 or 2))
                        {
                            return;
                        }

                        ApplyCpiStage(result.Level);
                    });
                }

                _cpiRefreshRunning = false;
            });
        };

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _statusTimer.Tick += (_, _) => Refresh(isPolling: true);
        _statusTimer.Start();
        _cpiTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _cpiTimer.Tick += (_, _) => PollCpiStage();
        _cpiTimer.Start();
        Closing += MainWindow_Closing;
        Loaded += (_, _) => FitToWorkArea();
        Closed += (_, _) =>
        {
            _shutdown = true;
            _statusTimer.Stop();
            _cpiTimer.Stop();
            _tray.Dispose();
            _deviceService.Dispose();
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
        if (buttonIndex == MouseDiagramView.CpiButtonIndex)
        {
            MappingsGrid.SelectedItem = null;
            MouseDiagram.HighlightButton(buttonIndex);
            FlashCpiSettings();
            StatusText.Text = _lastCpiStage is 1 or 2
                ? Localization.Format("Status.CpiSelected", _lastCpiStage)
                : Localization.T("Status.CpiSelectedUnknown");
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
            return;
        }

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

    private DispatcherTimer? _cpiFlashTimer;
    private int _cpiFlashTicks;

    private void FlashCpiSettings()
    {
        if (CpiSettingsCard == null)
        {
            return;
        }

        var accent = (Brush)FindResource("AccentBrush");
        CpiSettingsCard.BorderBrush = accent;
        CpiSettingsCard.BorderThickness = new Thickness(2);

        _cpiFlashTimer?.Stop();
        _cpiFlashTicks = 0;
        _cpiFlashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _cpiFlashTimer.Tick += (_, _) =>
        {
            _cpiFlashTicks++;
            bool on = _cpiFlashTicks % 2 == 1;
            CpiSettingsCard.BorderBrush = on ? accent : (Brush)FindResource("BorderBrush");
            if (_cpiFlashTicks >= 7)
            {
                _cpiFlashTimer.Stop();
                CpiSettingsCard.BorderBrush = (Brush)FindResource("BorderBrush");
                CpiSettingsCard.BorderThickness = new Thickness(1);
            }
        };
        _cpiFlashTimer.Start();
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
        foreach (ButtonMapping mapping in DefaultMappings())
        {
            _mappings.Add(mapping);
        }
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

    private void TryRestoreIndependentMappings()
    {
        if (!_deviceService.HasLiveMappingTransport)
        {
            _independentMappingsRestored = false;
            return;
        }

        try
        {
            _deviceService.StartIndependentMappingSession();
            if (!_settings.InGameMode)
            {
                _deviceService.RestoreIndependentMappings(_mappings);
            }

            _independentMappingsRestored = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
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
        var defaults = DefaultMappings();
        return defaults.FirstOrDefault(item => item.Index == mapping.Index) ?? mapping;
    }

    private static ButtonMapping[] DefaultMappings() => new[]
    {
        new ButtonMapping(1, "Left click", 1, 1, true),
        new ButtonMapping(2, "Right click", 1, 2, true),
        new ButtonMapping(3, "Middle click", 1, 3, true),
        new ButtonMapping(4, "Back", 1, 4, true),
        new ButtonMapping(5, "Forward", 1, 5, true),
        new ButtonMapping(6, "MMO 6", 7, 0x23, true),
        new ButtonMapping(7, "MMO 7", 7, 0x24, true),
        new ButtonMapping(8, "MMO 8", 7, 0x25, true),
        new ButtonMapping(9, "MMO 9", 7, 0x26, true),
        new ButtonMapping(10, "MMO 10", 7, 0x27, true)
    };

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
            if (_deviceService.HasLiveMappingTransport != _independentMappingsRestored)
            {
                TryRestoreIndependentMappings();
            }

            string? mappingDebug = _deviceService.MappingSessionDebugState;
            if (mappingDebug != null)
            {
                if (_buttonTestWindow == null && _deviceService.IsMappingSessionSuspended)
                {
                    _deviceService.ResumeIndependentMappingSession();
                }

                try
                {
                    System.IO.File.WriteAllText(
                        System.IO.Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "WoWWirelessStudio", "mapping-debug.txt"),
                        DateTime.Now.ToString("HH:mm:ss.fff") + " " + mappingDebug);
                }
                catch
                {
                }
            }

            try
            {
                string trace = _deviceService.MappingSessionActionTrace;
                if (!string.IsNullOrEmpty(trace))
                {
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "WoWWirelessStudio", "mapping-trace.txt"),
                        trace);
                }
            }
            catch
            {
            }

            var snapshot = _deviceService.GetSnapshot();
            _devicePresent = snapshot.IsDevicePresent;
            BatteryText.Text = snapshot.BatteryLevel;
            ChargingText.Text = snapshot.BatterySubtitle;
            ConnectionText.Text = snapshot.IsDevicePresent
                ? Localization.DescribeConnection(snapshot.RawChargeMode, snapshot.RawRfMode, snapshot.UsbMode)
                : Localization.T("Connection.Disconnected");
            RfText.Text = snapshot.IsDevicePresent
                ? Localization.DescribeRf(snapshot.RawRfMode, snapshot.RawRfStatus)
                : Localization.T("Common.NoData");
            UpdateCpiDisplay(snapshot.IsDevicePresent);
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
                ? snapshot.DeviceId == 0
                    ? Localization.T("Status.DeviceDetectedIndependent")
                    : Localization.Format("Status.DeviceDetected", snapshot.DeviceId)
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
        if (IsReplicaActive)
        {
            return;
        }

        try
        {
            bool wasInGameMode = _settings.InGameMode;
            var settings = _settings with
            {
                Cpi1 = ParseUInt(((ComboBoxItem)Cpi1Box.SelectedItem).Content.ToString()!),
                Cpi2 = ParseUInt(((ComboBoxItem)Cpi2Box.SelectedItem).Content.ToString()!),
                PollingRate = ParseUInt(((ComboBoxItem)PollingBox.SelectedItem).Content.ToString()!),
                LiftOffDistance = (uint)LiftBox.SelectedIndex + 1,
                LightIntensity = (uint)BrightnessBox.SelectedIndex + 1,
                LightPulsation = (uint)PulsationBox.SelectedIndex + 1,
                InGameMode = MouseDiagram.IsInGameMode,
                Profile = GetSelectedProfile()
            };

            _deviceService.ApplySettings(settings);
            ProfileStore.Save(settings);
            _settings = settings;
            if (!IsReplicaActive)
            {
                _profiles[_activeProfile] = settings;
                ProfileStore.SaveProfiles(_profiles);
            }
            if (wasInGameMode && !settings.InGameMode)
            {
                ApplyProfileMappings(null);
            }
            StatusText.Text = settings.InGameMode != wasInGameMode
                ? Localization.T(settings.InGameMode ? "Status.InGameModeOn" : "Status.InGameModeOff")
                : Localization.Format("Status.DpiApplied", settings.Cpi1);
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

    private void TestButtons_Click(object sender, RoutedEventArgs e)
    {
        if (_buttonTestWindow is { IsLoaded: true })
        {
            _buttonTestWindow.Activate();
            return;
        }

        _buttonTestWindow = new ButtonTestWindow(_mappings, _deviceService)
        {
            Owner = IsVisible ? this : null
        };
        _statusTimer.Stop();
        _cpiTimer.Stop();
        _buttonTestWindow.CpiStageChanged += (_, stage) =>
        {
            _lastCpiStage = stage;
            UpdateCpiDisplay();
            ShowCpiToast(stage);
        };
        _buttonTestWindow.Closed += (_, _) =>
        {
            _buttonTestWindow = null;
            _statusTimer.Start();
            _cpiTimer.Start();
            Refresh(isPolling: true);
        };
        _buttonTestWindow.Show();
    }

    private void EditMapping(ButtonMapping mapping)
    {
        if (IsReplicaActive)
        {
            StatusText.Text = Localization.T("Settings.ReplicaHint");
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
            return;
        }

        if (_settings.InGameMode)
        {
            StatusText.Text = Localization.T("Settings.InGameModeEditBlocked");
            _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
            return;
        }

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
        if (!_profileReady || _switchingProfile)
        {
            return;
        }

        string target = GetSelectedProfile();
        if (target != _activeProfile)
        {
            SwitchProfile(target);
        }
    }

    private string GetSelectedProfile() =>
        (ProfileBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Default";

    private void RebuildProfileItems()
    {
        _switchingProfile = true;
        try
        {
            while (ProfileBox.Items.Count > 2)
            {
                ProfileBox.Items.RemoveAt(1);
            }

            int insertIndex = 1;
            foreach (string name in _profiles.Keys
                .Where(name => name != "Default")
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase))
            {
                ProfileBox.Items.Insert(insertIndex++, new ComboBoxItem
                {
                    Tag = name,
                    Content = name
                });
            }

            ProfileBox.SelectedIndex = 0;
            foreach (ComboBoxItem item in ProfileBox.Items)
            {
                if (item.Tag is string tag && tag == _activeProfile)
                {
                    ProfileBox.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _switchingProfile = false;
        }

        UpdateProfileButtons();
    }

    private void UpdateProfileButtons()
    {
        bool replica = IsReplicaActive;
        DeleteProfileButton.IsEnabled = _activeProfile != "Default" && !replica;
        Cpi1Box.IsEnabled = !replica;
        Cpi2Box.IsEnabled = !replica;
        PollingBox.IsEnabled = !replica;
        LiftBox.IsEnabled = !replica;
        BrightnessBox.IsEnabled = !replica;
        PulsationBox.IsEnabled = !replica;
        ApplyButton.IsEnabled = !replica;
        EditSelectedButton.IsEnabled = !replica;
        ResetButton.IsEnabled = !replica;
        ResetAllButton.IsEnabled = !replica;
        SettingsHintText.Text = Localization.T(replica ? "Settings.ReplicaHint" : "Settings.Hint");
    }

    private bool IsReplicaActive => _activeProfile == "Original replica";

    private MouseSettings WithCurrentGlobals(MouseSettings settings) => settings with
    {
        TrayDisplay = _settings.TrayDisplay,
        BatteryAlert = _settings.BatteryAlert,
        ChargingToast = _settings.ChargingToast,
        FullToast = _settings.FullToast,
        Language = _settings.Language
    };

    private MouseSettings CaptureUiSettings() => _settings with
    {
        Cpi1 = Cpi1Box.SelectedItem is ComboBoxItem cpi1Item &&
            uint.TryParse(cpi1Item.Content?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint cpi1)
                ? cpi1 : _settings.Cpi1,
        Cpi2 = Cpi2Box.SelectedItem is ComboBoxItem cpi2Item &&
            uint.TryParse(cpi2Item.Content?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint cpi2)
                ? cpi2 : _settings.Cpi2,
        PollingRate = PollingBox.SelectedItem is ComboBoxItem pollingItem &&
            uint.TryParse(pollingItem.Content?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint polling)
                ? polling : _settings.PollingRate,
        LiftOffDistance = LiftBox.SelectedIndex >= 0
            ? (uint)LiftBox.SelectedIndex + 1 : _settings.LiftOffDistance,
        LightIntensity = BrightnessBox.SelectedIndex >= 0
            ? (uint)BrightnessBox.SelectedIndex + 1 : _settings.LightIntensity,
        LightPulsation = PulsationBox.SelectedIndex >= 0
            ? (uint)PulsationBox.SelectedIndex + 1 : _settings.LightPulsation,
        InGameMode = MouseDiagram.IsInGameMode
    };

    private void PopulateSettingsUi(MouseSettings settings)
    {
        SelectCpiValue(Cpi1Box, settings.Cpi1);
        SelectCpiValue(Cpi2Box, settings.Cpi2);
        SelectPollingRate(settings.PollingRate);
        LiftBox.SelectedIndex = (int)Math.Clamp(settings.LiftOffDistance, 1u, 5u) - 1;
        BrightnessBox.SelectedIndex = (int)Math.Clamp(settings.LightIntensity, 1u, 4u) - 1;
        PulsationBox.SelectedIndex = (int)Math.Clamp(settings.LightPulsation, 1u, 4u) - 1;
        MouseDiagram.IsInGameMode = settings.InGameMode;
    }

    private void ReloadMappings()
    {
        _mappings.Clear();
        AddDefaultMappings();
        ApplySavedMappings();
        MappingsGrid.Items.Refresh();
    }

    private void SwitchProfile(string name)
    {
        if (!IsReplicaActive)
        {
            _profiles[_activeProfile] = CaptureUiSettings() with { Profile = _activeProfile };
        }

        ButtonMapping[] previousMappings = _mappings.ToArray();

        var next = WithCurrentGlobals(name == "Original replica"
            ? MouseSettings.OriginalReplica
            : (_profiles.TryGetValue(name, out MouseSettings? stored) ? stored : MouseSettings.Default) with
            {
                Profile = name
            });

        _settings = next;
        _activeProfile = name;
        if (!IsReplicaActive)
        {
            _profiles[name] = next;
        }

        PopulateSettingsUi(next);
        ReloadMappings();
        ProfileStore.SaveProfiles(_profiles);
        ProfileStore.Save(next);
        ApplyProfileToDevice(next, previousMappings);
        UpdateProfileButtons();
    }

    private void ApplyProfileToDevice(MouseSettings settings, ButtonMapping[]? previousMappings)
    {
        try
        {
            _deviceService.ApplySettings(settings);
            if (!settings.InGameMode)
            {
                ApplyProfileMappings(previousMappings);
            }
            StatusText.Text = Localization.Format("Status.ProfileApplied", settings.Profile);
        }
        catch
        {
            StatusText.Text = Localization.Format("Status.ProfileSaved", settings.Profile);
        }

        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void ApplyProfileMappings(ButtonMapping[]? previousMappings)
    {
        if (_deviceService.HasLiveMappingTransport)
        {
            _deviceService.RestoreIndependentMappings(_mappings);
            return;
        }

        foreach (ButtonMapping mapping in _mappings)
        {
            ButtonMapping? before = previousMappings?.FirstOrDefault(item => item.Index == mapping.Index);
            if (before == mapping)
            {
                continue;
            }

            if (mapping == DefaultMappingFor(mapping))
            {
                _deviceService.ResetMapping(mapping.Index);
            }
            else
            {
                _deviceService.ApplyMapping(mapping);
            }
        }
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ProfileNameDialog(_profiles.Keys.ToList()) { Owner = IsVisible ? this : null };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        string name = dialog.ProfileName;
        var current = CaptureUiSettings();
        if (!IsReplicaActive)
        {
            _profiles[_activeProfile] = current with { Profile = _activeProfile };
        }

        _profiles[name] = current with { Profile = name };
        _settings = _profiles[name];
        _activeProfile = name;
        ProfileStore.SaveProfiles(_profiles);
        ProfileStore.Save(_settings);
        RebuildProfileItems();
        StatusText.Text = Localization.Format("Status.ProfileAdded", name);
        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile == "Default" || IsReplicaActive)
        {
            return;
        }

        string removed = _activeProfile;
        var confirm = MessageBox.Show(
            Localization.Format("Dialog.DeleteProfile.Message", removed),
            Localization.T("Dialog.DeleteProfile.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        SwitchProfile("Default");
        _profiles.Remove(removed);
        ProfileStore.SaveProfiles(_profiles);
        RebuildProfileItems();
        StatusText.Text = Localization.Format("Status.ProfileDeleted", removed);
        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void ExportProfiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"WoW-Wireless-Studio-backup-{DateTime.Now:yyyyMMdd}.json",
            DefaultExt = ".json",
            Filter = Localization.T("Dialog.JsonFilter")
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var current = CaptureUiSettings() with { Profile = _activeProfile };
            if (!IsReplicaActive)
            {
                _profiles[_activeProfile] = current;
            }

            ProfileStore.Export(dialog.FileName, current, _profiles);
            StatusText.Text = Localization.Format("Status.SettingsExported", dialog.FileName);
        }
        catch (Exception ex)
        {
            StatusText.Text = Localization.T("Status.ErrorPrefix") + ex.Message;
        }

        _statusHoldUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void ImportProfiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            DefaultExt = ".json",
            Filter = Localization.T("Dialog.JsonFilter")
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var confirm = MessageBox.Show(
            Localization.T("Dialog.ImportBackup.Message"),
            Localization.T("Dialog.ImportBackup.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            ButtonMapping[] previousMappings = _mappings.ToArray();
            var (imported, profiles) = ProfileStore.Import(dialog.FileName);
            _profiles = profiles;
            _settings = imported;
            _activeProfile = imported.Profile;
            ProfileStore.Save(imported);
            ProfileStore.SaveProfiles(profiles);
            Localization.SetLanguage(imported.Language);
            RebuildProfileItems();
            PopulateSettingsUi(imported);
            ReloadMappings();
            ApplyLanguage();
            StatusText.Text = Localization.Format("Status.SettingsImported", profiles.Count);
            ApplyProfileToDevice(imported, previousMappings);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Localization.T("Status.ErrorPrefix") + ex.Message,
                Localization.T("Dialog.ImportBackup.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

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

    private void UpdateCpiDisplay(bool? devicePresent = null)
    {
        bool present = devicePresent ?? _devicePresent;
        uint? stage = present && _lastCpiStage is 1 or 2 ? _lastCpiStage : null;
        MouseDiagram.SetCpiStage(stage);
        CpiStageText.Text = stage.HasValue
            ? Localization.Format(
                "Link.CpiStageValue",
                stage.Value,
                stage.Value == 1 ? _settings.Cpi1 : _settings.Cpi2)
            : Localization.T("Common.NoData");
    }

    private void UpdateTray(DeviceSnapshot snapshot)
    {
        UpdateCpiDisplay(snapshot.IsDevicePresent);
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

        if (snapshot.IsDevicePresent && _lastCpiStage is 1 or 2)
        {
            var cpi = _lastCpiStage == 1 ? _settings.Cpi1 : _settings.Cpi2;
            text += "\n" + Localization.Format("Tray.CpiLine", _lastCpiStage, cpi);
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
        CreateToast().ShowToast(title, body, percent, charging);
    }

    private void ShowCpiToast(uint stage)
    {
        if (stage is not (1 or 2))
        {
            return;
        }

        var cpi = stage == 1 ? _settings.Cpi1 : _settings.Cpi2;
        CreateToast().ShowCpiToast(
            Localization.T("Toast.CpiTitle"),
            Localization.Format("Toast.CpiBody", stage, cpi));
    }

    private ToastWindow CreateToast()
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
        return _toast;
    }

    private void ApplyCpiStage(uint stage)
    {
        if (stage is not (1 or 2) || stage == _lastCpiStage)
        {
            return;
        }

        if (_lastCpiStage != uint.MaxValue)
        {
            ShowCpiToast(stage);
        }

        _lastCpiStage = stage;
        UpdateCpiDisplay();
    }

    private void PollCpiStage()
    {
        if (_buttonTestWindow != null || _shutdown || _cpiRefreshRunning)
        {
            return;
        }

        _cpiRefreshRunning = true;
        var service = _deviceService;
        System.Threading.Tasks.Task.Run(() =>
        {
            var result = service.ReadCpiLevel();
            Dispatcher.BeginInvoke(() =>
            {
                _cpiRefreshRunning = false;
                if (_shutdown || !result.Ok || result.Level is not (1 or 2))
                {
                    return;
                }

                ApplyCpiStage(result.Level);
            });
        });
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

    private void MainWindow_ContentRendered(object? sender, EventArgs e)
    {
        if (_testWindowPrewarmed)
        {
            return;
        }

        _testWindowPrewarmed = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try
            {
                var warm = new ButtonTestWindow(_mappings)
                {
                    IsPrewarm = true,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -32000,
                    Top = -32000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Opacity = 1
                };
                warm.ContentRendered += (_, _) => warm.Close();
                var warmFallback = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(3)
                };
                warmFallback.Tick += (_, _) =>
                {
                    warmFallback.Stop();
                    if (warm.IsLoaded)
                    {
                        warm.Close();
                    }
                };
                warm.Show();
                warm.UpdateLayout();
                warmFallback.Start();
            }
            catch
            {
            }
        });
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
        CpiStageLabel.Content = Localization.T("Link.CpiStage");
        UpdateCpiDisplay();
        UpdatedLabel.Content = Localization.T("Link.Updated");
        RawExpander.Header = Localization.T("Link.RawTelemetry");

        MappingsTitle.Text = Localization.T("Mappings.Title");
        EditSelectedButton.Content = Localization.T("Mappings.EditSelected");
        ResetButton.Content = Localization.T("Mappings.ResetButton");
        ResetAllButton.Content = Localization.T("Mappings.ResetAll");
        TestButtonsButton.Content = Localization.T("Mappings.TestButtons");

        Cpi1Label.Content = Localization.T("Settings.Cpi1");
        Cpi2Label.Content = Localization.T("Settings.Cpi2");
        PollingLabel.Content = Localization.T("Settings.PollingRate");
        LiftLabel.Content = Localization.T("Settings.LiftOff");
        BrightnessLabel.Content = Localization.T("Settings.Brightness");
        PulsationLabel.Content = Localization.T("Settings.Pulsation");
        LiftHighestItem.Content = Localization.T("Lift.Highest");
        LiftLowItem.Content = Localization.T("Lift.Low");
        LiftMediumItem.Content = Localization.T("Lift.Medium");
        LiftHighItem.Content = Localization.T("Lift.High");
        LiftLowestItem.Content = Localization.T("Lift.Lowest");
        ProfileLabel.Content = Localization.T("Settings.Profile");
        ProfileDefaultItem.Content = Localization.T("Profile.Default");
        ProfileOriginalItem.Content = Localization.T("Profile.OriginalReplica");
        ProfileOriginalItem.ToolTip = Localization.T("Profile.OriginalReplica.Tooltip");
        AddProfileButton.Content = Localization.T("Profile.Add");
        DeleteProfileButton.Content = Localization.T("Profile.Delete");
        ExportProfileButton.Content = Localization.T("Profile.Export");
        ImportProfileButton.Content = Localization.T("Profile.Import");
        AddProfileButton.ToolTip = Localization.T("Profile.Add.Tooltip");
        DeleteProfileButton.ToolTip = Localization.T("Profile.Delete.Tooltip");
        ExportProfileButton.ToolTip = Localization.T("Profile.Export.Tooltip");
        ImportProfileButton.ToolTip = Localization.T("Profile.Import.Tooltip");
        SettingsHintText.Text = Localization.T(IsReplicaActive ? "Settings.ReplicaHint" : "Settings.Hint");

        UpdateLanguageButtons();
        MouseDiagram.ApplyLanguage();
        _buttonTestWindow?.ApplyLanguage();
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

    private void SelectPollingRate(uint hertz)
    {
        for (int index = 0; index < PollingBox.Items.Count; index++)
        {
            if (PollingBox.Items[index] is ComboBoxItem item &&
                uint.TryParse(item.Content?.ToString(), out uint value) &&
                value == hertz)
            {
                PollingBox.SelectedIndex = index;
                return;
            }
        }

        PollingBox.SelectedIndex = 3;
    }

    private static void SelectCpiValue(ComboBox box, uint value)
    {
        var bestIndex = 0;
        var bestDistance = uint.MaxValue;
        for (int index = 0; index < box.Items.Count; index++)
        {
            if (box.Items[index] is ComboBoxItem item &&
                uint.TryParse(item.Content?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint candidate))
            {
                var distance = candidate > value ? candidate - value : value - candidate;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = index;
                }
            }
        }

        box.SelectedIndex = bestIndex;
    }
}
