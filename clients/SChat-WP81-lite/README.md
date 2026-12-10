# SChat WP8.1 XAP（免 MSBuild 构建链）

不需要 Visual Studio、不需要 MSBuild、不需要 XAML 编译器、**不需要 Windows 机器**。
macOS 上用 `mono` + `msitools` 就能出可装的 XAP。

## 一句话现状

**13 个界面全部实现，编译通过，XAP 已打包并部署上线。**

| 项 | 状态 | 证据 |
|---|---|---|
| 编译 | ✅ 0 error | `mcs` 73,728 B DLL |
| XAP | ✅ 31,752 B | 7 条目，全正斜杠 |
| 线上 | ✅ 已部署 | `action=version` 返回 `wp81Code=4700` |
| 下载 | ✅ 实测 | `action=wp81` 31,752 B，SHA256 匹配 |
| 网络层 | ✅ 真连线上验证 | 挑战解开 + 登录链路返回「账号或密码错误」 |
| 真机安装 | ⚠️ 未验证 | 没有 WP8.1 真机/模拟器 |

## 依赖（只需一次，都不需要 sudo）

```bash
brew install mono msitools      # mono 用 bottle，不要用 --cask（cask 要 sudo 密码）
```

引用库从 ISO 解包（**不需要管理员**，`msiextract` 是纯解包）：

```bash
hdiutil attach -nobrowse -mountpoint /tmp/wpiso ~/Downloads/windowsphone81sdkupdate1.iso
mkdir -p ~/wp81refs && cd ~/wp81refs
msiextract /tmp/wpiso/packages/WindowsPhone81GDR1SDK/WindowsPhoneSdk-ARM.msi
hdiutil detach /tmp/wpiso
# → ~/wp81refs/Reference Assemblies/Microsoft/Framework/WindowsPhone/v8.1/  (68 个 DLL)
```

## 构建

```bash
./build-mac.sh
# → /tmp/wp81build/SChat.dll  +  ./SChat.xap
```

脚本做的事：拷引用库到无空格路径 → `mcs -nostdlib -noconfig` 编全部 `src/*.cs` →
`build/mkxap.py` 逐条 `CreateEntry` 打 zip（条目名强制 `/`）。

## 界面清单（对齐安卓 14 屏）

| 界面 | 类 | 说明 |
|---|---|---|
| 登录 / 注册 / 忘记密码 | `LoginPage` | 一个页面三个子视图切换；走 `auth.php` 的 login/register/sendCode/forgot/reset |
| 会话 | `ChatListPage` Pivot①| 头像+名字+最后消息+时间+未读角标，点进聊天 |
| 公共 | Pivot② | `action=hot` |
| 联系人 | Pivot③ | `action=friends` + 新朋友/群聊/好友申请入口 |
| 动态 | Pivot④ | `action=posts` 列表 + 文字发帖 + 赞 |
| 我 | Pivot⑤ | 头像/昵称/签名 + 设置/检查更新/退出 |
| 聊天 | `ChatPage` | 气泡（我方 accent / 对方 bubble）、轮询 5s、发送、点气泡撤回 |
| 新的朋友 | `NewChatPage` | `action=find&q=` 搜人 + 发好友申请 |
| 发起群聊 | `CreateGroupPage` | 群名 + 成员多选 → `action=group` |
| 群信息 | `GroupInfoPage` | 成员列表 + 退群/解散 |
| 搜索 | `SearchPage` | 本地过滤会话 + `action=search` 远端搜消息 |
| 好友申请 | `RequestsPage` | `action=requests` + accept/decline |
| 设置 | `SettingsPage` | 深色/通知开关、检查更新、退出登录 |

**降级项（明确不做，不是漏了）**：图片/文件/语音消息显示为占位标签（`[图片]` / `📎 文件名` / `🎤 语音`），
不加载网络图片、不下载文件、不录音不放音；发动态只支持文字（无系统相册）。

## 自动更新

`Updater.cs`：读 `action=version` 的 `wp81Code/wp81Name/wp81Url`，比自己 `LocalCode` 大就提示，
确认后 `WebBrowserTask` 开浏览器下载。

**平台硬限制：XAP 在手机上无法程序内安装。** Silverlight 没有 `PackageManager`，
所以只能做到「提示 + 打开浏览器」，最后一步装包必须用户手动点。这不是没做，是做不到。

## 踩过的坑（这次新增的，写清楚免得再踩）

1. **`AesManaged` 在 WP8.1 是残废的**：没有 `Padding` / `Mode` 属性（`AesManaged` 编译验证直接
   `CS1061`），框架强制 PKCS7 去填充。slowAES 挑战的明文是 16 字节随机值，末字节几乎必然不是
   合法填充 → `TransformFinalBlock` 抛 `CryptographicException` → **挑战永远解不开**。
   解决：`src/Aes128.cs` 纯 C# 实现 AES-128-CBC 解密，不碰框架 crypto。
   已用 **FIPS-197 标准向量** + **线上真实挑战向量** 双验证。
2. **`App.cs` 必须设 `RootVisual`**：原代码只 `new PhoneApplicationFrame()` 赋给属性，
   没赋 `RootVisual`。而 `Nav.To` 靠 `Application.Current.RootVisual as PhoneApplicationFrame` 取框架
   → 永远 null → **所有跳转静默失效**（不报错，就是点了没反应）。
3. **纯代码不能 `new DataTemplate { Content = x }`**：`DataTemplate.Content` 只由 XAML 编译器生成。
   原 `Pages.cs` 就是这么写的，`CS0117`。改用 `Button.Content = 任意 UIElement` 承载整行。
4. **`-r:` 路径含空格会被拆词**：`Reference Assemblies/...` 直接传给 mcs 会 `CS2001 could not be found`。
   必须先拷到无空格路径（脚本里就是拷到 `/tmp/wp81ref`）。
5. **`List<int>.ConvertAll` 在 WP8.1 mscorlib 不存在**（`CS1061`），手写拼接。
6. **`Grid.SetRow` 收 `FrameworkElement` 不是 `UIElement`**，`Scaffold` 的 bottom 参数类型要放宽。

## 契约对齐（重要，原来那份是坏的）

旧 `Api.cs` 用的是 `auth_token` 和 `messages` 两个 action —— **线上根本不存在这两个**，
也就是说这份 lite 交付从来没真正连上过线上。现在全部改为与安卓同一套：

- 鉴权：`auth.php?action=login` + PHP session cookie（不是 token 头）
- 前置：免费主机有 slowAES JS 挑战，要解出来拿 `__test` cookie 再带 `&i=1` 重发
- 数据：`touch.php?action=chats|friends|posts|hot|requests|find|search|send|sync|...`

## 验证记录（可复现）

```bash
# 编译
./build-mac.sh                      # → DLL 73728 B / XAP 31752 B

# 线上版本带 wp81 字段
curl -s 'https://h-plus.gt.tc/touch.php?action=version'   # 需先过 slowAES 挑战
# → wp81Code:4700, wp81Name:"Beta 4.7", wp81Size:31752

# XAP 可下载且哈希一致
curl -s 'https://h-plus.gt.tc/touch.php?action=wp81'      # Content-Disposition: SChat-WP81.xap
# → 31752 B, sha256 f12a51bc...7ab57f

# 网络层真连线上（把 Api.cs 编成桌面控制台跑）
# → 挑战解开 cookie=__test=db11eebb...，Login 返回「账号或密码错误」（链路通、凭据错）
```
