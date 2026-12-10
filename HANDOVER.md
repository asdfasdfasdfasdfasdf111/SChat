# SChat 交接（总）

> 配套两份子文件：`cloud/HANDOVER-WORKBUDDY.md`（新站）、`clients/SChat-WP81-lite/README.md`（XAP 构建链）。
> 本文只做**总览 + 状态矩阵 + 流程**，不重复细节。

状态用三态标注，不混用：
**✅ 已验证**（我跑过命令/出过产物）· **🟡 写完未验证**（代码/文档在，没跑）· **❌ 未做**

---

## 1. 子系统 × 文件 × 状态

| 子系统 | 关键文件 | 状态 | 怎么验证 |
|---|---|---|---|
| 安卓客户端 | `app/`、`app/build.gradle.kts` | ✅ 4.7 / code 66 在线 | `./gradlew assembleRelease` → APK |
| 服务端（老站） | `backend-chat-live.php` | ✅ 线上运行 | `curl 'https://h-plus.gt.tc/touch.php?action=version'` |
| 服务端（新站） | `cloud/*.sql`、`cloud/CONTRACT.md` | ✅ 函数已部署、登录已验证 | 见 `cloud/HANDOVER-WORKBUDDY.md` 的自检 curl |
| Windows（WinUI3/WPF） | `clients/SChat-WP/`、`clients/SChat-Win7/` | ✅ 出过包 | `dotnet build clients/SChat-WP/SChat/SChat.csproj -c Release` |
| Windows UWP（Win10M） | `clients/SChat-WP-Mobile/` | ❌ 构建失败 | CI `windows-wm` 报 `MSB3644`：缺 UAP 参考程序集，runner 上装不上 |
| WP8.1 XAP | `clients/SChat-WP81-lite/` | 🟡 链通、出过包，3 屏未编译 | 见该目录 README 的四步 |
| CI / 发布 | `.github/workflows/build.yml` | ✅ tag 出三包 | 打 `v*` tag |
| 共享样式 | `shared/ui/tokens.json` | 🟡 已建，三端未接入生成器 | 手工比对色值 |

---

## 2. 三个客户端的能力矩阵

| 能力 | 安卓 | Windows | WP8.1 |
|---|---|---|---|
| 登录（`auth_token`） | ✅ | ✅ | 🟡 代码在 `Pages.cs` |
| 会话列表（`chats`） | ✅ | ✅ | 🟡 |
| 发消息（`send`） | ✅ | ✅ | 🟡 |
| 收消息（轮询） | ✅ | ✅ | 🟡 5 秒定时器 |
| 图片/文件 | ✅ `kind=file` | ✅ | ❌ |
| 更新检查（`action=version`） | ✅ `Updater.kt` 三源回退 | ✅ | ❌ |
| 引用、长文本分片 | ✅ | ✅ | ❌ |
| 通讯录/我/设置 | ✅ | ✅ | ❌ |
| 未读角标、本地缓存 | ✅ | ✅ | ❌ |
| 视频通话 | ❌ 不存在 | ❌ | ❌ |

**视频通话说明**：全仓库 0 处实现，"视频"是 `kind=file` 当普通文件传。要做是三端一起新做
（信令 + 传输通道 + 设备权限 + NAT 穿透），不是给某一端补一个。

---

## 3. 部署流程

### 3.1 老站后端（唯一权威副本在仓库）

```
本地改 backend-chat-live.php
  → FTP 覆盖 h-plus.gt.tc/htdocs/touch.php
  → 必须 FTP 读回比对字节数（截断会导致 502，踩过）
```

版本号/APK 大小/下载地址三个变量在文件头部，`action=version` 与 `action=dl` 页共用它们。
改版本只改这三处。

### 3.2 安卓发版

```
改 app/build.gradle.kts 的 versionCode/versionName
  → 提交 → 打 tag vX.Y → CI 出 SChat.apk / SChat-WP.zip / SChat整合包.zip
```

### 3.3 新站（WorkBuddy）

SQL 按 `001→003→006→007` 顺序执行，函数保持 `SECURITY DEFINER`。
详见 `cloud/HANDOVER-WORKBUDDY.md`。

---

## 4. 数据契约（改任何一端前必读）

