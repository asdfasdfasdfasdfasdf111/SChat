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

`Platform/Updater.cs` 的 `DescribeChoice` 逐字恢复 9.8.7 版：
```
<notes>

发现新版本 <name>（约 N MB）
当前 <localVer> →

「确定」→ 自动更新
  ……
「取消」→ 手动下载
  ……
```
9.9.2 / 9.9.7 那两版压成「确定=应用内更新，取消=浏览器下载」被用户否掉了。
弹窗用 ContentDialog（主按钮 确定 / SecondaryButtonText 取消）—— 14393 没有 `CloseButtonText`
（底座的注释里记过），所以不能用。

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
