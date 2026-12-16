using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class KeyMappingDialog : Window
{
    private readonly ButtonMapping _mapping;
    private bool _initializing = true;
    private bool _recordingShortcut;
    private uint[]? _recordedSequence;

    public uint TargetUsagePage { get; private set; }
    public uint TargetUsageId { get; private set; }
    public bool IsDisabled { get; private set; }
    public uint[]? KeySequence { get; private set; }

    public KeyMappingDialog(ButtonMapping mapping)
    {
        InitializeComponent();
        _mapping = mapping;

        ApplyLocalizedText();
        PopulateOptions();
        SelectInitialAction(mapping);
        if (mapping.KeySequence is { Length: > 1 })
        {
            _recordedSequence = mapping.KeySequence;
        }

        _initializing = false;
        UpdatePanels();
        UpdateShortcutStatus();
        UpdatePreview();
        PreviewKeyDown += KeyMappingDialog_PreviewKeyDown;
        Closing += KeyMappingDialog_Closing;
    }

    private void ApplyLocalizedText()
    {
        Title = Localization.T("MappingDialog.Title");
        KickerText.Text = Localization.T("MappingDialog.Kicker");
        HeadingText.Text = Localization.DescribeButtonName(_mapping.Name);
        CurrentText.Text = Localization.Format(
            "MappingDialog.ButtonLabel", _mapping.Index) + " · " + Localization.Format(
            "MappingDialog.CurrentFormat", Localization.DescribeMapping(_mapping));
        TypeLabel.Content = Localization.T("MappingDialog.TypeLabel");
        MouseActionLabel.Content = Localization.T("MappingDialog.MouseActionLabel");
        KeyLabel.Content = Localization.T("MappingDialog.KeyLabel");
        ShortcutLabel.Text = Localization.T("MappingDialog.ShortcutLabel");
        RecordShortcutButton.Content = Localization.T("MappingDialog.RecordShortcut");
        ClearShortcutButton.Content = Localization.T("MappingDialog.ShortcutCleared");
        ShortcutHintText.Text = Localization.T("MappingDialog.ShortcutHint");
        CustomKeyUsageLabel.Content = Localization.T("MappingDialog.CustomKeyUsageLabel");
        DisabledHintText.Text = Localization.T("MappingDialog.DisabledHint");
        CustomPageLabel.Content = Localization.T("MappingDialog.CustomPageLabel");
        CustomUsageLabel.Content = Localization.T("MappingDialog.CustomUsageLabel");
        PreviewLabel.Text = Localization.T("MappingDialog.PreviewLabel");
        CancelButton.Content = Localization.T("Common.Cancel");
        SaveButton.Content = Localization.T("Common.Save");
    }

    private void PopulateOptions()
    {
        ActionTypeBox.Items.Add(new ComboBoxItem
        {
            Content = Localization.T("MappingDialog.Type.Mouse"), Tag = "mouse"
        });
        ActionTypeBox.Items.Add(new ComboBoxItem
        {
            Content = Localization.T("MappingDialog.Type.Keyboard"), Tag = "keyboard"
        });
        ActionTypeBox.Items.Add(new ComboBoxItem
        {
            Content = Localization.T("MappingDialog.Type.Disabled"), Tag = "disabled"
        });
        ActionTypeBox.Items.Add(new ComboBoxItem
        {
            Content = Localization.T("MappingDialog.Type.Custom"), Tag = "custom"
        });

        for (uint usage = 1; usage <= 5; usage++)
        {
            MouseActionBox.Items.Add(new ComboBoxItem
            {
                Content = Localization.DescribeMouseAction(usage), Tag = usage
            });
        }

        foreach (var option in HidKeyCatalog.CommonKeys)
        {
            KeyBox.Items.Add(new ComboBoxItem
            {
                Content = $"{option.Name} ({option.Usage})", Tag = option.Usage
            });
        }

        KeyBox.Items.Add(new ComboBoxItem
        {
            Content = Localization.T("MappingDialog.KeyCustomOption"), Tag = "custom"
        });

        if (ActionTypeBox.SelectedIndex < 0)
        {
            ActionTypeBox.SelectedIndex = 0;
        }
    }

    private void SelectInitialAction(ButtonMapping mapping)
    {
        if (mapping.IsDisabled)
        {
            SelectByTag(ActionTypeBox, "disabled");
            return;
        }

        if (mapping.TargetUsagePage == 1 && mapping.TargetUsageId is >= 1 and <= 5)
        {
            SelectByTag(ActionTypeBox, "mouse");
            SelectByTag(MouseActionBox, mapping.TargetUsageId);
            return;
        }

        if (mapping.TargetUsagePage == 7)
        {
            if (mapping.KeySequence is { Length: > 1 })
            {
                SelectByTag(ActionTypeBox, "keyboard");
                SelectByTag(KeyBox, mapping.KeySequence[^1]);
                return;
            }

            SelectByTag(ActionTypeBox, "keyboard");
            if (!SelectByTag(KeyBox, mapping.TargetUsageId))
            {
                SelectByTag(KeyBox, "custom");
                CustomKeyUsageBox.Text = mapping.TargetUsageId.ToString(CultureInfo.InvariantCulture);
            }
            return;
        }

        SelectByTag(ActionTypeBox, "custom");
        CustomPageBox.Text = mapping.TargetUsagePage.ToString(CultureInfo.InvariantCulture);
        CustomUsageBox.Text = mapping.TargetUsageId.ToString(CultureInfo.InvariantCulture);
    }

    private static bool SelectByTag(ComboBox box, object tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, tag))
            {
                box.SelectedItem = item;
                return true;
            }
        }

        return false;
    }

    private string SelectedTag(ComboBox box) =>
        (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

    private void ActionTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        if (SelectedTag(ActionTypeBox) != "keyboard")
        {
            _recordedSequence = null;
            _recordingShortcut = false;
        }

        UpdatePanels();
        UpdatePreview();
    }

    private void Option_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing)
        {
            UpdatePreview();
        }
    }

    private void KeyBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        _recordedSequence = null;
        _recordingShortcut = false;
        UpdateShortcutStatus();
        UpdateCustomKeyVisibility();
        UpdatePreview();
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initializing)
        {
            UpdatePreview();
        }
    }

    private void UpdatePanels()
    {
        var type = SelectedTag(ActionTypeBox);
        MousePanel.Visibility = type == "mouse" ? Visibility.Visible : Visibility.Collapsed;
        KeyboardPanel.Visibility = type == "keyboard" ? Visibility.Visible : Visibility.Collapsed;
        DisabledPanel.Visibility = type == "disabled" ? Visibility.Visible : Visibility.Collapsed;
        CustomPanel.Visibility = type == "custom" ? Visibility.Visible : Visibility.Collapsed;

        if (type == "keyboard")
        {
            UpdateCustomKeyVisibility();
        }

        if (type != "keyboard")
        {
            _recordingShortcut = false;
        }
        UpdateShortcutStatus();
    }

    private void UpdateCustomKeyVisibility()
    {
        var custom = SelectedTag(KeyBox) == "custom";
        CustomKeyPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePreview()
    {
        if (_initializing)
        {
            return;
        }

        if (TryBuildTarget(out var page, out var usage, out var disabled, out var error))
        {
            ErrorText.Visibility = Visibility.Collapsed;
            PreviewText.Text = Localization.DescribeTarget(
                page, usage, disabled, SelectedTag(ActionTypeBox) == "keyboard" ? _recordedSequence : null);
            SaveButton.IsEnabled = true;
        }
        else
        {
            PreviewText.Text = Localization.T("MappingDialog.PreviewInvalid");
            ErrorText.Text = error ?? string.Empty;
            ErrorText.Visibility = string.IsNullOrWhiteSpace(error)
                ? Visibility.Collapsed
                : Visibility.Visible;
            SaveButton.IsEnabled = false;
        }
    }

    private bool TryBuildTarget(
        out uint page,
        out uint usage,
        out bool disabled,
        out string? error)
    {
        page = 0;
        usage = 0;
        disabled = false;
        error = null;

        switch (SelectedTag(ActionTypeBox))
        {
            case "mouse":
                if (MouseActionBox.SelectedItem is not ComboBoxItem mouseItem ||
                    mouseItem.Tag is not uint mouseUsage)
                {
                    return false;
                }

                page = 1;
                usage = mouseUsage;
                return true;

            case "keyboard":
                if (_recordedSequence is { Length: > 1 })
                {
                    page = 7;
                    usage = _recordedSequence[^1];
                    return true;
                }

                page = 7;
                if (SelectedTag(KeyBox) == "custom")
                {
                    if (!TryParseHid(CustomKeyUsageBox.Text, out usage) || usage > 0xFFFF)
                    {
                        error = Localization.T("MappingDialog.ErrorUsage");
                        return false;
                    }

                    return true;
                }

                if (KeyBox.SelectedItem is ComboBoxItem keyItem &&
                    keyItem.Tag is uint keyUsage)
                {
                    usage = keyUsage;
                    return true;
                }

                error = Localization.T("MappingDialog.ErrorUsage");
                return false;

            case "disabled":
                disabled = true;
                return true;

            case "custom":
                if (!TryParseHid(CustomPageBox.Text, out page) || page is 0 or > 0xFFFF)
                {
                    error = Localization.T("MappingDialog.ErrorPage");
                    return false;
                }

                if (!TryParseHid(CustomUsageBox.Text, out usage) || usage > 0xFFFF)
                {
                    error = Localization.T("MappingDialog.ErrorUsage");
                    return false;
                }

                return true;

            default:
                return false;
        }
    }

    private static bool TryParseHid(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(
                trimmed[2..],
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out value);
        }

        return uint.TryParse(
            trimmed,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildTarget(out var page, out var usage, out var disabled, out _))
        {
            UpdatePreview();
            return;
        }

        TargetUsagePage = page;
        TargetUsageId = usage;
        IsDisabled = disabled;
        KeySequence = !disabled &&
                      SelectedTag(ActionTypeBox) == "keyboard" &&
                      _recordedSequence is { Length: > 1 }
            ? _recordedSequence
            : null;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void RecordShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTag(ActionTypeBox) != "keyboard")
        {
            SelectByTag(ActionTypeBox, "keyboard");
            UpdatePanels();
        }

        KeyBox.SelectedIndex = -1;
        _recordingShortcut = true;
        _recordedSequence = null;
        UpdateShortcutStatus();
        Keyboard.Focus(this);
        UpdatePreview();
    }

    private void ClearShortcut_Click(object sender, RoutedEventArgs e)
    {
        _recordingShortcut = false;
        _recordedSequence = null;
        UpdateShortcutStatus();
        UpdatePreview();
    }

    private void KeyMappingDialog_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recordingShortcut)
        {
            return;
        }

        e.Handled = true;

        if (e.Key == Key.Escape)
        {
            _recordingShortcut = false;
            UpdateShortcutStatus();
            UpdatePreview();
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HidKeyCatalog.IsModifierKey(key))
        {
            UpdateShortcutStatus();
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (!HidKeyCatalog.TryBuildSequence(key, modifiers, out var sequence))
        {
            ShortcutStatusText.Text = Localization.T("MappingDialog.ShortcutNotSupported");
            ShortcutStatusText.Foreground = (Brush)FindResource("WarnBrush");
            return;
        }

        _recordedSequence = sequence;
        _recordingShortcut = false;
        UpdateShortcutStatus();
        UpdatePreview();
    }

    private void UpdateShortcutStatus()
    {
        if (_recordingShortcut)
        {
            ShortcutStatusText.Text = Localization.T("MappingDialog.Recording");
            ShortcutStatusText.Foreground = (Brush)FindResource("AccentBrush");
            RecordShortcutButton.Content = Localization.T("MappingDialog.Recording");
            ClearShortcutButton.Visibility = Visibility.Collapsed;
            return;
        }

        RecordShortcutButton.Content = Localization.T("MappingDialog.RecordShortcut");
        if (_recordedSequence is { Length: > 1 })
        {
            ShortcutStatusText.Text = Localization.Format(
                "MappingDialog.ShortcutUsing", Localization.DescribeKeySequence(_recordedSequence));
            ShortcutStatusText.Foreground = (Brush)FindResource("AccentBrush");
            ClearShortcutButton.Visibility = Visibility.Visible;
            return;
        }

        ShortcutStatusText.Text = Localization.T("MappingDialog.ShortcutUsingNone");
        ShortcutStatusText.Foreground = (Brush)FindResource("TextBrush");
        ClearShortcutButton.Visibility = Visibility.Collapsed;
    }

    private void KeyMappingDialog_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _recordingShortcut = false;
    }
}
