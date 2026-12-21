namespace Nansai.Nps.WirelessBattery;

internal enum BatteryKind { Other, Mouse, Headset, Keyboard, Gamepad, Phone, Speaker }

/// <summary>一次采样的设备读数。Percent = -1 表示没读到数值（只显示文字档位）。</summary>
internal sealed class BatteryDevice
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string Via { get; init; } = "";
    public BatteryKind Kind { get; init; }
    public int Percent { get; init; } = -1;
    public string LevelText { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool Charging { get; init; }
    public bool Full { get; init; }
    public bool Asleep { get; init; }
    public bool Connected { get; init; } = true;
    public int MilliVolts { get; init; }
    public string Source { get; init; } = "";

    public string AmountText => Percent >= 0
        ? Percent + "%"
        : string.IsNullOrEmpty(LevelText) ? "—" : LevelText;
}

internal sealed class BatterySnapshot
{
    public static readonly BatterySnapshot Empty = new();

    public BatteryDevice[] Devices { get; init; } = Array.Empty<BatteryDevice>();
    public string Status { get; init; } = "未采样";
    public string Detail { get; init; } = "";
    public long UpdatedMs { get; init; }
    public int Scanned { get; init; }
}
