using WoWWirelessStudio.Services;

namespace WoWWirelessStudio.Models;

public sealed record DeviceSnapshot(
    bool IsDevicePresent,
    uint DeviceId,
    string Connection,
    string Battery,
    string Charging,
    string RfStatus,
    uint RawChargeMode,
    uint RawBatteryStatus,
    uint RawRfMode,
    uint RawRfStatus,
    int? BatteryPercent,
    string? Diagnostic,
    bool IsCharging = false,
    bool StatusAvailable = true,
    string UsbMode = "unknown")
{
    public bool BatteryReported => StatusAvailable && BatteryPercent.HasValue;

    public bool BatteryError =>
        StatusAvailable && (RawChargeMode == 8 || !BatteryPercent.HasValue);

    public string BatteryLevel => BatteryPercent.HasValue
        ? $"{BatteryPercent.Value}%"
        : StatusAvailable && IsDevicePresent
            ? Localization.Format("Battery.Code", RawBatteryStatus)
            : Localization.T("Common.NoData");

    public string BatteryColor => BatteryPercent switch
    {
        null => "Muted",
        <= 10 => "Danger",
        <= 25 => "Warn",
        _ => "Success"
    };

    public string BatterySubtitle
    {
        get
        {
            if (!IsDevicePresent)
            {
                return Localization.T("Battery.Sub.NoMouse");
            }

            if (!StatusAvailable)
            {
                return Localization.T("Battery.WaitingTelemetry");
            }

            if (RawChargeMode == 8)
            {
                return Localization.T("Battery.Sub.ChargerError");
            }

            if (!BatteryPercent.HasValue)
            {
                return Localization.T("Battery.Sub.UnsupportedCode");
            }

            if (IsCharging)
            {
                return Localization.T("Charging.Charging");
            }

            return BatteryPercent.Value == 0
                ? Localization.T("Battery.Sub.Empty")
                : Localization.T("Battery.Sub.OnBattery");
        }
    }

    public string RawSummary =>
        $"chargingMode={RawChargeMode} batteryStatus={RawBatteryStatus} RFMode={RawRfMode} RFStatus={RawRfStatus}";

    public string RawDetail =>
        $"chargingMode={RawChargeMode}{Environment.NewLine}" +
        $"batteryStatus={RawBatteryStatus}{Environment.NewLine}" +
        $"RFMode={RawRfMode}{Environment.NewLine}" +
        $"RFStatus={RawRfStatus}{Environment.NewLine}" +
        $"USB={UsbMode}";
}

public sealed record MouseSettings(
    uint Cpi1,
    uint Cpi2,
    uint PollingRate,
    uint LiftOffDistance,
    uint LightIntensity,
    uint LightPulsation,
    uint Red,
    uint Green,
    uint Blue,
    bool InGameMode,
    string Profile = "Default",
    string TrayDisplay = "Battery + charging",
    string BatteryAlert = "20%",
    bool ChargingToast = true,
    bool FullToast = true,
    int SchemaVersion = 5,
    SavedMapping[]? Mappings = null,
    string Language = "en")
{
    public static MouseSettings Default { get; } = new(
        Cpi1: 1600,
        Cpi2: 3200,
        PollingRate: 1000,
        LiftOffDistance: 3,
        LightIntensity: 4,
        LightPulsation: 1,
        Red: 0,
        Green: 178,
        Blue: 255,
        InGameMode: false,
        Profile: "Default",
        TrayDisplay: "Battery + charging",
        BatteryAlert: "20%",
        ChargingToast: true,
        FullToast: true);

    public static MouseSettings OriginalReplica { get; } = Default with
    {
        Profile = "Original replica",
        Mappings = null
    };
}

public sealed record SavedMapping(
    int Index,
    uint TargetUsagePage,
    uint TargetUsageId,
    uint[]? KeySequence = null);

public sealed record SettingsBackup(
    int SchemaVersion,
    MouseSettings Settings,
    Dictionary<string, MouseSettings> Profiles);

public sealed record ButtonMapping(
    int Index,
    string Name,
    uint TargetUsagePage,
    uint TargetUsageId,
    bool TargetIsPress,
    uint[]? KeySequence = null)
{
    public bool IsDisabled => TargetUsagePage == 0 && TargetUsageId == 0;

    public bool IsKeySequence => !IsDisabled && KeySequence is { Length: > 1 };

    public string DisplayName => Localization.DescribeButtonName(Name);

    public string Target => Localization.DescribeMapping(this);
}
