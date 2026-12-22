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
    private readonly object _gate = new();
    private Action? _settingsChanged;
    private long _session, _timerVersion;
    private int _scheduledMs;
    private bool _polling;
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
    public string Version => "1.1.4";
    /// <summary>1.6.0 的 INotchPlugin 没有 Author 成员，宿主按名字匹配 public 属性。</summary>
    public string Author => "HansTCO&DS";

    internal IPluginHost? Host => _host;
    internal BatterySnapshot Snapshot => Volatile.Read(ref _snapshot);
    internal bool Visible => _enabled && Snapshot.Devices.Length > 0;
    internal int MaxCells => BatteryKeys.CellTable[Math.Clamp(_cellIndex, 0, BatteryKeys.CellTable.Length - 1)];
    internal int IntervalMs => BatteryKeys.IntervalTable[Math.Clamp(_intervalIndex, 0, BatteryKeys.IntervalTable.Length - 1)] * 1000;

    public void Initialize(IPluginHost host)
    {
        lock (_gate)
        {
            if (_host is not null) return;
            _source.Stopping = false;
            _host = host;
            try
            {
                LoadSettings();
                _widget = new BatteryWidget(this);
                host.RegisterWidget(_widget);
                try { host.RegisterSettingsPage(new BatterySettingsPage(this)); }
                catch (Exception ex) { Diag("RegisterSettingsPage: " + ex.GetType().Name); }
                long session = ++_session;
                _settingsChanged = () => OnSettingsChanged(session);
                try { host.SettingsChanged += _settingsChanged; } catch { }

                ApplyTimer();
                Tick(_timerVersion);
                if (_startupReminder && !_source.Stopping)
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
            catch { Dispose(); throw; }
        }
    }

    private void OnSettingsChanged(long session)
    {
        lock (_gate)
        {
            if (session != _session || _source.Stopping) return;
            try { LoadSettings(); ApplyTimer(); Tick(_timerVersion); }
            catch (Exception ex) { Diag("SettingsChanged: " + ex.GetType().Name); }
        }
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
        if (host is null || _source.Stopping || (_timer != null && _scheduledMs == IntervalMs)) return;
        long version = ++_timerVersion;
        try { _timer?.Dispose(); } catch { }
        _timer = null;
        _scheduledMs = IntervalMs;
        Action refresh = () => Tick(version);
        try { _timer = host.ScheduleRefresh(TimeSpan.FromMilliseconds(_scheduledMs), refresh); }
        catch
        {
            _scheduledMs = 60000;
            try { _timer = host.ScheduleRefresh(TimeSpan.FromSeconds(60), refresh); } catch { }
        }
    }

    private void Tick(long version)
    {
        // 定时器不排队；已被替换的回调即使迟到，也不能操作下一次加载的实例状态。
        if (!Monitor.TryEnter(_gate)) return;
        try
        {
            if (_polling || _source.Stopping || _host is null || version != _timerVersion) return;
            _polling = true;
            try { Refresh(); }
            finally { _polling = false; }
        }
        finally { Monitor.Exit(_gate); }
    }

    private void Refresh()
    {
        try
        {
            var snap = _source.Poll(_demo, _betop);
            if (_source.Stopping) return;
            Volatile.Write(ref _snapshot, snap);
            if (_enabled) CheckAlerts(snap);

            // 同一电量下，充电闪电或缓存标记的变化也会改变组件宽度。
            string key = _cellIndex + "#" + string.Join('|', snap.Devices.Take(MaxCells)
                .Select(d => d.Key + d.AmountText + (d.Charging ? "+" : d.Asleep ? "~" : "")));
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
        _source.Stopping = true;
        lock (_gate)
        {
            _source.Stopping = true;
            ++_timerVersion;
            var timer = _timer;
            var host = _host;
            var changed = _settingsChanged;
            _timer = null;
            _host = null;
            _settingsChanged = null;
            _widget = null;
            _layoutKey = "";
            _alerted.Clear();
            try { timer?.Dispose(); } catch { }
            if (host != null && changed != null)
                try { host.SettingsChanged -= changed; } catch { }
        }
    }

    private static bool ReadBool(string? s)
        => s != "0" && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);

    private static int Choice(string? s, int count, int fallback)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < count
            ? i : fallback;
}
