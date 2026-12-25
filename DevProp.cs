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
                || need != 1 || type != Native.DEVPROP_TYPE_BYTE) return false;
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
                || need != 1 || type != Native.DEVPROP_TYPE_BOOLEAN) return false;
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

    /// <summary>默认取第一项；设备分类和兼容 ID 需要检查字符串列表的所有项。</summary>
    internal static string? String(IntPtr di, ref Native.SpDevInfoData dd, Native.DevPropKey key, bool list = false)
    {
        IntPtr buf = Marshal.AllocHGlobal(1024);
        try
        {
            if (!Native.SetupDiGetDeviceProperty(di, ref dd, ref key, out uint type, buf, 1024, out uint need, 0)
                || need < 2 || need > 1024 || (need & 1) != 0 || (type & 0x00000FFF) != Native.DEVPROP_TYPE_STRING) return null;
            string text = Marshal.PtrToStringUni(buf, (int)need / 2);
            if (list && text.EndsWith('\0')) return text.TrimEnd('\0');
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

    internal static string InstanceId(IntPtr di, ref Native.SpDevInfoData dd, StringBuilder sb)
    {
        sb.Clear();
        return Native.SetupDiGetDeviceInstanceId(di, ref dd, sb, sb.Capacity, out _) ? sb.ToString() : "";
    }
}
