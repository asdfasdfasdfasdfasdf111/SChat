# SChat W10M —— 套别人的壳（2026-12-15 第二版）

用户原话：「**不是让你搬，是把人家的项目套个壳**」。所以这一版**不是**把旧 SChatUwp.cs 的
UI 搬过来，而是**整包 fork 一个别人的 UWP 聊天 App**，只换：
1. 后端（数据层）→ SChat 网关；
2. 品牌/文案 → SChat；
3. 能用的 UI 全部照用对方的（旧 SChat 那套手写 UI 是屎山，不再维护）。

## 底座（原样存档在 `base-DeltaChatW10M/`）

- <https://github.com/Symnok/DeltaChatW10M> —— *DeltaChat client for Windows 10 Mobile*
- 许可 GPL-2.0（`LICENSE` 原样保留；`NOTICE.md` 写了来源和改动）
- 纯 C# + XAML、`TargetPlatformMinVersion 10.0.14393.0`、ARM32 手机专用、无 C++/TDLib
- 它的 UI：会话列表、气泡聊天页、长按菜单（回复/表情/转发/复制/删除/详情）、
  群信息页、新会话页、设置页、后台拉取、磁贴/Toast —— 都保留

## 目录

```
clients/SChat-W10M/
  base-DeltaChatW10M/    底座原样存档（不参与编译）
  src/SChat.Core/        ← 换掉 DeltaChat.Core：保留 DcContext 这个类名和它那套方法，
                          底下改成 SChat 网关（ScApi.cs）。netstandard1.4，可在 Mac 上 dotnet build
  src/SChat.W10M/        ← 底座 App 整包（Views/Platform/App 全是对方的），只改了：
                           - 命名空间 DeltaChat.* -> SChat.*
                           - LoginPage：SChat 账号 + 密码（原来 IMAP/SMTP 那一大套删掉）
                           - 去掉 IMAP/TLS 的三个 Platform 文件 + StatusBar/SDKReference
                           - Platform/Updater.cs：更新弹窗（文案恢复 9.8.7「最早那个版本」的）
                           - Package.appxmanifest：身份 SChat.UWP / CN=SChatDev / 10.0.0.0
                           - App.xaml 资源：名字不变，颜色暂留底座的 teal/浅色
  build.sh / build-win11.ps1   出包脚本（Win11 在线时用）
```

## 壳是怎么套的（`SChat.Core/DcContext.cs`）

`DcContext` 的方法名 / 返回类型和对方核心一模一样，所以 **Views / ViewModels 一行不用改**：

| DeltaChat 概念 | 映射到的 SChat |
|---|---|
| `GetChatlist` / `GetChat` | `boot` / `chats` 的会话；`ChatlistItem.FreshCount` = 会话 unread |
| `GetChatMsgObjects` | `boot` / `poll` 的消息（`Msg.Id` = SChat msg_id）|
| `SendMsg` | `POST touch.php?action=send` |
| `GetContact` / `GetContacts` | SChat 用户 / 好友（自己固定 `ContactId.Self=1`）|
| `ConfigureAsync` | `POST /backend/auth.php?action=login` → token 存 `config.txt`/`token.txt` |
| `StartIo` / 轮询 | 3 秒一轮 `poll&since=`，新消息发 `IncomingMsg` 事件（列表/聊天页自动刷新）|
| `SetChatMuted/SetChatVisibility/DeleteChat/SetChatName/BlockChat/…` | 对应 `mute/pin/deletechat/rename/block` action |
| `MarkseenMsgs` | `read` |
| `DeleteMsgs` | `recall` |
| `SaveBlob/BlobPath` | LocalFolder\account\blobs |
| `GetSecurejoinQr/CheckQr/JoinSecurejoin/…`（OpenPGP 那套）| 空实现（SChat 没这些）|
| `GetConfig/SetConfig` | 写 `config.txt`（`addr`=用户名、`mail_pw`=密码）|

## 更新弹窗（用户点名要「最早那个版本」）

`Platform/Updater.cs` 的 `DescribeChoice` 用回最早那版原文（9.6.5 起）：`notes` 在最前，
再 `发现新版本 <name>（约 N MB）`、`当前 <localVer> →`，下面「确定」→ 自动更新 / 「取消」→ 手动下载 两段说明。

弹窗本体不用 ContentDialog（那是桌面 UWP 的灰底大圆角框，9.8.5 那版专门改掉了），
而是把旧 SChatUwp 的 `UwpCompat.ShowDialog` 原样搬到 `Platform/WpDialog.cs`：
全屏 160 黑遮罩 + 中央面板 + 标题 25 SemiBold 居中 + 正文 17 + 两个 62 高横排按钮
（左「取消」透明底 Accent 字，右「确定」Accent 底白字），点遮罩不关闭。

## 构建（Win11 192.168.1.64）

```
bash clients/SChat-W10M/build.sh
```
→ tar `src/` → 传 Win11 的 `C:\Users\ASUS\w10m\src\` → `build-win11.ps1`（MSBuild ARM/Debug）→ 签名 → 取回
`~/Desktop/SChat-W10M/SChat-W10M.appx`。

## 还没做的

- 附件/图片上传（`send` 的 `file_path` 需要先走 `/backend/api.php?r=upload-attachment`；目前先按文本占位）
- 未读数同步（`chats` 的 unread 已用；已读用 `read`）
- 表情/引用/编辑/转发/群加人：SChat 网关没有对应 action，接口保留为空实现
- 还没编译（Win11 当时离线）

## 构建（GitHub Actions，推荐）

`.github/workflows/uwp.yml` —— 在 GitHub 的 `windows-2022` 机器上编（本机 Win11 在不在都行）：
那台镜像里 VS 2022 的「通用 Windows 平台开发」workload + Windows 11 SDK 22621 都装好了。

- **触发**：push 到 `main` 且动了 `clients/SChat-W10M/**`（或 `build-github.ps1`/`uwp.yml`）；
  也可以在 Actions 页选 `uwp` → Run workflow。
- **步骤**：`actions/checkout` → `pwsh -File clients/SChat-W10M/build-github.ps1`
  （`msbuild /restore /t:Build` ARM Debug → 找 appx → `signtool` 签名 → 写 `out\release.json`）
  → `actions/upload-artifact@v4`。
- **产物**：run 页面底部 **Artifact**「SChat-W10M-appx」→ `SChat-W10M.appx`、`release.json`
  （code / name / size / sha256）、没配证书时还有 `SChatDev.cer`。
  命令行拿：`gh run download -R asdfasdfasdfasdfasdf111/SChat <run-id>`。
- **签名**：默认在 CI 里现生成自签证书 `CN=SChatDev`，手机装包前要先装 `SChatDev.cer`
  （ImMobile 里勾「跳过证书检查」）。想用手机已信任的那张、能直接覆盖升级：
  把 `.pfx` 的 base64 放进仓库 Secrets `UWP_PFX_B64`、密码放 `UWP_PFX_PASSWORD`
  （`base64 -i SChatDev2.pfx | pbcopy`）。
- **发布**：拿到 appx 后在 Mac 上 `admin_release`（`touch.php?...&action=admin_release&kind=appx&code=...`），
  再把 `cloud/gateway/public/SChat-UWP.json` 的 `code`/`name` 改掉。
