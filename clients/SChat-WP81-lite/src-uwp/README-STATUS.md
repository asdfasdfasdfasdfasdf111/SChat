# 状态：已成功出包

## 产物
`AppPackages/SChat.Uwp_9.0.0.0_ARM_Debug_Test/`
- `SChat.Uwp_9.0.0.0_ARM_Debug.appx`  7,664,734 字节（已签名）
- Identity: `SChat.UWP` / `CN=SChatDev` / `9.0.0.0` / `arm`
- TargetDeviceFamily: `Windows.Universal` MinVersion `10.0.14393.0`

ARM 运行依赖（必须一起装）：
- `Microsoft.NET.CoreRuntime.1.1.appx`        7,146,557
- `Microsoft.VCLibs.ARM.Debug.14.00.appx`     2,275,004

## 编译环境
Win11 `192.168.1.64` 已装：
- VS Build Tools 2022（MSBuild 17.14）
- UWP 工作负载（`Microsoft.VisualStudio.Workload.UniversalBuildTools` + `UWP.Support`）
- Windows 11 SDK **10.0.22621.0**（必须 ≤22621；26100 不能打 ARM 包）
- .NET Native CoreRuntime

## 构建命令
```
MSBuild.exe SChat.Uwp.csproj /t:Restore /p:Platform=ARM
MSBuild.exe SChat.Uwp.csproj /t:Build /p:Configuration=Debug /p:Platform=ARM /p:AppxBundle=Never
signtool sign /fd SHA256 /a /f SChatDev2.pfx /p schat123 <appx>
```

## csproj 必须满足的 5 个条件（都踩过）
1. `OutputPath` 要按 `Configuration|Platform` 逐组定义，否则 CS 报"没有设置 BaseOutputPath"
2. `RuntimeIdentifiers` 要含**裸 `win10`**，不只是 `win10-arm`
3. `PlatformTarget` 要显式写，否则 `WireUpCoreRuntime` 报缺 `TargetArch`
4. `TargetPlatformVersion` ≤ `10.0.22621.0`，否则 ARM 打包报"必须 22H2 或更低"
5. `App.xaml` 只能出现在 `ApplicationDefinition`，**不能再加 `Page`**，否则 WMC1013 重复路径

## 图标尺寸（APPX1619 会逐个校验，必须精确）
| 文件 | 尺寸 |
|---|---|
| Logo.png | 150×150 |
| SmallLogo.png | 44×44 |
| StoreLogo.png | 50×50 |
| WideLogo.png | 310×150 |
| SplashScreen.png | 620×300 |

## 源码上的两处 UWP 适配
- `Nav` 是静态类，`App.OnLaunched` 里不能 `as Nav`，直接 `Nav.CanGoBack()`
- `Windows.Phone.Devices.Notification.VibrationDevice` 属 PhoneContract，通用工程引用不到（CS1069），改反射调用
