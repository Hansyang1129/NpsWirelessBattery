# NpsWirelessBattery

NotchPeninsula 插件：在灵动岛显示无线鼠标 / 耳机 / 键盘 / 手柄的电量。

**纯 P/Invoke，零附属 exe、零服务、零第三方依赖。** 按 NotchPeninsula 1.6.0 基线编译，1.6.x 起均可加载。

## 显示

- 岛上每台设备一格：`图标 + 百分比`，最多 3 台（可调 1/2/3/4/6）。
- 低电量（≤20%）红字；充电标「充」；休眠沿用最后一次读数并标「睡」。
- 点组件展开详情页：全部设备、连接方式、采集来源、电量条与采样状态。

## 采集通道与协议族

全部只读查询，不写配置、不启动外部程序、不装后台服务。

| 通道 / 协议族 | 覆盖 | 精度 |
|---|---|---|
| Windows 蓝牙属性 | 「设置 → 蓝牙和设备」里能看到电量的设备 | 精确百分比 |
| HID Battery Strength | 标准 0x06:0x20 / 0x85:0x65 设备 | 精确百分比 |
| XInput | Xbox / 部分手柄 | 粗粒度（空/低/中/满） |
| 北通私有协议 | VID `20BC`，实测 `BTP-PG01A`（PID `5162`） | 精确百分比 |
| CompX report 8 | 103 个 PID（Pulsar / Kysona / ATK / VXE / LAMZU / 红龙等） | 百分比 + 电压 |
| Rongyuan F7 | 88 个接收器 ID（Attack Shark / AJAZZ / EWEADN 等），键鼠双槽 | 精确百分比 |
| SONiX 20 01 | 40 个键盘接收器（AULA / AJAZZ / EPOMAKER / RK 等） | 精确百分比 |
| AULA / BY 0x4A | 6 个接收器（AULA / MCHOSE 键盘） | 百分比 + 充电 |
| Corsair Void / SteelSeries | 耳机 18 + 5 个 PID | 百分比 + 充电 |
| Logitech HID++ 2.0 | Unifying / Bolt / LIGHTSPEED，feature discovery 免型号表 | 百分比 + 充电 |

协议事实整理自 BatteryHub（C++/Rust）、VigilWatt、HeadsetControl、Solaar、BatteryTray 等开源项目；
本仓库只实现协议读取逻辑，**不包含**这些项目的源码。未列出的设备不会出现，不是故障。

## 设置中心

- 启用 / 岛内最多显示几台（默认 3）
- 刷新间隔（默认 60 秒，可选 30 / 120 / 300 秒）
- 低电量提醒（默认 20%，可关；每档只提醒一次，充满或回升 10 个百分点后重新武装）
- 北通 2.4G 手柄开关（默认开）
- 演示模式（默认关：4 台假设备预览排版，不触发提醒）
- 启动通知、诊断日志（写 `%LOCALAPPDATA%\NotchPeninsula\wireless-battery.log`）

## 构建

```powershell
dotnet build -c Release
```

目录型投放（不重启宿主，插件中心点重载）：

```powershell
dotnet build -c Release -p:Deploy=1
```

产物：`bin/Release/net10.0-windows10.0.19041.0/NpsWirelessBattery.dll`

SkiaSharp 2.88.8 由宿主提供，不随包分发。

## 目录

- `NativeApi.cs` / `DevProp.cs` / `HidQuery.cs` — Win32 P/Invoke 与通用 HID 只读查询引擎
- `BatterySource.cs` — 通道聚合与去重
- `BluetoothSource.cs` / `HidSource.cs` / `XInputSource.cs` — 三条通用通道
- `BetopSource.cs` / `CompxSource.cs` / `RongyuanSource.cs` / `SonixSource.cs` /
  `AulaSource.cs` / `HeadsetSource.cs` / `LogitechSource.cs` — 协议族
- `BatteryPlugin.cs` / `BatteryWidget.cs` / `BatteryDetailPage.cs` / `BatterySettingsPage.cs` — 插件 UI

## 许可

代码按 MIT 发布；协议事实（VID/PID、命令帧、解析偏移）来自上述开源项目，见源码注释致谢。
这些项目的许可证（GPL-3.0 等）适用于它们各自的源码，本仓库未复制其源码。
