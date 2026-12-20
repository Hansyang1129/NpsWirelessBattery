using System.Runtime.InteropServices;
using System.Text;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 全部 Win32 P/Invoke 定义。结构体逐字段照 SDK 10.0.26100 的 devpkey.h / hidpi.h / xinput.h 抄，
/// 不用 guess sizeof —— HIDP_VALUE_CAPS 的布尔字段是 UCHAR，必须按 1 字节 marshal。
/// </summary>
internal static class Native
{
    internal const uint DIGCF_PRESENT = 0x02;
    internal const uint DIGCF_DEVICEINTERFACE = 0x10;
    internal const uint DIGCF_ALLCLASSES = 0x04;

    // devpropdef.h：原以为 BYTE=1/BOOL=0x0B/STRING=0x10 是错的，实测直接给出正确值
    internal const uint DEVPROP_TYPE_BYTE = 0x03;
    internal const uint DEVPROP_TYPE_BOOLEAN = 0x11;
    internal const uint DEVPROP_TYPE_STRING = 0x12;

    internal const int HidP_Feature = 2;
    internal const int HidP_Input = 0;
    // hidpi.h: HIDP_STATUS_SUCCESS = HIDP_ERROR_CODES(0,0) = 0x00110000，不是 0
    internal const int HidP_StatusSuccess = 0x00110000;

    internal static readonly Guid GuidHidClass = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    internal static readonly DevPropKey PropBatteryLevel = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    internal static readonly DevPropKey PropIsConnected = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);
    internal static readonly DevPropKey PropClassOfDevice = new(new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), 10);
    internal static readonly DevPropKey PropFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    internal static readonly DevPropKey PropContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6B"), 2);
    internal static readonly DevPropKey PropCategory = new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 90);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DevPropKey
    {
        public Guid FmtId;
        public uint Pid;
        public DevPropKey(Guid fmtId, uint pid) { FmtId = fmtId; Pid = pid; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDevInfoData
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDeviceInterfaceData
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HiddAttributes
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    /// <summary>hidpi.h 的 HIDP_VALUE_CAPS；布尔位全部 1 字节（UCHAR）。末尾 union 用 Range 的 8 个 USHORT 铺平。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HidpValueCaps
    {
        public ushort UsagePage;
        public byte ReportID;
        [MarshalAs(UnmanagedType.U1)] public bool IsAlias;
        public ushort BitField;
        public ushort LinkCollection;
        public ushort LinkUsage;
        public ushort LinkUsagePage;
        [MarshalAs(UnmanagedType.U1)] public bool IsRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsStringRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsDesignatorRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsAbsolute;
        [MarshalAs(UnmanagedType.U1)] public bool HasNull;
        public byte Reserved;
        public ushort BitSize;
        public ushort ReportCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)] public ushort[] Reserved2;
        public uint UnitsExp;
        public uint Units;
        public int LogicalMin;
        public int LogicalMax;
        public int PhysicalMin;
        public int PhysicalMax;
        // union: Range
        public ushort UsageMin;
        public ushort UsageMax;
        public ushort StringMin;
        public ushort StringMax;
        public ushort DesignatorMin;
        public ushort DesignatorMax;
        public ushort DataIndexMin;
        public ushort DataIndexMax;

        public ushort Usage => IsRange ? UsageMin : UsageMin; // NotRange.Usage 与 Range.UsageMin 同偏移
    }

    // ---- SetupAPI ----

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    internal static extern IntPtr SetupDiGetClassDevsAll(IntPtr classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    internal static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern bool SetupDiEnumDeviceInfo(IntPtr devInfo, uint memberIndex, ref SpDevInfoData data);

    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr devInfo, IntPtr devInfoData,
        ref Guid interfaceGuid, uint memberIndex, ref SpDeviceInterfaceData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    internal static extern bool SetupDiGetDeviceInstanceId(IntPtr devInfo, ref SpDevInfoData data,
        StringBuilder buffer, int bufferSize, out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devInfo, ref SpDeviceInterfaceData ifData,
        IntPtr detail, uint detailSize, out uint requiredSize, IntPtr devInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    internal static extern bool SetupDiGetDeviceInterfaceDetailWithDev(IntPtr devInfo, ref SpDeviceInterfaceData ifData,
        IntPtr detail, uint detailSize, out uint requiredSize, ref SpDevInfoData devInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    internal static extern bool SetupDiGetDeviceProperty(IntPtr devInfo, ref SpDevInfoData data,
        ref DevPropKey key, out uint propertyType, IntPtr buffer, uint bufferSize, out uint requiredSize, uint flags);

    // 这个函数名本身没有 W 后缀（参数里没有字符串）
    [DllImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoList", SetLastError = true)]
    internal static extern IntPtr SetupDiCreateDeviceInfoListAny(IntPtr classGuid, IntPtr parent);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiOpenDeviceInterfaceW", SetLastError = true)]
    internal static extern bool SetupDiOpenDeviceInterface(IntPtr devInfo, string path, uint flags,
        ref SpDeviceInterfaceData data);

    [DllImport("setupapi.dll")]
    internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfo);

    [DllImport("cfgmgr32.dll")]
    internal static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

    // ---- Kernel32 / Hid ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
    internal static extern IntPtr CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CloseHandle(IntPtr handle);

    [DllImport("hid.dll")]
    internal static extern bool HidD_GetAttributes(IntPtr handle, ref HiddAttributes attributes);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, EntryPoint = "HidD_GetProductString")]
    internal static extern bool HidD_GetProductString(IntPtr handle, StringBuilder buffer, uint bufferSize);

    [DllImport("hid.dll")]
    internal static extern bool HidD_GetPreparsedData(IntPtr handle, out IntPtr preparsed);

    [DllImport("hid.dll")]
    internal static extern bool HidD_FreePreparsedData(IntPtr preparsed);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetCaps(IntPtr preparsed, out HidpCaps caps);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetValueCaps(int reportType, IntPtr capsBuffer, ref ushort count, IntPtr preparsed);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection,
        ushort usage, out uint value, IntPtr preparsed, byte[] report, uint reportLength);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
        ushort[] usages, ref uint usageCount, IntPtr preparsed, byte[] report, uint reportLength);

    [DllImport("hid.dll")]
    internal static extern bool HidD_GetFeature(IntPtr handle, byte[] report, uint reportLength);

    [DllImport("hid.dll")]
    internal static extern bool HidD_GetInputReport(IntPtr handle, byte[] report, uint reportLength);

    // ---- XInput（动态加载，xinput1_4 / 9_1_0 都可能缺席） ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryExW", SetLastError = true)]
    internal static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, EntryPoint = "GetProcAddress", SetLastError = true)]
    internal static extern IntPtr GetProcAddress(IntPtr module, string procName);

    internal delegate uint XInputGetStateFn(uint userIndex, IntPtr state);
    internal delegate uint XInputGetBatteryFn(uint userIndex, byte deviceType, out XInputBatteryInformation info);

    [StructLayout(LayoutKind.Sequential)]
    internal struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }
}
