using NotchPeninsula.Plugins;

namespace Nansai.Nps.WirelessBattery;

/// <summary>设置键。宿主按 pluginId 分作用域存字符串。</summary>
internal static class BatteryKeys
{
    public const string Enabled = "enabled";
    public const string MaxCells = "maxCells";           // 选项索引：0=1 台 / 1=2 / 2=3 / 3=4 / 4=6
    public const string Interval = "interval";           // 选项索引：0=30s / 1=60s / 2=120s / 3=300s
    public const string AlertPercent = "alertPercent";   // 选项索引：0=关 / 1=10% / 2=15% / 3=20% / 4=30%
    public const string Verbose = "verbose";
    public const string StartupReminder = "startupReminder";
    public const string DemoMode = "demoMode";   // 只看 UI 效果，不参与真实数据 / 不弹提醒
    public const string BetopEnabled = "betopEnabled"; // 北通 2.4G 只读状态查询，默认开

    public static readonly int[] CellTable = { 1, 2, 3, 4, 6 };
    public static readonly int[] IntervalTable = { 30, 60, 120, 300 };
    public static readonly int[] AlertTable = { 0, 10, 15, 20, 30 };

    public const int DefaultCellIndex = 2;
    public const int DefaultIntervalIndex = 1;
    public const int DefaultAlertIndex = 3;
}

/// <summary>设置中心跨 ALC 按属性名识别形态；本插件自己派生 record，不引用设置中心 dll。</summary>
public sealed record BatteryToggle : SettingControl
{
    public bool DefaultValue { get; }
    public string Description { get; }
    public string Section { get; }
    public BatteryToggle(string key, string label, bool value, string section, string description)
        : base(key, label) { DefaultValue = value; Section = section; Description = description; }
}

public sealed record BatteryChoice : SettingControl
{
    public string[] Options { get; }
    public int DefaultIndex { get; }
    public string Description { get; }
    public string Section { get; }
    public BatteryChoice(string key, string label, string[] options, int def, string section, string description)
        : base(key, label)
    { Options = options; DefaultIndex = def; Section = section; Description = description; }
}
