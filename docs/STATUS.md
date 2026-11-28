# 当前状态卡（一页看完）

> 给新对话 / 新 agent 的唯一入口。
> **先读 `docs/TAKEOVER.md`** —— 那是完整上下文，读完直接接上一个 agent 的位置。
> 这一页是速查版。
> 最后更新：2026-11-29（Beta 3.3 / versionCode 52；Windows 两端源码已进仓库，CI 全绿）

## 一句话

SChat（H+ 论坛的聊天客户端）在线上跑着。三端：**Android（Kotlin+Compose）**、
**Windows 10/11（WinUI 3）**、**Windows 7/8.1（WPF net48）**。功能已对齐，三端连同一台服务器。

## 关键事实

| 项 | 值 |
|---|---|
| 线上版本 | versionCode **52** / `Beta 3.3` |
| 服务端 | `backend-chat-live.php` → 部署为网站根目录的 `touch.php` |
| 服务器 | InfinityFree，`https://h-plus.gt.tc`，PHP 8.4.27 |
| 工程 | `/Users/apple/Downloads/111/mangochat` |
| 安卓编译 | `JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease` |
| 部署 | `python3 /tmp/deploy.py`（FTP → `/h-plus.gt.tc/htdocs/`，自动回读比对）|
| 测试账号 | `swim111` / `asd123`（uid=1）|

## 三端状态

| 端 | 代码 | 状态 |
| --- | --- | --- |
| Android | 51 个 `.kt`，六层包结构 | 完整，线上 |
| Win10/11（Metro/WP 风格 WinUI 3） | `clients/SChat-WP`，11 个 XAML 页面 | 功能对齐安卓；源码已在仓库，CI 真编译通过 |
| Windows 7/8.1 | `clients/SChat-Win7`，WPF，约 1,600 行 | **暂停维护**（2026-11-29 决定）：源码保留、CI 不编；只用安卓 + WP 两端 |

Windows 端要点：
- 自带 `SChat-启动.exe`（8.5KB，只依赖系统自带 .NET Framework 4.x），
  缺 .NET 8 / Windows App Runtime 时自动下载安装，然后把主程序拉起来。
- 本地消息库 `MessageStore.cs`（SQLite），断网能翻历史。
- 自动更新 `Updater.cs`：查 `action=version` 的 `wpCode/wpUrl/wpSha256` → 分片下载 → 校验 →
  写 apply.cmd（等退出、覆盖目录、重启）→ 自己退出。

## 访问目标 Windows 机器：走局域网

```bash
python3 tools/lan.py find
python3 tools/lan.py "<机器名或IP>" exec "<命令>"
python3 tools/lan.py "<机器名或IP>" put/get/ls/rm
```

不经过服务器、无密码、3~4 MB/s。详见 `docs/LAN.md`、`docs/LAN-AI.md`。

## CI（GitHub Actions）

`.github/workflows/build.yml`：`changes` 判定 → `android` / `windows-wp` / `windows-win7` → `bundle`
（拼成 `SChat整合包.zip`，打 `v*` tag 自动发 Release）。**2026-11-29 实测四个 job 全绿**。

**不是每次 push 都全量编**（配额账：单次全量 ≈ 11.2 计费分钟，安卓独占 6.2，Windows 是 2 倍计费，
私有仓库免费额度 2000 分钟/月）：

| 改了什么 | 会编 |
|---|---|
| `app/ gradle/ keystore/` | android |
| `clients/SChat-WP/`、`tools/gen-wp.py`、`tools/transpile-ui.py` | windows-wp |
| `clients/SChat-Win7/` | windows-win7（**已暂停，默认不跑**；手动 `full` 或打 tag 才编） |
| `ui/`（两端共享真源）、`.github/`、打 `v*` tag | 三端全编 |
| 只有文档 | 只跑 changes，什么都不编 |

同一分支开了 `cancel-in-progress`，连推只留最新一次；手动跑可在 Actions 页面勾 `full` 强制全量。

## 已知未完成

- Win7 那份还没跟上后面那批功能（搜索页、好友申请独立页、动态详情、会话信息、黑名单、通知、自动更新）。
- WinUI 3 打包成 MSIX 需要 VS 的 MSIX 组件；本地没有，所以我们用手工 makepri 拼便携版。
- `clients/` 里的源码是从本机会话记录**重放重建**的（不是 win72 的字节级副本）。等那台机器上线后
  用 `tools/lan.py` 拉一份做 diff 更保险。
- Windows 端还没搬 `chunk_*` 分块传输；布局转译器只覆盖布局，行为仍要手写
  （`ui/transpile-report.md` 里 346 处点名）。
- 远端互联网隧道已归档（烧穿主机 hits 被封过），见 `archive/remote-service/`。