- 全 JSON **snake_case**，字段名与 `app/.../ChatApi.kt` 逐一对齐
- `created_at` 固定 `'YYYY-MM-DD HH24:MI:SS'`，**不是 ISO8601**（客户端按字符串排序、判"今天"）
- 登录态走头 `X-SChat-Token`；无 token 返回 `{"error":"请先登录"}`
- 老站与新站返回结构必须一致，否则切站时客户端会静默错乱

---

## 5. 未完成（按优先级，全部可独立开工）

| # | 任务 | 阻塞点 |
|---|---|---|
| 1 | WP8.1 三屏编译验证 | 需 Mac 上装 `msitools` + `mono`（或开 Win11 用 csc） |
| 2 | WP8.1 更新服务 | 照抄 `Updater.kt` 的三源回退逻辑 |
| 3 | WP8.1 图片/文件收发 | 走现有 `kind=file` |
| 4 | WP8.1 通讯录/我/设置 | 界面结构参照 `clients/SChat-WP/Gen/` |
| 5 | 老→新数据迁移 | 需平台提供 `import_bulk(payload jsonb)` RPC |
| 6 | 客户端 baseUrl 切新站 | 卡在登录回填（老站 `auth.php` 需调 `auth_migrate` + `auth_token`） |
| 7 | 老站 `action=dl` 改 302 | 等新站 `/dl` 页面 502 修复 |
| 8 | 切站前清演示数据 | `user_map` 1001/2001/3001/4001、`lin_migrate/lin_gw/lin_live`、amani 演示哈希 |
| 9 | UWP（Win10M appx） | runner 缺 UAP 参考程序集；本地需 VS UWP 工作负载 |
| 10 | 视频通话（三端） | 产品未立项，需独立设计 |

---

## 6. 环境与凭据位置（不写明文）

| 东西 | 在哪 |
|---|---|
| 老站 FTP | 本机 FTP 客户端已存的会话里（仓库不留凭据） |
| 新站 publishableKey / sharecode | `cloud/HANDOVER-WORKBUDDY.md` 顶部 |
| 安卓签名 keystore | `keystore/`（密码在本地，不入库） |
| WP8.1 引用库 | `C:\wp81\WindowsPhoneSdk-ARM\Reference Assemblies\...`（从 ISO 解包得到） |
| WP8.1 SDK ISO | `~/Downloads/windowsphone81sdkupdate1.iso`（941 MB，微软已下架，留着别删） |
| SSH 到 Win11 | `~/.ssh/w11`，`ssh -p 2222 asus@192.168.1.64` |

---

## 7. 坑清单（每条都真踩过）

1. APK `size` 字段漂移三次 → 每次启动重下 2.2 MB；必须 `@filesize()` 实读并与 CI 产物对齐
2. FTP 上传截断 → 后端 502；必须读回比对字节
3. MySQL 保留字做列名 → 函数报错
4. 新建 `.php` 被 403（站点策略）→ 复用 `touch.php` 的 action 路由
5. CI 无法构建 XAP（SDK 下架）；UWP 缺 UAP 参考程序集（`MSB3644`）
6. `gh` / `git push` 频繁 `SSL_ERROR_SYSCALL`、`api.github.com EOF` → 循环重试 3~5 次
7. UU远程终端会话会断且每次要重置窗口 → 改 SSH 常驻
8. Win11 上用户态远程 agent / ttyd 会被 Defender 删或拿不到控制台 → 只能 SSH
9. `Start-Process` 没有 `-Command` 参数，提权要 `-ArgumentList '-File',<ps1>`
10. WP8.0 XAP 装不上 Win10M，只兼容 8.1 Silverlight
11. zip 打包用 `CreateFromDirectory` 会写反斜杠条目 → 手机端解包失败，必须逐条 `CreateEntry` 换 `/`
12. `csc` 的 `/noconfig` 只能写在命令行，写进 rsp 无效（CS2023）
13. 心跳 15 秒常驻 = 8640 次/天/设备，曾把 InfinityFree 打到两次暂停 → 单设备 ≤1500/天

---

## 8. 明确不做的事

- 不在仓库里存任何明文凭据/密钥
- 不承诺"UI 代码跨语言共用"（Kotlin/Compose 与 C#/Silverlight 无法共用；共用的是 `tokens.json` 与接口契约）
- 不把视频通话当成"补个页面"来报价
