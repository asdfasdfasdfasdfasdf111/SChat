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
| WP8.1 XAP | `clients/SChat-WP81-lite/` | ✅ 13 屏、Mac 上编译通过、XAP 已部署（wp81Code=4700） | `./clients/SChat-WP81-lite/build-mac.sh` → DLL 73728B / XAP 31752B |
| CI / 发布 | `.github/workflows/build.yml` | ✅ tag 出三包 | 打 `v*` tag |
| 共享样式 | `shared/ui/tokens.json` | 🟡 已建，三端未接入生成器 | 手工比对色值 |

---

## 2. 三个客户端的能力矩阵

| 能力 | 安卓 | Windows | WP8.1 |
|---|---|---|---|
| 登录 | ✅ session cookie | ✅ | ✅ `auth.php` + slowAES 挑战（真连线上验证过） |
| 会话列表（`chats`） | ✅ | ✅ | ✅ |
| 发消息（`send`） | ✅ | ✅ | ✅ |
| 收消息（轮询） | ✅ | ✅ | ✅ 5 秒定时器 |
| 通讯录/我/设置 | ✅ | ✅ | ✅ 13 屏全含 |
| 更新检查（`action=version`） | ✅ 三源回退 | ✅ | ✅ `wp81Code` 比对 + 浏览器下载 |
| 图片/文件 | ✅ `kind=file` | ✅ | ⚠️ 只显示占位标签（`[图片]`/`📎`/`🎤`） |
| 引用、长文本分片 | ✅ | ✅ | ❌ |
| 未读角标持久化、本地缓存 | ✅ | ✅ | ❌（角标只在视角内） |
| 视频通话 | ❌ 不存在 | ❌ | ❌ 见 `docs/VIDEO-CALL-ASSESSMENT.md` |

**视频通话说明**：全仓库 0 处实现，"视频"是 `kind=file` 当普通文件传。
2026-12-10 已做完可行性取证，结论是**当前服务端做不了**（无长连接、无 TURN、每请求 1~3 秒），
WP8.1 更是没有任何 RTC SDK 支持。三条可行路与代价见 `docs/VIDEO-CALL-ASSESSMENT.md`。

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
| 1 | ~~WP8.1 三屏编译验证~~ | ✅ 已完成：13 屏编译通过，XAP 已部署 |
| 2 | ~~WP8.1 更新服务~~ | ✅ 已完成（XAP 无法程序内安装是平台限制） |
| 3 | ~~WP8.1 通讯录/我/设置~~ | ✅ 已完成（13 屏含 Pivot 五 tab） |
| 4 | WP8.1 图片/文件收发 | 现为占位标签；要做需 `PhotoChooserTask`/`Launcher` + 下载落盘 |
| 5 | 老→新数据迁移 | **双阻塞**：网关 18 个 action 未实现 + 迁移口令 `SCHAT_MIGRATE_KEY` 不在仓库。见 `docs/MIGRATION-WORKBUDDY-STATUS.md` |
| 6 | 客户端 baseUrl 切新站 | 同上；现在切会让会话/发送全返回「暂未实现」，等于弄瘫 |
| 7 | 老站 `action=dl` 改 302 | 等新站 `/dl` 页面 502 修复 |
| 8 | 切站前清演示数据 | `user_map` 1001/2001/3001/4001、`lin_migrate/lin_gw/lin_live`、amani 演示哈希 |
| 9 | UWP（Win10M appx） | runner 缺 UAP 参考程序集；本地需 VS UWP 工作负载 |
| 10 | 视频通话（三端） | 基础设施不具备，见 `docs/VIDEO-CALL-ASSESSMENT.md` |
| 11 | WP8.1 真机安装验证 | 无设备/模拟器；仅验证到 XAP 结构合法 + 下载哈希一致 |

---

## 6. 环境与凭据位置（不写明文）

| 东西 | 在哪 |
|---|---|
| 老站 FTP | 本机 FTP 客户端已存的会话里（仓库不留凭据） |
| 新站 publishableKey / sharecode | `cloud/HANDOVER-WORKBUDDY.md` 顶部 |
| 安卓签名 keystore | `keystore/`（密码在本地，不入库） |
| WP8.1 引用库 | Mac：`~/wp81refs/Reference Assemblies/Microsoft/Framework/WindowsPhone/v8.1/`（`msiextract` 解的，68 个 DLL），脚本会拷到 `/tmp/wp81ref` 避开空格 |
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
14. **WP8.1 的 `AesManaged` 没有 `Padding`/`Mode` 属性**，框架强制 PKCS7 去填充 → slowAES 挑战明文是
    16 字节随机值，几乎必然抛 `CryptographicException` → 挑战永远解不开。解法是纯 C# 实现 AES（`src/Aes128.cs`）
15. **`App.cs` 不设 `RootVisual` → 所有页面跳转静默失效**（`Nav.To` 拿 `RootVisual as PhoneApplicationFrame`
    永远是 null，不报错，就是点了没反应）
16. 纯代码不能 `new DataTemplate { Content = x }`（`CS0117`，`Content` 只由 XAML 编译器生成）→ 用 `Button.Content`
17. `mcs` 的 `-r:` 路径**含空格会被拆词**（`CS2001`）→ 引用库必须先拷到无空格目录
18. WP8.1 mscorlib **没有 `List<T>.ConvertAll`**；`Grid.SetRow` 收 `FrameworkElement` 不收 `UIElement`
19. `brew install mono` 要用 **bottle（不带 `--cask`）**，cask 版要 sudo 密码；`msiextract` 解 MSI 完全不需要管理员

---

## 8. 明确不做的事

- 不在仓库里存任何明文凭据/密钥
- 不承诺"UI 代码跨语言共用"（Kotlin/Compose 与 C#/Silverlight 无法共用；共用的是 `tokens.json` 与接口契约）
- 不把视频通话当成"补个页面"来报价
