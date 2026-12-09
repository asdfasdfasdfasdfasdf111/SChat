# SChat · Windows Phone 8.1 客户端（XAP）

这是**真·XAP**工程：Silverlight for Windows Phone 8.1，产出 `SChat.xap`。

| 项 | 值 |
|---|---|
| 平台 | Windows Phone 8.1（AppPlatformVersion 8.1） |
| 清单 | `Properties/WMAppManifest.xml`（**不是** AppxManifest） |
| 输出 | `bin/<Platform>/Release/SChat.xap` |
| 运行时 | 能装进 WP8.1 手机，也能装进 **Windows 10 Mobile**（10 保留了 Silverlight 兼容层，直到 1709/15254） |
| 架构 | ARM（真机）/ x86（模拟器） |

## 为什么不用 UWP

UWP 是 Win10 Mobile 的原生形式，但**它装不进 WP8.1 手机**；XAP 反过来两边都能装（Win10M 兼容 Silverlight）。
所以这个工程和 `clients/SChat-WP-Mobile`（UWP）是**两条并行路线**，不是替代关系：

```
clients/SChat-WP81/       → XAP   → WP8.1 手机 + Win10M 手机
clients/SChat-WP-Mobile/  → APPX  → Win10M 手机（原生，体验更好）
clients/SChat-WP/         → EXE   → Windows 电脑（WinUI 3）
```

## 构建（必须在 Windows 上）

GitHub 托管 runner **装不了** WP8.1 SDK（微软已撤安装器、VS2013/2015 也不在镜像里），所以这一条不能进 CI。

```
前置：Windows + Visual Studio 2015（或 2013 Update 4）+ Windows Phone SDK 8.1
      https://go.microsoft.com/fwlink/?LinkId=517175

在仓库根目录：
  powershell -ExecutionPolicy Bypass -File .\build-xap.ps1
  powershell -ExecutionPolicy Bypass -File .\build-xap.ps1 -Platform x86   # 模拟器
```

脚本会自检三件事再编译：MSBuild 12/14 存在、WP8.1 目标文件存在、XAP 真的生成；编译完打印大小与 sha256。

## 装机

**WP8.1 / Win10M 手机都要先开开发者模式**：设置 → 更新和安全 → 开发者选项 → 开发者模式。

方式一（数据线，推荐）
```
Windows Phone 8.1 Application Deployment（装 SDK 时自带）
  → 选择设备 → 浏览 SChat.xap → 部署
```

方式二（设备门户，WP8.1 需先装 Device Portal 应用；Win10M 自带）
```
手机浏览器/电脑浏览器打开  http://<手机IP>:80   （Win10M 是 :50443）
  → Apps → App Deployment → 选择 SChat.xap → Install
不需要任何签名证书
```

## 当前实现范围

```
✅ 工程能产出 XAP、清单/图块/权限齐备
✅ 启动 → 连后端（action=version）→ 显示连接状态
✅ 登录框 → POST backend/auth.php?action=login
⬜ 会话列表 / 消息收发 / 文件传输（下一步按 clients/SChat-WP/Gen 里已转译的屏搬）
```

后端与安卓/Windows 完全同一套，`Api.cs` 里换域名只改一行 `Base`。
