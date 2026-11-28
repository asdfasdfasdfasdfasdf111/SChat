# 当前状态卡（一页看完）

> 给新对话 / 新 agent 的唯一入口。
> **先读 `docs/TAKEOVER.md`** —— 那是完整上下文，读完直接接上一个 agent 的位置。
> 这一页是速查版。
> 最后更新：Beta 3.3（versionCode 52）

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
| Windows 10/11 | `clients/SChat-WP`，11 个 XAML 页面，约 3,500 行 | 功能对齐安卓；框架依赖版 1.68MB |
| Windows 7/8.1 | `clients/SChat-Win7`，WPF，约 1,600 行 | 能用但简陋（没跟上后面那批功能）|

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

`.github/workflows/build.yml`：三个 job 分别编 Android / WinUI 3 / WPF，
最后 `bundle` 拼成 `SChat整合包.zip`，打 `v*` tag 自动发 Release。
**需要**：仓库推到 GitHub（本机 `gh` 已有账号配置，但 token 过期，跑 `gh auth login` 刷新即可）。

## 已知未完成

- Win7 那份还没跟上后面那批功能（搜索页、好友申请独立页、动态详情、会话信息、黑名单、通知、自动更新）。
- WinUI 3 打包成 MSIX 需要 VS 的 MSIX 组件；本地没有，所以我们用手工 makepri 拼便携版。
- 远端互联网隧道已归档（烧穿主机 hits 被封过），见 `archive/remote-service/`。
