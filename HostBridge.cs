using System.Reflection;
using NotchPeninsula.Plugins;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 让宿主重新测量本插件组件宽度。1.7.0+ 走公开接口；1.6.0（实机基线）反射自增
/// ScopedPluginHost._host._widgetsVersion。拿不到就静默降级，功能不受影响。
/// </summary>
internal static class HostBridge
{
    private static readonly object Gate = new();
    private static readonly Lazy<MethodInfo?> Invalidate = new(() =>
    {
        try { return typeof(IPluginHost).GetMethod("InvalidateWidgetLayout", Type.EmptyTypes); }
        catch { return null; }
    });

    private static FieldInfo? _innerField;
    private static Type? _innerType;
    private static FieldInfo? _versionField;

    internal static void RequestLayout(IPluginHost? host)
    {
        if (host is null) return;
        var method = Invalidate.Value;
        if (method is not null)
        {
            try { method.Invoke(host, null); return; } catch { /* 落到老路径 */ }
        }
        try
        {
            if (_innerField is null || _innerField.DeclaringType != host.GetType())
            {
                _innerField = host.GetType().GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic);
                _innerType = null;
                _versionField = null;
            }
            object? inner = _innerField?.GetValue(host);
            if (inner is null) return;
            if (_versionField is null || _innerType != inner.GetType())
            {
                _innerType = inner.GetType();
                _versionField = _innerType.GetField("_widgetsVersion", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (_versionField is null) return;
            lock (Gate)
            {
                int current = _versionField.GetValue(inner) is int i ? i : 0;
                _versionField.SetValue(inner, current + 1);
            }
        }
        catch { /* 宿主结构变了就静默降级 */ }
    }
}
