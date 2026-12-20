using NotchPeninsula.Plugins;

namespace Nansai.Nps.WirelessBattery;

internal sealed class BatterySettingsPage : ISettingsPage
{
    private readonly BatteryPlugin _plugin;
    public BatterySettingsPage(BatteryPlugin plugin) => _plugin = plugin;

    public string Title => "无线设备电量";

    private static readonly string[] CellOptions = { "1 台", "2 台", "3 台", "4 台", "6 台" };
    private static readonly string[] IntervalOptions = { "30 秒", "60 秒", "120 秒", "300 秒" };
    private static readonly string[] AlertOptions = { "关闭", "10%", "15%", "20%", "30%" };

    public IReadOnlyList<SettingControl> Controls => new SettingControl[]
    {
        new BatteryToggle(BatteryKeys.Enabled, "启用", true, "基本",
            "关掉后岛上整块不占宽度；采集定时器仍运行，详情页还能看读数。"),

        new BatteryChoice(BatteryKeys.MaxCells, "岛内最多显示", CellOptions, BatteryKeys.DefaultCellIndex, "基本",
            "岛上每台设备一格（图标 + 百分比）。默认 3 台，开太多会撑宽灵动岛；完整列表始终在详情页。"),

        new BatteryChoice(BatteryKeys.Interval, "刷新间隔", IntervalOptions, BatteryKeys.DefaultIntervalIndex, "基本",
            "默认 60 秒。只读查询，开销很低；设备插拔 / 唤醒时 Windows 自己会更新电量。"),

        new BatteryChoice(BatteryKeys.AlertPercent, "低电量提醒", AlertOptions, BatteryKeys.DefaultAlertIndex, "提醒",
            "默认 20%。只在设备连接、清醒、非充电时提醒，每档只弹一次；充满或回升 10 个百分点后重新武装。"),

        new BatteryToggle(BatteryKeys.BetopEnabled, "北通 2.4G 手柄", true, "设备协议",
            "VID 20BC 的 FF80 厂商接口（实测 BTP-PG01A / 5162）。发官方只读状态查询 02 15，不写配置；手柄休眠时读不到属正常。"),

        new BatteryToggle(BatteryKeys.DemoMode, "演示模式", false, "高级",
            "用 4 台假设备预览岛上排版和详情页。默认关；演示数据不会触发低电量提醒。"),

        new BatteryToggle(BatteryKeys.StartupReminder, "启动通知", false, "高级",
            "加载 / 重载插件时弹一条提醒。默认关，改动下次加载生效。"),

        new BatteryToggle(BatteryKeys.Verbose, "写诊断日志", false, "高级",
            "写 %LOCALAPPDATA%\\NotchPeninsula\\wireless-battery.log（默认关）。排障用，平时不用开。"),
    };
}
