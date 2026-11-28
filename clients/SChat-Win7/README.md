# SChat for Windows（三个客户端的总览）

| 目录 | 技术栈 | 目标系统 |
|---|---|---|
| `SChat-WP/` | C# + XAML，WinUI 3 / Windows App SDK 1.6 | Windows 10 1809+ / Windows 11 |
| `SChat-Win7/` | C# + XAML，WPF / .NET Framework 4.8 | **Windows 7 SP1** / 8.1 / 10 / 11 |

> WinUI 3 最低要求 Windows 10 build 17763，**.NET 8 也不支持 Windows 7**，
> 所以 Win7 不是“改个 target”，而是另一条技术栈，见 `SChat-Win7/README-WIN7.md`。

两者共用同一个后端 `touch.php`，业务逻辑文件（`Api.cs` / `Models.cs` / `UiSpec.cs`）可以互相拷。
界面是各自写的：WinUI 3 带 Mica/Acrylic、现代控件；WPF 版走最朴素的直角纯色，兼容 Win7。

Android 端的 `metro-1.0.1.aar`（`com.metrocompose`）是 Jetpack Compose 组件库，
**与这两个 Windows 工程无关**。
