using System.Runtime.InteropServices;
using System.Text;

namespace Nansai.Nps.WirelessBattery;

/// <summary>SetupAPI 设备属性读取的小封装；全部只读，不写注册表、不向设备发控制命令。</summary>
internal static class DevProp
{
    internal static bool Byte(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key, out byte value)
    {
        value = 0;
        IntPtr buf = Marshal.AllocHGlobal(8);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 8, out uint need, 0)
                || need < 1 || (type & 0x00000FFF) != Native.DEVPROP_TYPE_BYTE) return false;
            value = Marshal.ReadByte(buf);
            return value <= 100;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    internal static bool Bool(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key, out bool value)
    {
        value = false;
        IntPtr buf = Marshal.AllocHGlobal(8);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 8, out uint need, 0)
                || need < 1 || (type & 0x00000FFF) != Native.DEVPROP_TYPE_BOOLEAN) return false;
            // DEVPROP_TYPE_BOOLEAN 是 8 位，不是 4 字节
            value = Marshal.ReadByte(buf) != 0;
            return true;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    internal static uint? UInt32(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key)
    {
        IntPtr buf = Marshal.AllocHGlobal(8);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 8, out uint need, 0)
                || need < 4 || (type & 0x00000FFF) != 0x07) return null;
            return (uint)Marshal.ReadInt32(buf);
        }
        catch { return null; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    internal static Guid? Guid(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key)
    {
        IntPtr buf = Marshal.AllocHGlobal(32);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 32, out uint need, 0)
                || need < 16 || (type & 0x00000FFF) != 0x0D) return null;
            return Marshal.PtrToStructure<System.Guid>(buf);
        }
        catch { return null; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>字符串或字符串列表（category 是列表）——只取第一项即可。</summary>
    internal static string? String(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key)
    {
        IntPtr buf = Marshal.AllocHGlobal(1024);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 1024, out uint need, 0)
                || need < 2 || need > 1024 || (need & 1) != 0 || (type & 0x00000FFF) != Native.DEVPROP_TYPE_STRING) return null;
            string text = Marshal.PtrToStringUni(buf, (int)need / 2);
            int end = text.IndexOf('\0');
            return end < 0 ? null : text[..end].Trim();
        }
        catch { return null; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // 接口路径从偏移 4 开始。只在 SetupAPI 给出的边界内查找终止符。
    internal static string InterfacePath(IntPtr detail, uint size)
    {
        int chars = ((int)size - 4) / 2;
        if (chars <= 0) return "";
        if (Marshal.ReadInt16(detail, (int)size - 2) == 0)
            return Marshal.PtrToStringUni(detail + 4) ?? "";
        string path = Marshal.PtrToStringUni(detail + 4, chars);
        int end = path.IndexOf('\0');
        return end < 0 ? "" : path[..end];
    }

    internal static string InstanceId(IntPtr di, ref Native.SpDevInfoData dd)
    {
        var sb = new StringBuilder(512);
        return Native.SetupDiGetDeviceInstanceId(di, ref dd, sb, sb.Capacity, out _) ? sb.ToString() : "";
    }

    /// <summary>HID 接口路径 → 设备容器 GUID（用于跳过与 Windows 蓝牙读数重复的同一台设备）。</summary>
    internal static string ContainerOfInterface(string path)
    {
        IntPtr di = Native.SetupDiCreateDeviceInfoListAny(IntPtr.Zero, IntPtr.Zero);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return "";
        try
        {
            var ifd = new Native.SpDeviceInterfaceData { cbSize = (uint)Marshal.SizeOf<Native.SpDeviceInterfaceData>() };
            var dd = new Native.SpDevInfoData { cbSize = (uint)Marshal.SizeOf<Native.SpDevInfoData>() };
            if (!Native.SetupDiOpenDeviceInterface(di, path, 0, ref ifd)) return "";
            // 第二次 detail 调用即使返回 false，也会把 dd.DevInst 填好（原项目同样用法）
            Native.SetupDiGetDeviceInterfaceDetailWithDev(di, ref ifd, IntPtr.Zero, 0, out _, ref dd);
            if (dd.DevInst == 0) return "";
            var g = Guid(di, ref dd, Native.PropContainerId) ?? System.Guid.Empty;
            return g == System.Guid.Empty ? "" : g.ToString("B").ToUpperInvariant();
        }
        catch { return ""; }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }
    }
}
