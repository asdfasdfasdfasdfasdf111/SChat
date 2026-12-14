# SChat W10M —— 新 UWP 客户端（2026-12-14 起，完全重做）

旧 UWP 客户端是**手写 C# 拼 UI**（`clients/SChat-WP81-lite/src-uwp/SChatUwp.cs`，1.4 万行一个文件）。
模型读不懂、改一次崩一次（9.9.x 连续出现「点会话进不去」「更新弹窗坏」）。这一版换成
**XAML + 分文件 MVVM**，底座不是自己写的，是拿一个已经在 Windows 10 Mobile 上跑过的
开源 UWP 聊天 App 改的。

## 底座（来源存档在 `base-DeltaChatW10M/`）

- 项目：<https://github.com/Symnok/DeltaChatW10M> —— *DeltaChat client for Windows 10 Mobile*
- 许可：GPL-2.0（`LICENSE`，原样保留）
- 为什么是它：**纯 C# + XAML，TargetPlatformMinVersion 10.0.14393.0**（和 SChat 手机一致），
  有现成的聊天列表 / 聊天气泡 / 设置页 / 磁贴 / Toast 骨架，不依赖 TDLib / C++ / Rust
  —— 我们的 Win11 编译机（VS Build Tools 2022 + SDK 22621）直接能编。
- 之前看过的 Unigram 不能直接用：develop 要求 Win10 18362+ / ARM64，还带 4 个 C++/WinRT
  原生工程 + TDLib + vcpkg + Rust；W10M 15254 / ARM32 装不上，也编不了。
  `hihain/UnigramMobile` 是支持 W10M 的 Unigram fork，但它依赖 `Telegram.Td.UWP`
  SDK（VSIX，分支已删）和 VS2017 C++ 工具链 —— 同样过不了编译关。

## 目录

```
clients/SChat-W10M/
  README.md                 ← 本文件
  base-DeltaChatW10M/       ← 底座原样存档（不参与编译，只作对照/来源证明）
  src/SChat.W10M/
    SChat.W10M.csproj       ← ARM / 14393 / SDK 22621（与旧 SChat.Uwp.csproj 同一套参数）
    Package.appxmanifest    ← 身份沿用 SChat.UWP / CN=SChatDev，版本 10.0.0.0（code 100000）
    App.xaml / App.xaml.cs
    Core/                   ← SChat 后端（新写）
      Json.cs               ← 极简 JSON（照旧 UWP 的解析口径）
      Models.cs             ← ChatItem / Msg / Friend / FriendRequest / Post / HotItem / UpdateInfo
      ScApi.cs              ← touch.php 的 action 接口 + /backend/auth.php 登录
      AppState.cs           ← token / me / remarks / blocks / 设置
      Diag.cs               ← 诊断日志（本机 diag.txt + 局域网 192.168.1.27:8099）
      Nav.cs                ← Frame 导航
      Ui.cs                 ← 头像 12 色 + Java String.hashCode
    Platform/Converters.cs
    Views/
      LoginPage.xaml(.cs)   ← 登录（/backend/auth.php?action=login）
      MainPage.xaml(.cs)    ← 五个 Pivot：最近 / 公共频道 / 联系人 / 动态 / 我
      ChatPage.xaml(.cs)    ← 聊天页（消息气泡 + 输入栏 + 轮询）
    Assets/                 ← 从旧 SChat UWP 拷来的图标
```

## 接口口径（和旧端/安卓完全一致）

| 用途 | 调用 |
|---|---|
| 登录 | `POST /backend/auth.php?action=login` `{login,password}` → `{user,token}` |
| 冷启动 | `GET touch.php?action=boot&since=N` → `{me,chats,messages,requests,remarks,blocks,friends,release}` |
| 轮询 | `GET touch.php?action=poll&since=N[&conv=K]` → `{messages,recalled[,chats]}` |
| 发消息 | `POST touch.php?action=send` `{conv_id,kind,text,...}` |
| 会话操作 | `pin` `mute` `read` `deletechat` `start` … |
| 版本 | `GET touch.php?action=version` → `uwpCode/uwpName/uwpUrl/uwpSize/uwpSha256/uwpNotes` |

sharecode `XCKN4N4XCB`；token 走 `&token=`（网关的 pickToken 也认 `X-SChat-Token` 头）。

## 构建（Win11 编译机）

和旧 UWP 同一条流水线（见 skill 的 2.6 / 30.4）：

```bash
# 源码打包传 Win11 → MSBuild（ARM, Debug）→ signtool → 取回 appx
```

`SChat.W10M.csproj` 的关键参数：
- `TargetPlatformVersion 10.0.22621.0`（≤22621，否则 ARM 打包被拒）
- `TargetPlatformMinVersion 10.0.14393.0`
- `.NET Native` 关闭（ILTransform 在这台机器上稳定崩，与旧工程同一结论）

## 现在做到哪了（第一刀）

- [x] 底座换过来、改名 `SChat.W10M`、包身份/版本换成 SChat.UWP 10.0.0.0
- [x] Core：Json / Models / ScApi（boot poll send login version pin mute read deletechat start accept decline post hot posts）
- [x] LoginPage（账号密码登录）
- [x] MainPage 五个 Pivot（最近 / 公共频道 / 联系人 / 动态 / 我）+ 轮询刷新 + 长按菜单
- [x] ChatPage（历史 / 轮询 / 发送 / 撤回移除 / 已读）
- [x] 「我」页：检查更新（ContentDialog 压短版，notes 截 120 字）+ 退出登录
- [ ] 还没搬：表情面板、@ 补全、引用回复条、图片/文件上传、群管理页、搜索、动态评论、注册/找回密码
- [ ] 还没编译（Win11 机器当时离线）
