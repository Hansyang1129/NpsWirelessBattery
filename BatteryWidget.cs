using NotchPeninsula;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 岛上小条：每台设备一格「图标 + 百分比」。低电量红字，充电加「充」。
/// 1.6.0 宿主按组件注册版本缓存宽度，所以每格宽度写死 62px，格数由插件快照决定，
/// 变化时在 Tick 里主动请求宿主重测（见 HostBridge）。
/// </summary>
internal sealed class BatteryWidget : IWidget
{
    private const float CellWidth = 62f;
    private const float TextSize = 12.5f;

    private readonly BatteryPlugin _plugin;
    private readonly BatteryDetailPage _detail;

    public BatteryWidget(BatteryPlugin plugin)
    {
        _plugin = plugin;
        _detail = new BatteryDetailPage(plugin);
    }

    public string Id => BatteryPlugin.WidgetIdValue;
    public string DisplayName => "无线设备电量";
    public IDetailPage? DetailPage => _detail;

    private int CellCount => Math.Min(_plugin.MaxCells, _plugin.Snapshot.Devices.Length);

    public float MeasureWidth(float availableHeight) => _plugin.Visible ? CellCount * CellWidth : 0f;

    public void Draw(SKCanvas canvas, SKRect rect, WidgetFrame frame)
    {
        if (!_plugin.Visible) return;
        byte alpha = frame.Alpha;
        var snap = _plugin.Snapshot;
        float cy = rect.MidY + frame.TextOffsetY;

        using var bg = new SKPaint
        {
            IsAntialias = true,
            Color = frame.Theme.TextColor.WithAlpha((byte)(alpha / 10)),
        };
        using var icon = new SKPaint
        {
            IsAntialias = true,
            Typeface = FontConfig.Normal, // 借宿主字体；不设中文会画成方框，借用后勿 Dispose
            TextSize = TextSize - 1f,
            Color = frame.Theme.SubTextColor.WithAlpha(alpha),
        };
        using var text = new SKPaint
        {
            IsAntialias = true,
            Typeface = FontConfig.Normal,
            TextSize = TextSize,
            Color = frame.Theme.TextColor.WithAlpha(alpha),
        };

        int n = Math.Min(CellCount, snap.Devices.Length);
        for (int i = 0; i < n; i++)
        {
            var d = snap.Devices[i];
            float x = rect.Left + i * CellWidth;
            canvas.DrawRoundRect(new SKRect(x + 1f, cy - 10f, x + CellWidth - 3f, cy + 10f), 4f, 4f, bg);
            if (d.Kind == BatteryKind.Speaker)
                SpeakerIcon.Draw(canvas, x + 2f, cy, 18f, icon.Color);
            else
                canvas.DrawText(d.IconText, x + 5f, cy + 4f, icon);

            bool low = !d.Charging && !d.Asleep && d.Percent >= 0 && d.Percent <= 20;
            text.Color = low ? new SKColor(235, 83, 76).WithAlpha(alpha) : frame.Theme.TextColor.WithAlpha(alpha);
            string label = d.AmountText + (d.Charging ? "充" : d.Asleep ? "睡" : "");
            canvas.DrawText(label, x + 21f, cy + 4.5f, text);
        }
    }

    public WidgetHit HitTest(float x, float y, SKRect rect)
        => _plugin.Visible && x >= 0 && x <= rect.Width && y >= 0 && y <= rect.Height
            ? new WidgetHit("open")
            : WidgetHit.None;

    public void OnLeftClick(string? action, float x, float y)
    {
        if (action == "open") _plugin.Host?.OpenDetailPage(Id);
    }

    public void OnRightClick() => _plugin.Host?.OpenDetailPage(Id);
    public void OnActivate(IPluginHost host) { }
    public void OnDeactivate() { }
}
