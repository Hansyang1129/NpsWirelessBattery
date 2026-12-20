using System.Globalization;
using NotchPeninsula.Plugins;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 插件入口：无线设备电量。
/// 数据来自三个只读 Win32 通道（Windows 蓝牙属性 / HID 电池报告 / XInput），
/// 不启动外部 exe、不安装后台服务、不向设备写任何配置。
/// </summary>
public sealed class BatteryPlugin : INotchPlugin, IDisposable
{
    private readonly BatterySource _source = new();
    private readonly Dictionary<string, int> _alerted = new(StringComparer.Ordinal);

    private IPluginHost? _host;
    private IDisposable? _timer;
    private BatteryWidget? _widget;
    private BatterySnapshot _snapshot = BatterySnapshot.Empty;
    private string _layoutKey = "";

    private bool _enabled = true;
    private int _cellIndex = BatteryKeys.DefaultCellIndex;
    private int _intervalIndex = BatteryKeys.DefaultIntervalIndex;
    private int _alertIndex = BatteryKeys.DefaultAlertIndex;
    private bool _verbose;
    private bool _startupReminder;
    private bool _demo;
    private bool _betop = true;

    internal const string WidgetIdValue = "nansai.wirelessbattery.widget";

    public string Id => "nansai.nps.wirelessbattery";
    public string DisplayName => "无线设备电量";
    public string Version => "1.0.1";
    /// <summary>1.6.0 的 INotchPlugin 没有 Author 成员，宿主按名字匹配 public 属性。</summary>
    public string Author => "HansTCO&DS";

    internal IPluginHost? Host => _host;
    internal BatterySnapshot Snapshot => Volatile.Read(ref _snapshot);
    internal bool Visible => _enabled && Snapshot.Devices.Length > 0;
    internal int MaxCells => BatteryKeys.CellTable[Math.Clamp(_cellIndex, 0, BatteryKeys.CellTable.Length - 1)];
    internal int IntervalMs => BatteryKeys.IntervalTable[Math.Clamp(_intervalIndex, 0, BatteryKeys.IntervalTable.Length - 1)] * 1000;

    public void Initialize(IPluginHost host)
    {
        _host = host;
        LoadSettings();

        _widget = new BatteryWidget(this);
        host.RegisterWidget(_widget);
        try { host.RegisterSettingsPage(new BatterySettingsPage(this)); }
        catch (Exception ex) { Diag("RegisterSettingsPage: " + ex.GetType().Name); }
        try { host.SettingsChanged += OnSettingsChanged; } catch { }

        ApplyTimer();
        Tick();
        if (_startupReminder)
        {
            try
            {
                host.PostReminder(new ReminderData
                {
                    Title = "无线设备电量已加载",
                    Body = Snapshot.Status + " · 右键组件或在「插件设置中心」里设置",
                });
            }
            catch { }
        }
        Diag("initialized: " + Snapshot.Status);
    }

    private void OnSettingsChanged()
    {
        try { LoadSettings(); ApplyTimer(); Tick(); }
        catch (Exception ex) { Diag("SettingsChanged: " + ex.GetType().Name); }
    }

    private void LoadSettings()
    {
        var h = _host;
        if (h is null) return;
        _enabled = ReadBool(h.GetSetting(BatteryKeys.Enabled, "1"));
        _cellIndex = Choice(h.GetSetting(BatteryKeys.MaxCells, "2"), BatteryKeys.CellTable.Length, BatteryKeys.DefaultCellIndex);
        _intervalIndex = Choice(h.GetSetting(BatteryKeys.Interval, "1"), BatteryKeys.IntervalTable.Length, BatteryKeys.DefaultIntervalIndex);
        _alertIndex = Choice(h.GetSetting(BatteryKeys.AlertPercent, "3"), BatteryKeys.AlertTable.Length, BatteryKeys.DefaultAlertIndex);
        _verbose = ReadBool(h.GetSetting(BatteryKeys.Verbose, "0"));
        _startupReminder = ReadBool(h.GetSetting(BatteryKeys.StartupReminder, "0"));
        _demo = ReadBool(h.GetSetting(BatteryKeys.DemoMode, "0"));
        _betop = ReadBool(h.GetSetting(BatteryKeys.BetopEnabled, "1"));
    }

    private void ApplyTimer()
    {
        var host = _host;
        if (host is null) return;
        _timer?.Dispose();
        _timer = null;
        try { _timer = host.ScheduleRefresh(TimeSpan.FromMilliseconds(IntervalMs), Tick); }
        catch
        {
            try { _timer = host.ScheduleRefresh(TimeSpan.FromSeconds(60), Tick); } catch { }
        }
    }

    private void Tick()
    {
        try
        {
            var snap = _source.Poll(_demo, _betop);
            Volatile.Write(ref _snapshot, snap);
            if (_enabled) CheckAlerts(snap);

            string key = _cellIndex + "#" + string.Join('|', snap.Devices.Take(MaxCells).Select(d => d.Key + d.AmountText));
            if (!string.Equals(key, _layoutKey, StringComparison.Ordinal))
            {
                _layoutKey = key;
                HostBridge.RequestLayout(_host);
            }
        }
        catch (Exception ex) { Diag("Tick: " + ex.GetType().Name + " " + ex.Message); }
    }

    /// <summary>低电量提醒：同一档位只报一次；充电或回升超过 10 个百分点后重新武装。</summary>
    private void CheckAlerts(BatterySnapshot snap)
    {
        int threshold = BatteryKeys.AlertTable[Math.Clamp(_alertIndex, 0, BatteryKeys.AlertTable.Length - 1)];
        if (_demo || threshold <= 0 || _host is null) return;

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in snap.Devices)
        {
            present.Add(d.Key);
            if (!d.Connected || d.Charging || d.Asleep || d.Percent < 0)
            {
                if (d.Charging || d.Percent >= threshold + 10) _alerted.Remove(d.Key);
                continue;
            }
            if (d.Percent > threshold)
            {
                if (d.Percent >= threshold + 10) _alerted.Remove(d.Key);
                continue;
            }
            int tier = d.Percent <= 5 ? 5 : d.Percent <= 15 ? 15 : threshold;
            if (_alerted.TryGetValue(d.Key, out int prev) && prev == tier) continue;
            _alerted[d.Key] = tier;
            try
            {
                _host.PostReminder(new ReminderData
                {
                    Title = d.Name + " 电量低",
                    Body = $"当前 {d.Percent}% · {d.Via} · {d.Source}。建议尽快充电。",
                });
            }
            catch { }
            Diag($"alert {d.Key} {d.Percent}%");
        }
        foreach (string k in _alerted.Keys.Where(k => !present.Contains(k)).ToArray()) _alerted.Remove(k);
    }

    internal void Diag(string message)
    {
        if (!_verbose) return;
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NotchPeninsula");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "wireless-battery.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + message + "\n");
        }
        catch { }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        if (_host is not null)
        {
            try { _host.SettingsChanged -= OnSettingsChanged; } catch { }
        }
        _host = null;
    }

    private static bool ReadBool(string? s)
        => s != "0" && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);

    private static int Choice(string? s, int count, int fallback)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < count
            ? i : fallback;
}
