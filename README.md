# SChat

一个真的能聊天、能联网的聊天 App，三端 + 一个 PHP 后端。观感照着 Windows Phone 8
（Metro / Mango）做的，但**运行平台不是 Windows Phone**——见下面的表。

| 端 | 技术栈 | 跑在哪 | 入口 |
| --- | --- | --- | --- |
| Android | Kotlin + Jetpack Compose + 自研 Metro 组件库（`app/libs/metro-1.0.1.aar`） | Android 5.0+ | `app/` |
| Windows 10/11 | C# + XAML（WinUI 3 / Windows App SDK） | Win10 1809+ | `clients/SChat-WP/` |
| Windows 7/8.1 | C# + WPF（.NET Framework 4.8） | Win7 SP1+ | `clients/SChat-Win7/` |
| 服务端 | PHP 8.4 + MySQL（单文件 `touch.php`） | InfinityFree 免费主机 | `backend-chat-live.php` |

三端连**同一台服务器**、同一套账号：注册登录、私聊、群聊（改名/公告/成员/管理员/踢人/
转让/解散/全员禁言）、好友申请、拉黑、备注、举报、动态（发/赞/评/配图）、公共频道、
App 内论坛、消息撤回、图片与文件。

> 这台词不是放上去好看——服务端在线上跑，账号 `swim111` / `asd123` 可以直接登进去看。
> 早期第一版是纯 UI 演示（本地假回复、没有服务器），那份说明已经移到
> `docs/UI-DESIGN-NOTES.md`，别当成现状读。

## 编译

**Android**

```bash
export JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home
./gradlew :app:assembleRelease      # 产物 app/build/outputs/apk/release/
```
需要 JDK 17 或更高（本项目字节码目标 Java 11，用 JDK 21 编过），Android SDK platform 36。
`local.properties` 不进仓库，本地自己写 `sdk.dir`。

**Windows**：不在本机编，走 GitHub Actions（`.github/workflows/build.yml`）
——`ubuntu-latest` 编安卓、`windows-latest` 编两个 Windows 端和安装程序，最后拼成
`SChat整合包.zip`。打 `v*` tag 自动发 Release。

## 交付物

| 产物 | 说明 |
| --- | --- |
| `SChat-Setup.exe` | 离线安装程序（体内带程序包，约 13MB） |
| `SChat-Setup-Web.exe` | 在线安装程序（约 40KB，运行时从服务器拉包） |
| `SChat整合包.zip` | 三端打在一起，一个压缩包给全 |

安装程序装到 `%LOCALAPPDATA%\SChat`，**会登记进「应用和功能」**，可以从那里卸载；
装过再运行就是替换文件（更新），不会变成第二个应用。

## 文档索引

先读 `docs/TAKEOVER.md`（完整上下文与踩过的坑），再看 `docs/STATUS.md`（一页状态卡）。
其余：`docs/API.md`（接口全表）、`docs/ARCHITECTURE.md`（六层结构）、
`docs/INSTALL-PROTOCOL.md`（安装器契约）、`docs/FEATURE-GAPS.md`（两端差异）。

## 许可

MIT，见 [LICENSE](LICENSE)。三端源码与服务端 `touch.php` 都可自由使用、修改、再分发。

分发说明：安装包不随仓库提交（体积大），一律通过 GitHub Releases 发布；
安卓装 `SChat.apk`，Windows 双击 `SChat-Setup.exe`（它自己会补运行库）。

## 发版与分发

包放 GitHub Releases（CI 出包 → `gh release create`），用户端**从不直连 GitHub**：

```
CI/本地 → GitHub Release 资产
            ↓ 主机自己去拉（action=publish，服务端拉，国内用户无感）
         h-plus.gt.tc/backend/uploads/attachments/*.bin
            ↓
   扫码 → touch.php?action=dl → 落地页
            ├─ 安卓版      → touch.php?action=apk      （SChat.apk）
            └─ WP/Windows → touch.php?action=winsetup  （SChat-Setup.exe）
```

- 主机上由 PHP 写入的大文件不会被清；用 FTP 传超过约 10MB 的文件会被主机删掉，所以大包一律走 `publish` 拉。
- `publish` 会按资产类型自检：`.apk` 查 `AndroidManifest.xml`，Windows 包查 `SChat.exe`；不合格就拒发、保留旧包。
- 二维码永远只指向 `action=dl`，换版本不用改二维码、不用重渲片子。
