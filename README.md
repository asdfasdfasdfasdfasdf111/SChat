# SChat

一个聊得动的即时通讯客户端，**三端同一套设计、同一套后端契约**。

在线地址：`https://h-plus.gt.tc/touch.php`（老站，负责更新与论坛）·
`https://schat.app.workbuddy.host`（新站，主服务，分享口令 `?sharecode=` 门）

---

## 三端

| 平台 | 目录 | 语言/框架 | 产物 | 状态 |
|---|---|---|---|---|
| Android | `app/` | Kotlin + Compose | `SChat.apk` | 已上线 4.7（versionCode 66） |
| Windows 10/11 | `clients/SChat-WP/`、`clients/SChat-Win7/` | WinUI 3 / WPF | `SChat-Setup.exe`、MSIX | 可用 |
| Windows Phone 8.1 / Win10M | `clients/SChat-WP81-lite/` | C# + Silverlight | `SChat.xap` | 编译链已通，界面开发中 |

> **三端代码物理隔离**：`app/`（安卓）、`clients/`（Windows 系）、`backend-chat-live.php`（服务端）。
> 互不引用对方源码，只共享 `shared/ui/tokens.json` 与 `cloud/CONTRACT.md` 里的接口契约。

---

## UI 代码怎么"互通"

安卓是 Kotlin + Compose，WP 是 C# + Silverlight，**语言和渲染栈都不同，没法共用同一份 UI 代码**。
能共用、也是本仓库实际采用的方案是**样式与文案的单一来源**：

```
shared/ui/tokens.json   ← 唯一的颜色/字号/间距/文案/界面清单
        │
        ├── Android  读 tokens 生成资源常量
        ├── Windows  读 tokens 生成 C# 常量
        └── WP8.1    读 tokens 生成 Theme 常量（见 clients/SChat-WP81-lite/src/Pages.cs 的 Theme 类）
```

改一次 token，三端视觉一起变；界面结构仍是各端手写，因为控件模型不同（Compose / WinUI / Silverlight）。

---

## 服务端

- `backend-chat-live.php` —— **唯一权威后端**，部署到 `h-plus.gt.tc/htdocs/touch.php`
- 版本号、APK 大小、下载地址都在文件头部三个变量里，`action=version` 与 `action=dl` 页都从它们取值
- 新站（WorkBuddy 云）Postgres + RLS：只有 `SECURITY DEFINER` 函数，见 `cloud/*.sql` 与 `cloud/CONTRACT.md`

接口返回统一 **snake_case**，与客户端 `ChatApi.kt` 逐字段对齐：

```
me / chats / messages / requests / remarks / blocks / friends / release
conv_id / user_id / from_id / kind / text / file_name / file_size / file_path
p2p / quote_id / quote_text / quote_who / created_at
```

`created_at` 固定 `YYYY-MM-DD HH24:MI:SS`（不是 ISO8601，界面按字符串排序和"今天"判断）。

---

## 构建

### Android
```bash
./gradlew assembleRelease
```

### Windows（WinUI 3 / WPF）
```bash
dotnet build clients/SChat-WP/SChat/SChat.csproj -c Release
```

### Windows Phone 8.1（XAP，免 MSBuild）
微软已下架 WP8.1 SDK 官方下载，GitHub 也无法托管 1.1 GB 安装包，
所以走「`csc` 直接编译 + 手打 zip」的链，详见 `clients/SChat-WP81-lite/README.md`：

```powershell
msiexec /a <iso>\packages\WindowsPhone81GDR1SDK\WindowsPhoneSdk-ARM.msi /qn TARGETDIR=C:\wp81\WindowsPhoneSdk-ARM
powershell -File clients/SChat-WP81-lite/build/buildxap.ps1
powershell -File clients/SChat-WP81-lite/build/mkxap.ps1
```

---

## 发布

`.github/workflows/build.yml` 在打 `v*` tag 时产出：

```
SChat.apk             安卓
SChat-WP.zip          Windows
SChat整合包.zip        全平台合集
```

## 已知边界

- 视频通话**不存在**；视频走 `kind=file` 通道传输
- WP8.0 的 XAP 在 Win10 Mobile 上装不上（只兼容 8.1 Silverlight）
- GitHub Actions 无法构建 XAP（没有 WP8.1 SDK，且安装器已下架）

---

## 许可

**GPL-2.0**（全文见 [LICENSE](LICENSE)）。

唯一的限制：**你用了这份代码，你的作品也必须开源**。不要求署名、不要求保留作者信息，
商用、修改、再分发都可以。

例外：`clients/SChat-W10M/` 是 [Symnok/DeltaChatW10M](https://github.com/Symnok/DeltaChatW10M)
的派生（同样 GPL-2.0），那份代码的版权与署名按原仓库要求保留（见该目录 `NOTICE.md`）。
